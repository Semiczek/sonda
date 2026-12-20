using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;

[assembly: AssemblyTitle("Sonda")]
[assembly: AssemblyProduct("Sonda")]
[assembly: AssemblyCompany("JSPD Tech · https://jspdtech.cz/")]
[assembly: AssemblyDescription("Lokální průzkumník zařízení Windows a portů USB")]
[assembly: AssemblyVersion("2.0.0.0")]
[assembly: AssemblyInformationalVersion("2.0.0-beta.1")]

namespace Sonda {
    internal static class App {
        [STAThread] public static void Main() {
            try {
                var app=new Application();
                var shell=new Shell();
                Rect screen=SystemParameters.WorkArea;
                var w=new Window { Title=UiText.Get("Sonda 2   •   Výdrž a zařízení"), Background=Brushes.White,
                    WindowStartupLocation=WindowStartupLocation.CenterScreen,Width=Math.Min(1180,screen.Width),
                    Height=Math.Min(775,screen.Height),MinWidth=Math.Min(906,screen.Width),MinHeight=Math.Min(586,screen.Height),
                    Content=shell.Root };
                if(screen.Width<980 || screen.Height<670) w.WindowState=WindowState.Maximized;
                w.Loaded+=delegate {shell.Start();};
                w.Closed+=delegate {shell.Dispose();};
                w.PreviewKeyDown+=delegate(object sender,KeyEventArgs e) {
                    if(e.Key==Key.F5) {shell.Reload(); e.Handled=true;}
                    if(e.Key==Key.F && Keyboard.Modifiers==ModifierKeys.Control) {shell.FocusSearch(); e.Handled=true;}
                    if(e.Key==Key.Escape) {shell.ClearSearch(); e.Handled=true;}
                };
                app.Run(w);
            } catch(Exception e) { MessageBox.Show(UiText.Get("Sonda nemohla pokračovat.\n\n")+e.GetBaseException().Message,"Sonda",MessageBoxButton.OK,MessageBoxImage.Error); }
        }
    }

