using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;
using Microsoft.Win32;

namespace Sonda {
    internal sealed class PortChoice {
        public readonly Item Device;
        public string Id {get{return Device.Id;}}
        public string Label {get{return Device.Name+"   /   "+Device.State+(Device.Pair==""?"":"   "+Device.Pair);}}
        public PortChoice(Item item) {Device=item;}
    }

    internal partial class Shell {
        ComboBox picker;
        readonly EnergyLog energy=new EnergyLog();
        Comparison compare;
        bool inFlight;
        int selection;
        DateTime readAt=DateTime.MinValue;
        void InitEnergy() {
            picker=Part<ComboBox>("PickPort");
            Part<Canvas>("Curve").SizeChanged+=delegate { if(energy.Last!=null && menu.SelectedIndex==Energy) DrawChart(energy.Last); };
            picker.SelectionChanged+=delegate { ResetPower(); };
            Btn("InspectPort").Click+=delegate { Inspect(); };
            Btn("Compare").Click+=delegate {
                if(compare!=null && compare.Done) compare=null;
                else if(energy.Last!=null && energy.Last.CanCompare) {
                    if(compare==null) compare=new Comparison();
                    compare.Begin(DateTime.Now);
                }
                RenderEnergy();
            };
            Btn("StopCompare").Click+=delegate {compare=null;RenderEnergy();};
        }
        void ShowEnergy(bool active) {
            var visible=active?Visibility.Collapsed:Visibility.Visible;
            Part<Border>("DetailPanel").Visibility=visible;
            Part<Border>("ListPanel").Visibility=visible;
            Part<Border>("TestPanel").Visibility=visible;
            Part<ScrollViewer>("EnergyPanel").Visibility=active?Visibility.Visible:Visibility.Collapsed;
            Btn("Save").ToolTip=active?UiText.Get("Exportovat vzorky výkonu baterie za posledních 24 hodin v této relaci"):UiText.Get("Uložit právě zobrazený seznam do CSV");
            if(active) {
                Text("Title").Text=UiText.Get("Napájení");
                Text("Subtitle").Text=UiText.Get("USB porty a výkon baterie notebooku");
            }
        }
        void UpdatePortChoices() {
            var ports=items.Where(d=>d.IsPort).Select(d=>new PortChoice(d)).ToList();
            var old=picker.SelectedItem as PortChoice;
            if(old==null || !ports.Select(p=>p.Id+p.Label).SequenceEqual(picker.Items.Cast<PortChoice>().Select(p=>p.Id+p.Label))) {
                picker.ItemsSource=ports;
                var pick=old==null?ports.FirstOrDefault(p=>p.Device.Port==2) : ports.FirstOrDefault(p=>p.Id==old.Id);
                picker.SelectedItem=pick??(old==null?ports.FirstOrDefault():null);
                ResetPower();
            }
            Btn("InspectPort").IsEnabled=!inFlight && live && picker.SelectedItem!=null;
        }
        void ResetPower() {
            selection++;
            var p=picker.SelectedItem as PortChoice;
            Btn("InspectPort").IsEnabled=p!=null && live && !inFlight;
            Text("PortResult").Text=p==null?UiText.Get("Vyber dostupný port."):p.Device.NoData?UiText.Get("Bez datového spojení. Odběr je neznámý."):UiText.Get("Zkontroluj napájení vybraného portu.");
            Text("PortInfo").Text=p==null?UiText.Get("Pokud se seznam nenačte, zkus F5. Přístup k portům závisí na ovladači Windows."):
                p.Device.NoData?UiText.Get("Port může dodávat energii i bez registrace zařízení. Tlačítko Ověřit port vyžádá identifikaci USB."):
                UiText.Get("Sonda si od Windows vyžádá identifikaci a maximální proud aktivní konfigurace, pokud jej zařízení uvádí.");
        }
        void Inspect() {
            var p=picker.SelectedItem as PortChoice;
            if(p==null || !live || inFlight) return;
            int request=selection;
            inFlight=true;Btn("InspectPort").IsEnabled=false;
            Text("PortResult").Text=UiText.Get("Čtu údaje rozbočovače…"); Text("PortInfo").Text="";
            System.Threading.ThreadPool.QueueUserWorkItem(delegate(object ignored){
                UsbPower power=null; string problem="";
                try {power=Hardware.PowerOf(p.Device);}
                catch(Exception e) {problem=e.Message;}
                if(Root.Dispatcher.HasShutdownStarted) return;
                Root.Dispatcher.BeginInvoke(new Action(delegate {
                    if(!open) return;
                    inFlight=false;
                    Btn("InspectPort").IsEnabled=live && picker.SelectedItem!=null;
                    if(request!=selection) return;
                    Text("PortResult").Text=power==null?UiText.Get("Údaje nejsou dostupné"):power.Headline;
                    Text("PortInfo").Text=power==null?problem:power.Summary;
                }));
            });
        }
        void SampleBattery(DateTime now) {
            double elapsed=(now-readAt).TotalSeconds;
            if(elapsed>=0 && elapsed<0.98) return;
            readAt=now;
            BatterySample s;
            try {s=BatterySample.Read();} catch(Exception) {s=new BatterySample();}
            AddBattery(s);
        }
        internal void AddBattery(BatterySample s) {
            energy.Add(s);
            if(compare!=null) compare.Feed(s);
            if(menu.SelectedIndex==Energy) RenderEnergy();
        }
        void RenderEnergy() {
            var s=energy.Last??new BatterySample();
            Btn("Save").IsEnabled=energy.Samples.Count>0;
            Text("BatteryMode").Text=s.Mode+(s.Percent.HasValue?"   ·   "+s.Percent+" %":"");
            Text("RateName").Text=s.Watts<0?UiText.Get("Výkon z baterie"):s.Watts>0?UiText.Get("Výkon do baterie"):UiText.Get("Aktuální výkon baterie");
            Text("Rate").Text=s.Watts.HasValue?Math.Abs(s.Watts.Value).ToString("F2")+" W":"—";
            Text("EnergyIn").Text=energy.ValidIntervals>0?energy.InWh.ToString("F3")+" Wh":"—";
            Text("EnergyOut").Text=energy.ValidIntervals>0?energy.OutWh.ToString("F3")+" Wh":"—";
            Text("BatteryNote").Text=s.Watts.HasValue?UiText.Get("Graf ukazuje výkon baterie v posledních 2 minutách. Energie se sčítá z dostupných vzorků od spuštění."):
                !s.Known || !s.Present?UiText.Get("Windows neposkytují údaje baterie."):s.Ac?UiText.Get("Při napájení ze sítě nevidíme spotřebu z adaptéru. Baterie teď nehlásí využitelný výkon."):UiText.Get("Windows teď nehlásí okamžitý výkon baterie.");
            DrawChart(s);
            bool running=compare!=null && compare.Running;
            var progress=Part<ProgressBar>("CompareProgress");
            progress.Visibility=running?Visibility.Visible:Visibility.Collapsed;
            Btn("StopCompare").Visibility=compare!=null && !compare.Done?Visibility.Visible:Visibility.Collapsed;
            Btn("Compare").IsEnabled=!running && (s.CanCompare || (compare!=null && compare.Done));
            if(compare==null) {
                Btn("Compare").Content=UiText.Get("Spustit porovnání");
                Text("CompareNote").Text=s.CanCompare?UiText.Get("Odpoj měřené zařízení a spusť první krok."):UiText.Get("Pro porovnání musí notebook běžet na baterii a hlásit výkon při vybíjení.");
            } else if(compare.Done) {
                Text("CompareNote").Text=compare.Result;Btn("Compare").Content=UiText.Get("Připravit nový test");
            } else if(running) {
                double elapsed=Math.Max(0,Math.Min(30,(s.At-compare.Began).TotalSeconds));
                progress.Value=elapsed;
                Text("CompareNote").Text=UiText.Get("Krok ")+(compare.Phase+1)+UiText.Get(" ze 3  ·  ")+(compare.Phase==1?UiText.Get("Se zařízením"):UiText.Get("Bez zařízení"))+UiText.Get("  ·  Zbývá ")+(int)Math.Ceiling(30-elapsed)+UiText.Get(" s. Nech notebook v klidu.");
                Btn("Compare").Content=UiText.Get("Probíhá měření…");
            } else {
                Btn("Compare").Content=compare.Phase==1?UiText.Get("Připojeno, měřit"):UiText.Get("Odpojeno, měřit");
                Text("CompareNote").Text=compare.Phase==1?UiText.Get("Připoj zařízení a potvrď druhý krok do 90 sekund."):UiText.Get("Odpoj zařízení a potvrď závěrečný krok do 90 sekund.");
            }
        }
        void DrawChart(BatterySample last) {
            var box=Part<Grid>("ChartBox"); var canvas=Part<Canvas>("Curve");
            canvas.Children.Clear();
            if(!last.Watts.HasValue) {box.Visibility=Visibility.Collapsed;return;}
            var points=energy.Recent.Where(s=>(last.At-s.At).TotalSeconds<=120).ToArray();
            if(points.Length<2) {box.Visibility=Visibility.Collapsed;return;}
            box.Visibility=Visibility.Visible;
            double width=canvas.ActualWidth, height=canvas.ActualHeight;
            if(width<1 || height<1) return;
            double max=Math.Max(1,points.Max(s=>Math.Abs(s.Watts??0.0)));
            double duration=Math.Max(10,(last.At-points.First().At).TotalSeconds);
            Polyline line=null;BatterySample prev=null;
            foreach(var x in points) {
                if(!x.Watts.HasValue) {line=null; continue;}
                if(line==null || (x.At-prev.At).TotalSeconds>3.5 || Math.Sign(prev.Watts.Value)!=Math.Sign(x.Watts.Value)) {
                    line=new Polyline{Stroke=ColorOf(x.Watts.Value<0?"#087C69":"#4275AE"),StrokeThickness=2};
                    canvas.Children.Add(line);
                }
                line.Points.Add(new Point(width*(1-(last.At-x.At).TotalSeconds/duration),height-2-(height-4)*Math.Abs(x.Watts.Value)/max));
                prev=x;
            }
        }
        void SaveEnergy() {
            var dialog=new SaveFileDialog { Filter=UiText.Get("Soubor CSV (*.csv)|*.csv"),AddExtension=true,OverwritePrompt=true,
                Title=UiText.Get("Exportovat vzorky baterie notebooku"),FileName=UiText.Get("Sonda-baterie-")+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".csv" };
            if(dialog.ShowDialog(Window.GetWindow(Root))!=true) return;
            try { File.WriteAllText(dialog.FileName,energy.Csv(),new UTF8Encoding(true));Toast(UiText.Get("Vzorky baterie uloženy do CSV.")); }
            catch(Exception e) {MessageBox.Show(UiText.Get("Soubor nešel uložit.\n")+e.Message,"Sonda",MessageBoxButton.OK,MessageBoxImage.Warning);}
        }
    }
}
