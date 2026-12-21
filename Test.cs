using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Text;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Sonda {
    internal class Test {
        internal sealed class Sim : IPlans {
            public readonly Guid First=Guid.NewGuid();
            public Guid Copy,Selected;
            public volatile bool Battery=false;
            public int LightAt=85,RefreshAt=144;
            public bool Fail;
            public readonly Dictionary<Guid,uint> Dc=new Dictionary<Guid,uint>();
            public Sim(){Selected=First;}
            public Guid Active(){return Selected;}
            public Guid Clone(Guid previous){
                if(previous!=Selected || Copy!=Guid.Empty) throw new Exception("bad copy");
                Copy=Guid.NewGuid();return Copy;
            }
            public bool Ours(Guid id){return id==Copy && id!=Guid.Empty;}
            public void SetActive(Guid id){
                if(id!=First && !Ours(id)) throw new Exception("not a test plan");
                if(id==Copy && !Battery) throw new Exception("tried to enable on AC");
                Selected=id;
            }
            public void Remove(Guid id){
                if(!Ours(id) || id==Selected) throw new Exception("wrong deletion target");
                Copy=Guid.Empty;Dc.Clear();
            }
            public uint? Read(Guid id,Rule r,bool ac){
                if(ac)return 75;
                uint val;
                return id==Copy && Dc.TryGetValue(r.Key,out val)?val:
                        r.Name==UiText.Get("Vypnutí displeje")?180u:r.Name.StartsWith("Limit")?100u:r.Name=="Turbo"?2u:40u;
            }
            public void WriteDC(Guid id,Rule r,uint val){
                if(id!=Copy || Selected==id)throw new Exception("write outside inactive copy");
                if(Fail && r.Name=="Turbo")throw new InvalidOperationException("test failure");
                Dc[r.Key]=val;
            }
            public bool OnBattery(){return Battery;}
            public int? Brightness(){return LightAt;}
            public int Hz(){return RefreshAt;}
            public bool Light(int level){LightAt=level;return true;}
            public bool Refresh(int level){RefreshAt=level;return true;}
        }
        static void ProfileTests() {
            var sim=new Sim();
            var plan=new UltraPlan(sim,null);
            try {plan.Enable(true,true);}catch(InvalidOperationException){}
            Check(sim.Copy==Guid.Empty && sim.Selected==sim.First,"no AC activation");
            sim.Battery=true;sim.Fail=true;
            try {plan.Enable(true,true);}catch(InvalidOperationException){}
            Check(sim.Copy==Guid.Empty && sim.Selected==sim.First,"write error roll back");
            sim.Fail=false;plan.Enable(true,true);
            Check(plan.IsCurrent && sim.Dc[UltraPlan.Rules[2].Key]==70 && sim.Dc[UltraPlan.Rules[4].Key]==0 && sim.Dc[UltraPlan.Rules[5].Key]==90 &&
                  sim.Dc[UltraPlan.Rules[7].Key]==100 && sim.Dc[UltraPlan.Rules[8].Key]==120 && sim.LightAt==35 && sim.RefreshAt==60,"CPU, boost, EPP, saver, screen and brightness");
            sim.LightAt=61;plan.Restore();
            Check(sim.LightAt==61 && sim.RefreshAt==144 && sim.Selected==sim.First && sim.Copy==Guid.Empty,"restore plan without overriding new user brightness");
            sim.LightAt=23;plan.Enable(true,false);
            Check(sim.LightAt==23 && sim.RefreshAt==144,"never brighten a dim panel");
            var other=Guid.NewGuid();sim.Selected=other;plan.Restore();
            Check(sim.Selected==other && sim.Copy==Guid.Empty,"keep a different manually selected plan");
            sim.Selected=sim.First;sim.LightAt=85;sim.Battery=false;
            var waiting=new ManualResetEvent(false);
            using(var ctl=new Profile(s=>{if(s.Waiting) waiting.Set();},sim,null,true)) {
                ctl.Set(true,true,true);
                Check(waiting.WaitOne(1500) && sim.Selected==sim.First,"arm while on AC");
                sim.Battery=true;
                Check(SpinWait.SpinUntil(()=>ctl.Active,2000) && sim.LightAt==35,"activate when unplugged");
                sim.Battery=false;
                Check(SpinWait.SpinUntil(()=>!ctl.Active,2000) && sim.LightAt==85 && sim.Selected==sim.First && sim.Copy==Guid.Empty,"automatic restore on AC");
                sim.Battery=true;ctl.Set(true,false,false);
                Check(SpinWait.SpinUntil(()=>ctl.Active,2000),"second session enabled");
                ctl.Set(false,false,false);
                Check(SpinWait.SpinUntil(()=>!ctl.Active,2000) && sim.Selected==sim.First,"manual stop");
                ctl.Set(true,true,true);
                Check(SpinWait.SpinUntil(()=>ctl.Active,2000),"third session enabled");
            }
            Check(sim.LightAt==85 && sim.RefreshAt==144 && sim.Selected==sim.First && sim.Copy==Guid.Empty,"restore on close");
            var log=new MetricLog();var time=DateTime.Now;
            for(int i=0;i<101;i++) log.Add(new Metric{At=time.AddSeconds(2*i),CpuW=18,GpuW=9,CoresW=12,Apps=new List<HotProcess>{new HotProcess{Name="PRIVATE_APP"}}});
            Check(Math.Abs(log.CpuWh-1)<0.0001 && Math.Abs(log.GpuWh-0.5)<0.0001 && !log.Export().Contains("PRIVATE_APP"),"integrated energy does not add cores twice; process names omitted");
            var sources=new MetricLog();
            foreach(var sample in new[]{new BatterySample(),new BatterySample{Known=true,Ac=true},Reading(time.AddSeconds(2),-10)}) {
                var row=new Metric{At=sample.At};
                row.RecordBattery(sample);
                sources.Add(row);
            }
            var values=sources.Export().Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)
                .Skip(1).Select(line=>line.Split(';')[1]).ToArray();
            Check(values.SequenceEqual(new[]{"",UiText.Get("Síť"),UiText.Get("Baterie")}),"unknown power source stays blank in CSV");
            Check(!sources.Data.First().Discharge.HasValue && sources.Last.Discharge==10,"only valid discharge readings contribute to battery draw");
        }
        static void JournalTest(){
            var s=new Sim {Battery=true};
            string path=System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"mock-session-"+Guid.NewGuid().ToString("N")+".bin");
            var plan=new UltraPlan(s,path);plan.Enable(true,true);
            Check(File.Exists(path) && s.Selected!=s.First,"protected session state");
            new UltraPlan(s,path).Recover();
            Check(!File.Exists(path) && s.Selected==s.First && s.LightAt==85 && s.RefreshAt==144 && s.Copy==Guid.Empty,"simulated crash recovery");
        }
        static void Check(bool good,string what) {
            if(!good) throw new Exception("Test failed "+what);
            Console.WriteLine("[OK] "+what);
        }
        static void TestEvents() {
            var inv=new Inventory();
            var d=new Item(@"USB\VID_BEEF&PID_F00D\FAKE_SERIAL") {Name="=1+1"};
            inv.Seed(new Item[0]);
            var at=DateTime.Now;
            inv.Arrive(d,"PnP",at);
            inv.Arrive(d,"PnP",at);
            inv.UpdateIds(new[]{d.Id},true,id=>d,false);
            inv.Depart(d.Id,"PnP",at.AddMilliseconds(10));
            inv.UpdateIds(new string[0],true,id=>d,false);
            Check(inv.Pending.Count==2 && !inv.All.Any() && inv.Pending[1].Device.Pair=="BEEF:F00D","short arrival, duplicate, removal, VID/PID");
            string csv=Exporter.Write(new[]{d},inv.Pending);
            Check(!csv.Contains("FAKE_SERIAL") && csv.Contains("'=1+1") && csv.Contains("BEEF") && Exporter.Cell("a\"b")=="\"a\"\"b\"","CSV, serial omitted, formula escaping");
            Item port=new Item("HUBPORT\\1") {IsPort=true,State="A"};
            inv.Seed(new[]{port});
            inv.UpdatePorts(new List<Item>(),1);
            Check(inv.All.Count()==1 && inv.Pending.Count==2,"failed hub read is not a disconnection");
            inv.UpdatePorts(new List<Item>{new Item(port.Id) {IsPort=true,State="B",Error=true}},0);
            Check(inv.Pending.Count==3 && inv.Pending[2].Usb && inv.Pending[2].Previous=="A","USB port status change without PnP device");
            inv.Seed(new[]{new Item(@"HID\ABC\X")});
            inv.UpdateIds(new string[0],true,id=>d,false);
            Check(inv.All.Count()==2,"USB check does not remove other classes");
        }
        static void Render(Shell s,int width,int height,string path) {
            var size=new Size(width,height);
            s.Root.Measure(size);s.Root.Arrange(new Rect(size));s.Root.UpdateLayout();
            var frame=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
            frame.Render(s.Root);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(frame));
            using(var target=File.Create(path)) encoder.Save(target);
        }
        static BatterySample Reading(DateTime at,double watts) {
            return new BatterySample {Known=true,Present=true,Percent=79,At=at,Watts=watts,Charging=watts>0,Discharging=watts<0};
        }
        static void TestEnergy() {
            Check(!Nvidia.PowerReading(749670,95000,false).HasValue &&
                !Nvidia.PowerReading(749670,0,true).HasValue &&
                !Nvidia.PowerReading(0,0,false).HasValue &&
                Nvidia.PowerReading(4220,95000,false)==4.22 &&
                Nvidia.PowerReading(31000,0,false)==31,"NVML warm-up and outlier rejection");
            var t=new DateTime(2026,1,1,10,0,0);
            var l=new EnergyLog();
            for(int i=0;i<=360;i++) l.Add(Reading(t.AddSeconds(i),-10));
            for(int i=361;i<=541;i++) l.Add(Reading(t.AddSeconds(i),20));
            l.Add(Reading(t.AddSeconds(1500),20));
            Check(Math.Abs(l.InWh-1)<0.00001 && Math.Abs(l.OutWh-1)<0.00001,"Wh integration, sign, gap and direction changes");
            Check(l.Csv().Contains(UiText.Get("Nabíjení (W)")) && l.Csv().Contains(UiText.Get("Vybíjení (W)")),"battery CSV");
            var sys=new byte[32];sys[1]=1;sys[3]=1;BitConverter.GetBytes(-14500).CopyTo(sys,16);
            Check(BatterySample.Parse(sys).Watts==-14.5 && BatterySample.Parse(sys).CanCompare,"discharge mW");
            BitConverter.GetBytes(Int32.MinValue).CopyTo(sys,16);
            Check(!BatterySample.Parse(sys).Watts.HasValue,"unknown sensor rate is missing");
            byte[] config=new byte[21];
            config[12]=9;config[13]=2;config[14]=9;config[17]=3;config[20]=50;
            Check(Hardware.DecodeMax(config,3,false)==100 && Hardware.DecodeMax(config,3,true)==400,"active USB configuration, USB 2 and SuperSpeed");
            Check(Hardware.DecodeMax(config,1,false)==null && Hardware.DecodeMax(new byte[4],1,false)==null,"no reading for wrong configuration or truncated descriptor");
            for(int noise=0;noise<2;noise++) {
                var test=new Comparison();
                for(int phase=0;phase<3;phase++) {
                    var now=t.AddSeconds(phase*40);
                    test.Begin(now);
                    for(int i=1;i<=30;i++) test.Feed(Reading(now.AddSeconds(i),-11-(phase==1?4:0)-(noise==1 && phase==2?7:0)));
                }
                Check(test.Done && test.Result.Contains(noise==0?UiText.Get("Odhad"):UiText.Get("nelze")),noise==0?"stable comparison":"drift rejected");
            }
            var ac=new Comparison();ac.Begin(t);ac.Feed(new BatterySample {At=t.AddSeconds(5),Ac=true});
            Check(ac.Done && ac.Result.Contains(UiText.Get("adaptéru")),"AC interruption");
            var paused=new Comparison();paused.Begin(t);
            for(int i=1;i<=30;i++) paused.Feed(Reading(t.AddSeconds(i),-11));
            paused.Begin(t.AddSeconds(121));
            Check(paused.Done && !paused.Running && paused.Result.Contains(UiText.Get("Pauza byla příliš dlouhá. Zkus test znovu.")),"pause timeout applies before a new sample arrives");
            var backwards=new Comparison();backwards.Begin(t);
            backwards.Feed(Reading(t.AddSeconds(2),-11));
            backwards.Feed(Reading(t.AddSeconds(1),-11));
            Check(backwards.Done && !backwards.Running,"reject a backwards sample clock");
        }
        static void TestShell() {
            new Application();
            using(var shell=new Shell()) {
                var sample=new Item(@"USB\VID_1234&PID_BBCC\TESTUNIT") { Name=UiText.Get("Testovací čtečka karet"), Company="Test Devices", State=UiText.Get("Aktivní"),Location="Port_#0002.Hub_#0001",Service="usbccgp",Driver="10.0.26100.1",Kind="USB",HardwareId=@"USB\VID_1234&PID_BBCC&REV_0201"};
                var items=new List<Item> {sample};
                for(int i=1;i<=12;i++) items.Add(new Item(@"USB\VID_ABCD&PID_D"+i.ToString("000")+@"\TEST") {Name=UiText.Get("Zařízení USB ")+i,Kind="USB",State=UiText.Get("Aktivní")});
                items.Add(new Item(@"USB\VID_AB00&PID_1234\TEST") {Name=UiText.Get("Složené zařízení USB, chyba identifikace"),Error=true,State=UiText.Get("Kód 43"),Kind="Unknown"});
                items.Add(new Item(@"HID\ABC\TEST") {Name=UiText.Get("Klávesnice HID"),Kind="HIDClass"});
                items.Add(new Item(@"HUBPORT\ABC\2") {Name=UiText.Get("Rozbočovač 1  ·  Port 2"),Kind="USB port",Port=2,NoData=true,IsPort=true,State=UiText.Get("Bez datového spojení")});
                var frame=new Frame{At=DateTime.Now,Devices=items,HasNative=true,Changes=new List<Change>()};
                shell.Update(frame);
                var nav=shell.Part<ListBox>("Nav");var rows=shell.Part<ListBox>("Rows");var search=shell.Part<TextBox>("Search");
                Check(nav.SelectedIndex==0,"notebook default");nav.SelectedIndex=2;Check(rows.Items.Count==14,"USB list");
                var path=AppDomain.CurrentDomain.BaseDirectory;
                rows.SelectedIndex=1;
                Render(shell,1164,728,System.IO.Path.Combine(path,"test-wide.png"));
                search.Text="bbcc";Check(rows.Items.Count==1,"search by PID");
                search.Text="missing";Check(rows.Items.Count==0 && !shell.Part<Button>("Save").IsEnabled,"empty filter");
                nav.SelectedIndex=3;Check(rows.Items.Count==0,"empty serial ports");
                nav.SelectedIndex=1;Check(rows.Items.Count==15,"all devices, no duplicate hubs");
                nav.SelectedIndex=4;Check(rows.Items.Count==1,"HID filter");
                nav.SelectedIndex=6;Check(rows.Items.Count==1,"USB hub filter");
                nav.SelectedIndex=7;Check(rows.Items.Count==1,"problem filter");
                shell.Part<Button>("Test").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(nav.SelectedIndex==8,"interactive test opens event log");
                items.Remove(sample);
                frame.Changes.Add(new Change{Action=UiText.Get("Připojeno"),At=DateTime.Now,Device=sample,Channel="Plug and Play"});
                frame.Changes.Add(new Change{Action=UiText.Get("Odpojeno"),At=DateTime.Now,Device=sample,Channel="Windows"});
                shell.Update(frame);
                Check(((LineItem)rows.SelectedItem).Device.Pair=="1234:BBCC" && rows.Items.Count==2,"history preserves disconnected device details");
                shell.Part<Button>("Test").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(shell.Part<TextBlock>("TestTitle").Text.Contains(UiText.Get("USB ve Windows: 1")),"test result distinguishes unique items");
                Render(shell,890,550,System.IO.Path.Combine(path,"test-small.png"));
                Console.WriteLine("Small layout measured: {0} x {1}",shell.Root.ActualWidth,shell.Root.ActualHeight);
                Check(Math.Abs(shell.Root.ActualWidth-890)<1 && Math.Abs(shell.Root.ActualHeight-550)<1,"small layout within one DIP after pixel rounding");
                nav.SelectedIndex=10;
                var time=DateTime.Now;
                shell.AddBattery(new BatterySample{Known=true,Ac=true,At=time,Present=true,Percent=100});
                Check(!shell.Part<Button>("Compare").IsEnabled && shell.Part<ComboBox>("PickPort").SelectedIndex==0,"battery comparison disabled on AC + selected port");
                Render(shell,1164,728,System.IO.Path.Combine(path,"test-energy.png"));
                for(int i=1;i<=128;i++) shell.AddBattery(Reading(time.AddSeconds(i),-12+Math.Sin(i*0.25)+Math.Cos(i*0.95)));
                Render(shell,890,550,System.IO.Path.Combine(path,"test-energy-small.png"));
                Check(shell.Part<Button>("Compare").IsEnabled && shell.Part<Canvas>("Curve").Children.Count>0,"comparison available and chart on discharge");
                nav.SelectedIndex=6;
                Check(rows.Items.Count==1 && shell.Part<Border>("TestPanel").Visibility==Visibility.Visible,"return from power view");
                nav.SelectedIndex=0;
                shell.Part<Button>("GpuToggle").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                shell.Push(new Metric{At=time,GpuW=18});
                shell.Push(new Metric{At=time.AddSeconds(2),GpuW=18});
                string total=shell.Part<TextBlock>("WattInfo").Text;
                Check(total.Contains("NVIDIA "+0.01.ToString("F3")+" Wh") && !total.Contains("CPU"),"show NVIDIA energy without CPU counters");
                for(int i=0;i<60;i++){
                    var stamp=time.AddSeconds(400+i*2);
                    var s=Reading(stamp,-31-Math.Sin(i*0.3)*2-((i%7)*0.4));
                    s.RemainingWh=42;s.FullWh=54.9;
                    shell.AddBattery(s);
                    var v=new Metric {At=stamp,Discharge=-s.Watts,CpuPc=14,CpuW=15+Math.Cos(i*0.3)*3+i%3,CoresW=11.2,Memory=14.9,Total=23.8,
                        Disk=2.3,GpuName="RTX 3050 6GB",GpuPc=5,GpuW=5+0.7*Math.Sin(i*0.65),Hertz=144,Brightness=80};
                    v.Apps=new List<HotProcess>{new HotProcess{Name="Editor",Load=5.8},new HotProcess{Name=UiText.Get("Prohlížeč"),Load=4.4},new HotProcess{Name=UiText.Get("Přehrávač"),Load=1.6},new HotProcess{Name="Sonda",Load=0.1}};
                    shell.Push(v);
                }
                Render(shell,1164,728,System.IO.Path.Combine(path,"test-notebook.png"));
                Check(shell.Part<Canvas>("WattChart").Children.Count==3,"battery, CPU and NVIDIA chart");
                Check(shell.Part<TextBlock>("Lifetime").Text.Contains(UiText.Get("Odhad")),"time left after enough discharge readings");
                Render(shell,890,550,System.IO.Path.Combine(path,"test-notebook-small.png"));
            }
        }
        static void LiveUi() {
            var application=new Application();
            using(var shell=new Shell()) {
                var menu=shell.Part<ListBox>("Nav");var rows=shell.Part<ListBox>("Rows");
                var timer=new System.Windows.Threading.DispatcherTimer { Interval=TimeSpan.FromMilliseconds(250) };
                var watch=Stopwatch.StartNew();
                DateTime? start=null;
                bool ok=false;
                timer.Tick+=delegate {
                    if(watch.Elapsed.TotalSeconds>55) { timer.Stop();application.Shutdown();return; }
                    if(!start.HasValue) {
                        if(!shell.Part<Button>("Test").IsEnabled || ((Category)menu.Items[9]).Count<0) return;
                        for(int i=1;i<10;i++) {
                            menu.SelectedIndex=i;
                            Check(((Category)menu.Items[i]).Count==rows.Items.Count,"live category "+i+" count="+rows.Items.Count);
                        }
                        menu.SelectedIndex=6;
                        Console.WriteLine("Live hub access: "+shell.Part<TextBlock>("Footer").Text);
                        menu.SelectedIndex=10;
                        Check(shell.Part<ComboBox>("PickPort").Items.Count==((Category)menu.Items[6]).Count,"live power picker matches USB ports");
                        Console.WriteLine("Battery: "+shell.Part<TextBlock>("BatteryMode").Text);
                        var size=new Size(1164,728);
                        shell.Root.Measure(size);shell.Root.Arrange(new Rect(size));shell.Root.UpdateLayout();
                        shell.BeginTest();
                        start=DateTime.Now;
                        Console.Out.Flush();
                    } else if((DateTime.Now-start.Value).TotalSeconds>31) {
                        ok=shell.Part<Button>("Test").Content.ToString()==UiText.Get("Nový test") && shell.Part<TextBlock>("Mode").Text==UiText.Get("Sledování běží");
                        Console.WriteLine("Test USB: "+shell.Part<TextBlock>("TestTitle").Text);
                        timer.Stop();application.Shutdown();
                    }
                };
                shell.Start(false);timer.Start();application.Run();
                Check(ok,"GUI model + live hardware + 30s test timeout");
            }
        }
        [STAThread] public static void Main(string[] args) {
            TestEvents();
            TestEnergy();
            ProfileTests();
            if(args.Length>0 && args[0]=="journal"){JournalTest();return;}
            if(args.Length>0 && args[0]=="ui") { TestShell(); return; }
            if(args.Length>0 && args[0]=="live") { LiveUi(); return; }
            int seconds=args.Length>0?Int32.Parse(args[0]):3;
            var ready=new ManualResetEvent(false);
            int changes=0,usb=0,ports=0,errors=0;
            Frame last=null;
            using(var sensor=new Sensor(delegate(Frame f) {
                if(f.Error!="") { Console.WriteLine("ERROR "+f.Error); errors++; return; }
                if(last==null) {
                    var all=f.Devices.Where(d=>!d.IsPort).ToList();
                    var hubs=f.Devices.Where(d=>d.IsPort).ToList();
                    Console.WriteLine("READY {0:HH:mm:ss.fff} until {1:HH:mm:ss.fff} PnP={2} USB={3} native={4} USBports={5} connected={6} hubFailures={7} problems={8}",
                        f.At,f.At.AddSeconds(seconds),all.Count,all.Count(d=>d.Bus=="USB"),f.HasNative,hubs.Count,hubs.Count(d=>!d.NoData),f.Denied,f.Devices.Count(d=>d.Error));
                    Console.Out.Flush();
                }
                last=f;
                foreach(var e in f.Changes) {
                    changes++; if(e.Usb) usb++; if(e.Device.IsPort) ports++;
                    Console.WriteLine("{0} {1} {2} {3} {4} {5}",e.Time,e.Channel,e.Action,e.Device.IsPort?e.Device.Name:e.Device.Bus,e.Device.Pair,e.Device.State);
                    Console.Out.Flush();
                }
                ready.Set();
            })) {
                sensor.Start();
                Check(ready.WaitOne(12000),"initial inventory");
                Thread.Sleep(seconds*1000);
            }
            Console.WriteLine("FINISHED {0:HH:mm:ss.fff} all={1} usb={2} ports={3} errors={4}",DateTime.Now,changes,usb,ports,errors);
            Check(errors==0 && last.Devices.Count>0,"measurement finished");
        }
    }
}
