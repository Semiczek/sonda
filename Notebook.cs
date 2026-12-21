using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;
using Microsoft.Win32;

namespace Sonda {
    internal partial class Shell {
        Telemetry telemetry;
        Profile profile;
        ProfileStatus status=new ProfileStatus();
        bool wantGpu,minimized;
        string laptopFooter=UiText.Get("Čekám na údaje ovladačů…");
        readonly MetricLog metrics=new MetricLog();
        void InitNotebook() {
            Btn("UltraButton").Click+=delegate{
                if(profile==null || status.Busy) return;
                bool arm=!status.Active && !status.Waiting;
                bool light=Part<CheckBox>("DimOption").IsChecked==true,hz=Part<CheckBox>("HzOption").IsChecked==true;
                if(arm && wantGpu) Gpu(false);
                status.Busy=true;
                Btn("UltraButton").IsEnabled=false;
                Text("UltraState").Text=arm?UiText.Get("Připravuji…"):UiText.Get("Obnovuji…");
                profile.Set(arm,light,hz);
            };
            Btn("GpuToggle").Click+=delegate{Gpu(!wantGpu);};
            Part<Canvas>("WattChart").SizeChanged+=delegate{if(menu.SelectedIndex==Notebook) Chart();};
        }
        void Ui(Action fn) {
            if(!Root.Dispatcher.HasShutdownStarted) Root.Dispatcher.BeginInvoke(new Action(delegate{if(open)fn();}));
        }
        void StartNotebook(bool enableProfile) {
            telemetry=new Telemetry(v=>Ui(delegate{Push(v);}));
            if(enableProfile) profile=new Profile(s=>Ui(delegate {
                bool was=status.Active;
                status=s;
                telemetry.Ultra=status.Active;
                if(s.Active && !was && wantGpu) Gpu(false);
                if(was!=s.Active) telemetry.Wake();
                Text("Privilege").Text=s.Active?UiText.Get("Ultra aktivní"):s.Waiting?UiText.Get("Ultra čeká"):s.Busy?UiText.Get("Správa plánu"):UiText.Get("Pouze čtení");
                if(menu.SelectedIndex==Notebook) RenderNotebook();
                else if(s.Fault || s.Active!=was) Toast(s.Fault?s.Message:s.Active?UiText.Get("Ultra úspora zapnuta."):UiText.Get("Ultra úspora ukončena."));
                ManagePolling();
            }));
            var w=Window.GetWindow(Root);
            if(w!=null) w.StateChanged+=delegate {
                minimized=w.WindowState==WindowState.Minimized;
                ManagePolling(); if(!minimized && menu.SelectedIndex==Notebook) RenderNotebook();
            };
            ManagePolling();
        }
        void StopNotebook() {
            if(profile!=null) profile.Dispose();
            if(telemetry!=null) telemetry.Dispose();
            if(profile!=null && profile.CloseError!="")
                MessageBox.Show(UiText.Get("Zkontroluj původní plán napájení ve Windows.\n")+profile.CloseError,UiText.Get("Sonda – obnova"),MessageBoxButton.OK,MessageBoxImage.Warning);
        }
        void ManagePolling() {
            if(telemetry!=null) {
                bool quiet=minimized || menu.SelectedIndex!=Notebook;
                if(telemetry.Quiet!=quiet) {telemetry.Quiet=quiet;if(!quiet) telemetry.Wake();}
            }
            if(sensor!=null) {
                bool reduce=measuring==null && (menu.SelectedIndex==Notebook || minimized || status.Active);
                if(sensor.Slow!=reduce) {sensor.Slow=reduce;if(!reduce)sensor.Refresh();}
            }
            if(timer!=null) {
                double ms=measuring==null && (compare==null || compare.Done) ? 1000 : 200;
                if(timer.Interval.TotalMilliseconds!=ms)timer.Interval=TimeSpan.FromMilliseconds(ms);
            }
        }
        void Gpu(bool on) {
            wantGpu=on;
            if(telemetry!=null) telemetry.SetGpu(on);
            if(menu.SelectedIndex==Notebook) RenderNotebook();
        }
        internal void Push(Metric m) {
            metrics.Add(m);
            if(!minimized && menu.SelectedIndex==Notebook) RenderNotebook();
        }
        static string Number(double? x,string unit){return Metric.Display(x,unit,"0.0");}
        internal static string Estimate(BatterySample b,IEnumerable<BatterySample> history) {
            if(!b.CanCompare || !b.RemainingWh.HasValue) return "";
            var samples=history.Reverse().TakeWhile(x=>x.CanCompare && (b.At-x.At).TotalSeconds<60).ToList();
            if(samples.Count<15 || (samples.First().At-samples.Last().At).TotalSeconds<12) return UiText.Get("Sbírám vzorky pro odhad…");
            double watts=samples.Average(x=>-x.Watts.Value);
            if(watts<0.5) return UiText.Get("Neprůkazný odběr");
            int minutes=(int)Math.Round(b.RemainingWh.Value*60/watts);
            if(minutes>2880) return UiText.Get("Odhad není spolehlivý");
            return UiText.Get("Odhad ≈ ")+(minutes>=60?minutes/60+" h ":"")+Math.Max(minutes>=60?0:1,minutes%60)+" min";
        }
        void RenderNotebook() {
            var b=energy.Last??new BatterySample();
            var m=metrics.Last??new Metric();
            Text("Title").Text=UiText.Get("Výdrž notebooku");
            Text("Subtitle").Text=b.Mode+(b.Percent.HasValue?"   ·   "+b.Percent+" %":"")+
                (b.RemainingWh.HasValue?"   ·   "+b.RemainingWh.Value.ToString("0.0")+UiText.Get(" z ")+b.FullWh.Value.ToString("0.0")+" Wh":"");
            var toggle=Btn("UltraButton");
            toggle.IsEnabled=!status.Busy && (status.Waiting || status.Active || b.Present);
            toggle.Content=status.Active?UiText.Get("Vrátit původní plán"):status.Waiting?UiText.Get("Zrušit přípravu"):b.Ac?UiText.Get("Připravit na baterii"):UiText.Get("Zapnout úsporu");
            Text("UltraState").Text=status.Busy?UiText.Get("Správa plánu"):status.Waiting?UiText.Get("Připraveno"):status.Active?UiText.Get("Aktivní"):UiText.Get("Vypnuto");
            Text("UltraHint").Text=status.Waiting?UiText.Get("Spustí se při příštím odpojení adaptéru. Nech Sondu otevřenou."):
                status.Active?UiText.Get("Běží dočasný plán. CPU nejvýš 70 %, turbo vypnuté. Náročné aplikace mohou být pomalejší."):
                UiText.Get("Na baterii omezí CPU na 70 %, vypne turbo, zapne spořič Windows a zhasne displej po 2 min nečinnosti.");
            Text("ProfileNote").Text=status.Message;
            Text("ProfileNote").Visibility=String.IsNullOrWhiteSpace(status.Message)?Visibility.Collapsed:Visibility.Visible;
            foreach(string k in new[]{"DimOption","HzOption"}) Part<CheckBox>(k).IsEnabled=!status.Active && !status.Waiting && !status.Busy;
            Btn("Save").IsEnabled=metrics.Last!=null;
            Text("LaptopW").Text=b.Watts.HasValue?Metric.Watts(Math.Abs(b.Watts.Value)):b.Ac&&b.Present?UiText.Get("Na síti"):"—";
            Text("Lifetime").Text=b.CanCompare?Estimate(b,energy.Recent):
                b.Charging?UiText.Get("Příkon do baterie"):b.Ac?UiText.Get("Příkon ze zásuvky není známý."):UiText.Get("Čekám na výkon baterie.");
            Text("CpuTitle").Text=UiText.Get("Procesor  ·  ")+Metric.Percent(m.CpuPc);
            Text("CpuWatts").Text=Metric.Watts(m.CpuW);
            Text("CpuInfo").Text=m.CoresW.HasValue?UiText.Get("Z toho jádra ")+Metric.Watts(m.CoresW):m.CpuW.HasValue?UiText.Get("Čip celkem"):UiText.Get("Čekám na měřič RAPL.");
            Btn("GpuToggle").Content=wantGpu?UiText.Get("Zastavit"):UiText.Get("Měřit");
            Text("GpuWatts").Text=wantGpu?Metric.Watts(m.GpuW):"—";
            Text("GpuName").Text=wantGpu && m.GpuName!=""?m.GpuName:"NVIDIA";
            Text("GpuInfo").Text=!wantGpu?UiText.Get("Čtení může probudit grafiku."):m.GpuPc.HasValue?UiText.Get("Vytížení ")+Metric.Percent(m.GpuPc):UiText.Get("Čekám na údaje ovladače.");
            string totals="";
            if(metrics.CpuIntervals>0) totals+="   ·   CPU "+metrics.CpuWh.ToString("F3")+" Wh";
            if(metrics.GpuIntervals>0) totals+="   ·   NVIDIA "+metrics.GpuWh.ToString("F3")+" Wh";
            Text("WattInfo").Text=totals==""?UiText.Get("Energie se počítá z dostupných vzorků."):UiText.Get("Od spuštění")+totals;
            Text("RamInfo").Text=m.Memory.HasValue?m.Memory.Value.ToString("F1")+" / "+Number(m.Total,"GiB"):"—";
            Text("DiskInfo").Text=Number(m.Disk,"MB/s");
            Text("DisplayInfo").Text=(m.Brightness.HasValue?m.Brightness+" %":"—")+"   ·   "+(m.Hertz>1?m.Hertz+" Hz":"—");
            Part<ItemsControl>("HotApps").ItemsSource=m.Apps;
            Text("AppsHint").Visibility=m.Apps==null || m.Apps.Count==0?Visibility.Visible:Visibility.Collapsed;
            laptopFooter=(status.Active?UiText.Get("Šetrné sledování"):UiText.Get("Živé měření"))+"   ·   "+(metrics.Last==null?UiText.Get("Čekám na odečet"):m.At.ToString("HH:mm:ss"))+
                (wantGpu?UiText.Get("   ·   Sledování NVIDIA zapnuté"):UiText.Get("   ·   Sledování NVIDIA vypnuté"));
            if(DateTime.Now>=messageUntil) Text("Footer").Text=laptopFooter;
            Chart();
        }
        void Chart() {
            Canvas panel=Part<Canvas>("WattChart");
            panel.Children.Clear();
            if(panel.ActualWidth<10 || panel.ActualHeight<10 || metrics.Last==null) return;
            var samples=metrics.Recent;
            double top=10;
            foreach(var m in samples) top=Math.Max(top,Math.Max(m.CpuW??0,Math.Max(m.GpuW??0,m.Discharge??0)));
            top=Math.Ceiling(top/10)*10;
            Text("TopTick").Text=top+" W";Text("MidTick").Text=top/2+" W";
            double duration=Math.Max(30,Math.Min(120,(metrics.Last.At-samples.Peek().At).TotalSeconds));
            Func<Metric,double?>[] channels={x=>x.Discharge,x=>x.CpuW,x=>x.GpuW};
            string[] colors={"#0A9374","#406DD6","#D9881E"};
            bool drawn=false;
            for(int i=0;i<3;i++) {
                Polyline part=null;
                DateTime t=DateTime.MinValue;
                foreach(var m in samples) {
                    var y=channels[i](m);
                    if(!y.HasValue){part=null;continue;}
                    if(part==null || (m.At-t).TotalSeconds>12) {
                        part=new Polyline{Stroke=ColorOf(colors[i]),StrokeThickness=2,StrokeLineJoin=System.Windows.Media.PenLineJoin.Round};
                        panel.Children.Add(part);
                    }
                    t=m.At;
                    double x=panel.ActualWidth*(1-(metrics.Last.At-t).TotalSeconds/duration);
                    part.Points.Add(new Point(x,1+(panel.ActualHeight-2)*(1-y.Value/top)));
                    if(part.Points.Count>1) drawn=true;
                }
            }
            Text("NoChart").Visibility=drawn?Visibility.Collapsed:Visibility.Visible;
            Text("NoChart").Text=metrics.Data.Count<4?UiText.Get("Sbírám první vzorky…"):UiText.Get("Watty nejsou dostupné.");
        }
        void SaveNotebook() {
            var dialog=new SaveFileDialog { Filter=UiText.Get("Soubor CSV (*.csv)|*.csv"), AddExtension=true,OverwritePrompt=true,
                Title=UiText.Get("Exportovat vzorky spotřeby notebooku"),FileName="Sonda-notebook-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".csv" };
            if(dialog.ShowDialog(Window.GetWindow(Root))!=true) return;
            try {File.WriteAllText(dialog.FileName,metrics.Export(),new UTF8Encoding(true));Toast(UiText.Get("Uloženo ")+metrics.Data.Count+UiText.Get(" vzorků. Názvy aplikací se neexportují."));}
            catch(Exception e){MessageBox.Show(e.Message,"Sonda",MessageBoxButton.OK,MessageBoxImage.Warning);}
        }
    }
}