    internal partial class Shell : IDisposable {
        internal readonly Grid Root;
        const int Notebook=0,History=8,HubView=6,Problems=7,Earlier=9,Energy=10;
        readonly Category[] navs={
            new Category(UiText.Get("Notebook"),UiText.Get("Výdrž notebooku"),"\uE770",d=>false),
            new Category(UiText.Get("Všechna zařízení"),UiText.Get("Všechna zařízení"),"\uE7F4",d=>!d.IsPort),
            new Category("USB",UiText.Get("Zařízení USB"),"\uE88E",d=>d.Bus=="USB"),
            new Category(UiText.Get("Sériové porty"),UiText.Get("Sériové porty"),"\uE756",d=>d.Com),
            new Category("HID",UiText.Get("Zařízení HID"),"\uE765",d=>d.Hid),
            new Category("Bluetooth","Bluetooth","\uE702",d=>d.Bt),
            new Category(UiText.Get("Porty USB"),UiText.Get("Stav portů USB"),"\uE968",d=>d.IsPort),
            new Category(UiText.Get("Potíže"),UiText.Get("Potíže se zařízeními"),"\uE7BA",d=>d.Error || d.Brief),
            new Category(UiText.Get("Záznam"),UiText.Get("Záznam změn"),"\uE81C",d=>false),
            new Category(UiText.Get("Dřívější USB"),UiText.Get("Dřívější zařízení USB"),"\uE8B7",d=>false),
            new Category(UiText.Get("Napájení"),UiText.Get("Napájení"),"\uE945",d=>false)
        };
        List<Item> items=new List<Item>();
        List<Item> past=new List<Item>();
        bool readingPast,readAgain;
        string pastError="";
        readonly List<Change> history=new List<Change>();
        List<LineItem> rendered=new List<LineItem>();
        internal T Part<T>(string name) where T:FrameworkElement {return (T)Root.FindName(name);}
        Button Btn(string id){return Part<Button>(id);}
        TextBlock Text(string id){return Part<TextBlock>(id);}
        readonly ListBox menu,rows;
        readonly TextBox search;
        readonly StackPanel details;
        readonly DispatcherTimer timer;
        Sensor sensor;
        Measurement measuring;
        bool busy,open=true,live=false;
        DateTime since=DateTime.Now;
        string copy="",normalFooter="",message="";
        DateTime messageUntil;
        int denied=0;
        bool native;
        public Shell() {
            using(var src=Assembly.GetExecutingAssembly().GetManifestResourceStream("Sonda.Shell.xaml"))
                Root=(Grid)UiText.LoadView(src);
            menu=Part<ListBox>("Nav"); rows=Part<ListBox>("Rows"); search=Part<TextBox>("Search"); details=Part<StackPanel>("Details");
            menu.ItemsSource=navs;
            menu.SelectionChanged+=delegate {
                busy=true; search.Clear(); busy=false; Rebuild(true);
            };
            search.TextChanged+=delegate {
                Text("Hint").Visibility=search.Text==""?Visibility.Visible:Visibility.Collapsed;
                Btn("Clear").Visibility=search.Text==""?Visibility.Collapsed:Visibility.Visible;
                if(!busy) Rebuild(true);
            };
            rows.SelectionChanged+=delegate {if(!busy) Detail();};
            Btn("Clear").Click+=delegate {ClearSearch();};
            Btn("Rescan").Click+=delegate {Reload();};
            Btn("Copy").Click+=delegate {
                try {Clipboard.SetText(copy);Toast(UiText.Get("Údaje zkopírovány včetně ID instance."));}
                catch(Exception e) {Toast(UiText.Get("Schránka není dostupná. ")+e.Message);}
            };
            Btn("Save").Click+=delegate {Save();};
            Btn("Test").Click+=delegate {if(measuring==null) BeginTest(); else FinishTest(true);};
            timer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(200) };
            timer.Tick+=delegate {Tick();};
            InitEnergy();
            InitNotebook();
            menu.SelectedIndex=Notebook;
        }
        public void Start(bool enableProfile=true) {
            if(sensor!=null) return;
            timer.Start();
            sensor=new Sensor(f=>{
                if(!Root.Dispatcher.HasShutdownStarted) Root.Dispatcher.BeginInvoke(new Action(delegate {if(open) Update(f);}));
            });
            sensor.Slow=menu.SelectedIndex==Notebook;
            sensor.Start();
            StartNotebook(enableProfile);
            LoadEarlier();
        }
        void LoadEarlier() {
            if(readingPast){readAgain=true;return;}
            readingPast=true;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate(object state){
                List<Item> result=null;
                string problem="";
                try {using(var r=new Hardware.Reader()) result=r.EarlierUsb();}
                catch(Exception e){problem=UiText.Get("Dřívější zařízení nejdou načíst. ")+e.Message;}
                if(Root.Dispatcher.HasShutdownStarted) return;
                Root.Dispatcher.BeginInvoke(new Action(delegate {
                    if(!open) return;
                    readingPast=false;
                    pastError=problem;
                    past=result??new List<Item>();
                    navs[Earlier].Count=past.Count;
                    if(menu.SelectedIndex==Earlier) Rebuild(false);
                    if(readAgain) { readAgain=false;LoadEarlier(); }
                }));
            });
        }
        public void Dispose() {
            open=false; timer.Stop();
            StopNotebook();
            if(sensor!=null) sensor.Dispose();
        }
        public void Reload() {
            if(sensor==null) return;
            Btn("Rescan").IsEnabled=false;
            if(menu.SelectedIndex==Notebook && telemetry!=null) {telemetry.Wake();Toast(UiText.Get("Obnovuji údaje notebooku…"));return;}
            sensor.Refresh(); LoadEarlier(); Toast(UiText.Get("Načítám aktuální údaje…"));
        }
        public void FocusSearch(){ if(menu.SelectedIndex==Notebook) return;if(menu.SelectedIndex==Energy) picker.Focus();else {search.Focus();search.SelectAll();} }
        public void ClearSearch(){ search.Clear(); }
        void Toast(string t){message=t;messageUntil=DateTime.Now.AddSeconds(3);Tick();}
        static SolidColorBrush ColorOf(string hex) {
            var b=new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); b.Freeze(); return b;
        }
        internal void Update(Frame f) {
            Btn("Rescan").IsEnabled=true;
            if(f.Error!="") {
                live=false; normalFooter=f.Error; messageUntil=DateTime.MinValue;
                Text("Mode").Text=UiText.Get("Čtení přerušeno"); Text("Since").Text=UiText.Get("Zobrazen poslední stav");
                Part<Ellipse>("Lamp").Fill=ColorOf("#FFB378");
                if(measuring!=null) measuring.Interrupted=true;
                Btn("Test").IsEnabled=measuring!=null;
                Btn("InspectPort").IsEnabled=false;
                Tick(); return;
            }
            if(!live) since=f.At;
            live=true; native=f.HasNative; denied=f.Denied; items=f.Devices;
            foreach(var e in f.Changes) {
                history.Insert(0,e); if(measuring!=null) measuring.Add(e);
            }
            if(history.Count>3000) history.RemoveRange(3000,history.Count-3000);
            for(int i=1;i<Earlier;i++) navs[i].Count=i==History ? history.Count : items.Count(navs[i].Match);
            if(sensor!=null && f.Changes.Any(e=>e.Usb)) LoadEarlier();
            Text("Mode").Text=UiText.Get("Sledování běží");
            Part<Ellipse>("Lamp").Fill=ColorOf("#60E2BF");
            Text("Since").Text=UiText.Get("Od ")+since.ToString("HH:mm:ss")+"   ·   "+(native ? "PnP":UiText.Get("Kontroly"));
            Btn("Test").IsEnabled=true;
            int data=items.Count(d=>d.IsPort && !d.NoData && !d.Error);
            string ports=denied!=0?UiText.Get("Část portů není dostupná. Zobrazen poslední známý stav."):navs[HubView].Count==0?UiText.Get("Stav portů není k dispozici."):UiText.Get("Porty s datovým spojením: ")+data+UiText.Get(" z ")+navs[HubView].Count;
            normalFooter=ports+"     ·     "+(history.Count==0?UiText.Get("Zatím bez změny"):UiText.Get("Poslední změna v ")+history[0].Time);
            if(!native) normalFooter+=UiText.Get("     ·     Bez okamžitých hlášení");
            if(message==UiText.Get("Načítám aktuální údaje…")) messageUntil=DateTime.MinValue;
            Rebuild(false); Tick();
        }
        void Rebuild(bool reset) {
            int k=menu.SelectedIndex;
            if(k<0) return;
            var cat=navs[k];
            ManagePolling();
            Part<ScrollViewer>("NotebookPanel").Visibility=k==Notebook?Visibility.Visible:Visibility.Collapsed;
            if(k==Notebook) {
                foreach(string id in new[]{"DetailPanel","ListPanel","TestPanel","EnergyPanel"}) Part<FrameworkElement>(id).Visibility=Visibility.Collapsed;
                Btn("Save").ToolTip=UiText.Get("Exportovat vzorky komponent a baterie do CSV");
                RenderNotebook();
                return;
            }
            ShowEnergy(k==Energy);
            if(k==Energy) { UpdatePortChoices(); RenderEnergy();return; }
            string q=search.Text.Trim();
            Func<string,bool> ok=haystack=>q=="" || haystack.IndexOf(q,StringComparison.CurrentCultureIgnoreCase)>=0;
            var last=rows.SelectedItem as LineItem;
            if(k==History)
                rendered=history.Where(e=>ok(e.Device.Search+" "+e.Action+" "+e.Time+" "+e.Channel)).Select(e=>new LineItem(e.Device,e)).ToList();
            else if(k==Earlier)
                rendered=past.Where(d=>q=="" || ok(d.Search)).Select(d=>new LineItem(d,null)).ToList();
            else {
                var set=items.Where(d=>cat.Match(d) && (q=="" || ok(d.Search)));
                if(k!=HubView) set=set.OrderByDescending(d=>d.Error).ThenBy(d=>Hardware.First(d.Report,d.Name),StringComparer.CurrentCultureIgnoreCase);
                rendered=set.Select(d=>new LineItem(d,null)).ToList();
            }
            busy=true;
            rows.ItemsSource=rendered;
            int ix=0;
            if(!reset && last!=null)
                ix=rendered.FindIndex(r=>r.Event!=null?r.Event==last.Event:r.Device.Id==last.Device.Id);
            if(rendered.Count>0) {
                rows.SelectedIndex=Math.Max(0,ix);
                if(reset || ix<0) rows.ScrollIntoView(rows.SelectedItem);
            }
            busy=false;
            Text("Title").Text=cat.Heading;
            string sub=UiText.Get("Položky: ")+rendered.Count+(q!=""?UiText.Get(" z ")+cat.Count:"");
            if(k==HubView) sub+=UiText.Get("    ·    Logické porty včetně interních");
            else if(k==History) sub+=UiText.Get("    ·    Nejnovější nahoře, nejvýše 3 000 změn");
            else if(k==Earlier) sub+=UiText.Get("    ·    Odpojené položky uložené ve Windows");
            else if(k==2) sub+=UiText.Get("    ·    Přímé položky sběrnice USB");
            else if(k==1) sub+=UiText.Get("    ·    Přítomné položky Plug and Play");
            else if(k==5) sub+=UiText.Get("    ·    Položky Windows, nikoli hledání v okolí");
            Text("Subtitle").Text=sub;
            string empty=q!=""?UiText.Get("Tomuto hledání nic neodpovídá."):k==History?UiText.Get("Zatím bez změn. Připoj nebo odpoj zařízení."): k==HubView?UiText.Get("Ovladač neposkytl stav USB portů. Sledování zařízení Windows dál běží."): k==Problems?UiText.Get("Windows teď nehlásí problém se zařízením."): k==3?UiText.Get("Windows teď nevidí žádný sériový port."):UiText.Get("V této skupině zatím nic není.");
            if(k==Earlier && q=="") empty=readingPast?UiText.Get("Načítám starší záznamy…"):Hardware.First(pastError,UiText.Get("Windows neuvádí žádná odpojená zařízení USB."));
            Text("Empty").Text=rendered.Count==0?(live?empty:UiText.Get("Načítám zařízení…")):"";
            Text("Empty").Visibility=rendered.Count==0?Visibility.Visible:Visibility.Collapsed;
            Text("ColA").Text=k==HubView?UiText.Get("LOGICKÝ PORT"):UiText.Get("ZAŘÍZENÍ");
            Text("ColB").Text=k==History?UiText.Get("ZMĚNA A ČAS"):k==Earlier?UiText.Get("ODPOJENÍ"):UiText.Get("STAV");
            Btn("Save").IsEnabled=rendered.Count>0;
            Detail();
        }
        void Field(string label,string value) {
            if(String.IsNullOrWhiteSpace(value)) return;
            copy+=label+": "+value+Environment.NewLine;
            details.Children.Add(new TextBlock {Text=label,FontSize=12,Foreground=ColorOf("#63788D"),Margin=new Thickness(0,10,0,2)});
            details.Children.Add(new TextBlock {Text=value,FontSize=13,TextWrapping=TextWrapping.Wrap,Foreground=ColorOf("#152F41")});
        }
        void Detail() {
            details.Children.Clear(); copy="";
            var line=rows.SelectedItem as LineItem;
            Btn("Copy").IsEnabled=line!=null;
            Part<ScrollViewer>("DetailsScroll").ScrollToHome();
            if(line==null) {
                details.Children.Add(new TextBlock {Text=menu.SelectedIndex==History?UiText.Get("Záznam sleduje příchody, odpojení i stav USB portů. Údaje zůstanou dostupné po odpojení do zavření programu nebo do dosažení limitu."):UiText.Get("Po výběru položky se tu zobrazí údaje, které poskytuje systém Windows."),FontSize=13,Foreground=ColorOf("#627588"),TextWrapping=TextWrapping.Wrap});
                return;
            }
            var d=line.Device;
            copy=line.Name+Environment.NewLine;
            details.Children.Add(new TextBlock {Text=line.Name,FontSize=16,TextWrapping=TextWrapping.Wrap,FontWeight=FontWeights.SemiBold});
            if(line.Event!=null) {
                var e=line.Event;
                Field(UiText.Get("Událost"),e.Action+"  ·  "+e.Time);
                Field(UiText.Get("Zdroj"),e.Channel);
                if(e.Previous!="" && e.Previous!=d.State) Field(UiText.Get("Původní stav"),e.Previous);
            }
            Field(line.Event!=null?UiText.Get("Stav při čtení"):UiText.Get("Stav"),d.State);
            if(d.IsPort && d.NoData) Field(UiText.Get("Co to znamená"),UiText.Get("Port nehlásí datové spojení. Z toho nejde určit, jestli se něco nabíjí."));
            if(d.IsPort && line.Event==null) {
                var button=new Button { Content=UiText.Get("Zkontrolovat napájení"),Margin=new Thickness(0,12,0,2) };
                button.Click+=delegate {menu.SelectedIndex=Energy;picker.SelectedValue=d.Id;if(picker.SelectedItem!=null) Inspect();};
                details.Children.Add(button);
            }
            if(d.Brief) Field(UiText.Get("Rozpoznání"),UiText.Get("Zařízení zmizelo dřív, než Windows poskytly další údaje."));
            if(d.Pair!="") Field(UiText.Get("Identifikátory USB"),"VID  "+d.Vid+"       PID  "+d.Pid);
            if(d.ArrivedAt.HasValue) Field(UiText.Get("Poslední připojení dle Windows"),d.ArrivedAt.Value.ToString(UiText.Get("d. M. yyyy   HH:mm:ss.fff")));
            if(d.RemovedAt.HasValue) Field(UiText.Get("Poslední odpojení dle Windows"),d.RemovedAt.Value.ToString(UiText.Get("d. M. yyyy   HH:mm:ss.fff")));
            if(d.IsPort && d.Pair!="") {
                var match=items.Where(p=>p.Bus=="USB" && p.Pair==d.Pair).Select(p=>Hardware.First(p.Report,p.Name)).Distinct().Take(3);
                Field(UiText.Get("Shoda podle VID a PID"),String.Join("\n",match));
            }
            if(d.Name!=line.Name) Field(UiText.Get("Název ve Windows"),d.Name);
            if(d.Description!=d.Name && d.Description!=line.Name) Field(UiText.Get("Popis"),d.Description);
            Field(UiText.Get("Výrobce dle Windows"),d.Company);
            if(!d.IsPort) Field(UiText.Get("Sběrnice a třída"),d.Bus+(d.Kind!=""?"  ·  "+d.Kind:""));
            Field(UiText.Get("Umístění"),d.Location);
            Field(UiText.Get("Služba ovladače"),d.Service);
            Field(UiText.Get("Verze ovladače"),d.Driver);
            Field(UiText.Get("ID hardwaru"),d.HardwareId);
            Field(UiText.Get("Kompatibilní ID"),d.Compatible);
            if(!d.IsPort) Field(UiText.Get("ID instance"),d.Id);
            Field(UiText.Get("Nadřazená položka"),d.Parent);
        }
        internal void BeginTest() {
            measuring=new Measurement(DateTime.Now);
            menu.SelectedIndex=History; search.Clear();
            ManagePolling();
            if(rows.Items.Count>0) {rows.SelectedIndex=0;rows.ScrollIntoView(rows.SelectedItem);}
            Btn("Test").Content=UiText.Get("Ukončit");
            Part<ProgressBar>("Progress").Visibility=Visibility.Visible;
            Tick();
        }
        void FinishTest(bool early) {
            Text("TestTitle").Text=measuring.Outcome+(early?UiText.Get("  ·  Test ukončen dříve"):"");
            Text("TestText").Text=measuring.Info(denied==0 && navs[HubView].Count>0);
            Btn("Test").Content=UiText.Get("Nový test"); Btn("Test").IsEnabled=live;
            Part<ProgressBar>("Progress").Visibility=Visibility.Collapsed;
            measuring=null;
            ManagePolling();
        }
        void Tick() {
            var now=DateTime.Now;
            SampleBattery(now);
            Text("Footer").Text=now<messageUntil?message:menu.SelectedIndex==Notebook?laptopFooter:normalFooter;
            if(measuring==null) return;
            if(now>=measuring.End) {FinishTest(false);return;}
            int left=Math.Min(30,(int)Math.Ceiling((measuring.End-now).TotalSeconds));
            Text("TestTitle").Text=UiText.Get("Test USB  ·  Zbývá ")+left+" s";
            Text("TestText").Text=UiText.Get("Připoj zařízení kabelem. Změny USB od začátku testu: ")+measuring.Changes+".";
            Part<ProgressBar>("Progress").Value=Math.Max(0,(now-measuring.Start).TotalSeconds);
        }
        void Save() {
            if(menu.SelectedIndex==Notebook) {SaveNotebook();return;}
            if(menu.SelectedIndex==Energy) { SaveEnergy(); return; }
            bool log=menu.SelectedIndex==History;
            var snapshot=rendered;
            var dialog=new SaveFileDialog { Filter=UiText.Get("Soubor CSV (*.csv)|*.csv"),AddExtension=true,OverwritePrompt=true,
                Title=UiText.Get("Exportovat zobrazené položky"), FileName="Sonda-"+(log?UiText.Get("zaznam-"):UiText.Get("seznam-"))+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".csv" };
            if(dialog.ShowDialog(Window.GetWindow(Root))!=true) return;
            try {
                string csv=Exporter.Write(snapshot.Where(r=>r.Event==null).Select(r=>r.Device),snapshot.Where(r=>r.Event!=null).Select(r=>r.Event));
                File.WriteAllText(dialog.FileName,csv,new UTF8Encoding(true));
                Toast(UiText.Get("Uloženo do CSV. Počet položek: ")+snapshot.Count+".");
            } catch(Exception e) {MessageBox.Show(UiText.Get("Soubor nešel uložit.\n")+e.Message,"Sonda",MessageBoxButton.OK,MessageBoxImage.Warning);}
        }
    }
}
