using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Sonda {
    // All four handles share a single PDH sampling clock. Watts for PP0 are a subset of PKG.
    internal sealed class Counters : IDisposable {
        [DllImport("pdh.dll", CharSet=CharSet.Unicode)] static extern uint PdhOpenQuery(string source,IntPtr context,out IntPtr q);
        [DllImport("pdh.dll", CharSet=CharSet.Unicode,ExactSpelling=true)] static extern uint PdhAddEnglishCounterW(IntPtr q,string path,IntPtr ctx,out IntPtr target);
        [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(IntPtr q);
        [DllImport("pdh.dll")] static extern uint PdhCloseQuery(IntPtr q);
        [StructLayout(LayoutKind.Explicit)] struct Value { [FieldOffset(0)] public uint State; [FieldOffset(8)] public double Number; }
        [DllImport("pdh.dll")] static extern uint PdhGetFormattedCounterValue(IntPtr h,uint flags,IntPtr type,out Value val);
        IntPtr query;
        readonly IntPtr[] counters=new IntPtr[4];
        public Counters() {
            if(PdhOpenQuery(null,IntPtr.Zero,out query)!=0) {query=IntPtr.Zero;return;}
            string[] paths={@"\Energy Meter(RAPL_Package0_PKG)\Power",@"\Energy Meter(RAPL_Package0_PP0)\Power",@"\Processor(_Total)\% Processor Time",@"\PhysicalDisk(_Total)\Disk Bytes/sec"};
            for(int i=0;i<paths.Length;i++)
                if(PdhAddEnglishCounterW(query,paths[i],IntPtr.Zero,out counters[i])!=0) counters[i]=IntPtr.Zero;
            PdhCollectQueryData(query);
        }
        double? Read(int i,double scale) {
            Value value;
            if(counters[i]==IntPtr.Zero || PdhGetFormattedCounterValue(counters[i],0x8200,IntPtr.Zero,out value)!=0 ||
               value.State>1 || Double.IsNaN(value.Number) || Double.IsInfinity(value.Number) || value.Number<0) return null;
            return value.Number/scale;
        }
        public void Sample(Metric m) {
            if(query==IntPtr.Zero || PdhCollectQueryData(query)!=0) return;
            m.CpuW=Read(0,1000);m.CoresW=Read(1,1000);
            if(m.CpuW<=0 || m.CpuW>1000) m.CpuW=null;
            if(m.CoresW<=0 || m.CoresW>1000) m.CoresW=null;
            m.CpuPc=Read(2,1);m.Disk=Read(3,1000000);
        }
        public void Dispose(){if(query!=IntPtr.Zero) {PdhCloseQuery(query);query=IntPtr.Zero;}}
    }

    // Only opt into NVML from the system driver directory. Do not initialize a sleeping GPU on startup.
    internal sealed class Nvidia : IDisposable {
        const string dll="nvml.dll";
        [DllImport(dll),DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern int nvmlInit_v2();
        [DllImport(dll),DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern int nvmlShutdown();
        [DllImport(dll),DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern int nvmlDeviceGetHandleByIndex_v2(uint i,out IntPtr card);
        [DllImport(dll,CharSet=CharSet.Ansi,ExactSpelling=true),DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern int nvmlDeviceGetName(IntPtr h,StringBuilder name,uint length);
        [DllImport(dll),DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern int nvmlDeviceGetPowerUsage(IntPtr h,out uint mw);
        [DllImport(dll),DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern int nvmlDeviceGetPowerManagementLimitConstraints(IntPtr h,out uint minimum,out uint maximum);
        [StructLayout(LayoutKind.Sequential)] struct Work { public uint Gpu, Memory; }
        [DllImport(dll),DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern int nvmlDeviceGetUtilizationRates(IntPtr h,out Work util);
        IntPtr card; bool loaded;
        uint maxPower;
        bool firstSample=true;
        string name="NVIDIA";
        public Nvidia() {
            try {
                if(nvmlInit_v2()!=0) return;
                loaded=true;
                if(nvmlDeviceGetHandleByIndex_v2(0,out card)!=0) {card=IntPtr.Zero;return;}
                var s=new StringBuilder(160);
                if(nvmlDeviceGetName(card,s,160)==0) name=s.ToString().Replace("NVIDIA GeForce ","").Replace(" Laptop GPU","");
                try {
                    uint min,max;
                    if(nvmlDeviceGetPowerManagementLimitConstraints(card,out min,out max)==0 &&
                       max>=min && max>=1000 && max<=1500000) maxPower=max;
                } catch(EntryPointNotFoundException) { }
            } catch(Exception) {Dispose();}
        }
        // The first sample after wake can be stale. Allow modest excursions above
        // the configurable board limit. Missing values must not contribute to Wh.
        internal static double? PowerReading(uint mw,uint max,bool waking) {
            if(waking || mw==0 || mw>=1500000 || (max>0 && mw>1.5*max)) return null;
            return mw/1000.0;
        }
        public void Read(Metric m) {
            m.GpuName=card==IntPtr.Zero?UiText.Get("NVML není dostupné"):name;
            if(card==IntPtr.Zero) return;
            try {
                uint mw;Work w;
                if(nvmlDeviceGetPowerUsage(card,out mw)==0) {
                    m.GpuW=PowerReading(mw,maxPower,firstSample);
                    firstSample=false;
                }
                if(nvmlDeviceGetUtilizationRates(card,out w)==0 && w.Gpu<=100) m.GpuPc=w.Gpu;
            } catch(Exception) {Dispose();}
        }
        public void Dispose(){card=IntPtr.Zero;if(loaded){loaded=false;try{nvmlShutdown();}catch(Exception){}}}
    }
    internal class HotProcess {
        public string Name {get;set;}
        public double Load {get;set;}
        public string Percent {get{return Load.ToString("0.0")+" %";}}
    }
    internal sealed class AppUsage {
        struct Cpu {public string Name; public double Seconds;}
        Dictionary<int,Cpu> last;
        readonly Stopwatch elapsed=Stopwatch.StartNew();
        public List<HotProcess> Poll() {
            var next=new Dictionary<int,Cpu>();
            var result=new Dictionary<string,double>(StringComparer.OrdinalIgnoreCase);
            double interval=elapsed.Elapsed.TotalSeconds;
            elapsed.Restart();
            foreach(var p in Process.GetProcesses()) {
                try {
                    if(p.Id<=4) continue;
                    Cpu old,now=new Cpu {Name=p.ProcessName,Seconds=p.TotalProcessorTime.TotalSeconds};
                    next[p.Id]=now;
                    if(last==null || !last.TryGetValue(p.Id,out old) || old.Name!=now.Name || interval<=0) continue;
                    double amount=(now.Seconds-old.Seconds)*100/interval/Environment.ProcessorCount;
                    if(amount<=0 || amount>102) continue;
                    double prev;result.TryGetValue(now.Name,out prev); result[now.Name]=prev+amount;
                } catch(Exception) {} finally {p.Dispose();}
            }
            last=next;
            return result.Where(x=>x.Value>=0.05).OrderByDescending(x=>x.Value).Take(4).Select(x=>new HotProcess{Name=x.Key,Load=Math.Min(100,x.Value)}).ToList();
        }
    }

    internal class Metric {
        public DateTime At;
        public double? CpuW,CoresW,CpuPc,GpuW,GpuPc,Disk,Memory,Total,Discharge;
        public string GpuName="";
        public bool? Ac;
        public bool Ultra;
        public int? Brightness;
        public int Hertz;
        public List<HotProcess> Apps;
        public void RecordBattery(BatterySample s) {
            Ac=s.Known && (s.Ac || s.Present)?(bool?)s.Ac:null;
            Discharge=s.CanCompare?-s.Watts:null;
        }
        public static string Display(double? n,string unit,string format) { return n.HasValue?n.Value.ToString(format)+" "+unit:"—"; }
        public static string Watts(double? value) {return Display(value,"W","0.0");}
        public static string Percent(double? value) {return Display(value,"%","0");}
    }
    internal sealed class MetricLog {
        public readonly Queue<Metric> Data=new Queue<Metric>(),Recent=new Queue<Metric>();
        public double CpuWh,GpuWh;
        public int CpuIntervals,GpuIntervals;
        public Metric Last;
        public void Add(Metric v) {
            if(Last!=null) {
                double dt=(v.At-Last.At).TotalSeconds;
                if(dt>0 && dt<=12) {
                    if(v.CpuW.HasValue && Last.CpuW.HasValue) {CpuWh+=(v.CpuW.Value+Last.CpuW.Value)*dt/7200;CpuIntervals++;}
                    if(v.GpuW.HasValue && Last.GpuW.HasValue) {GpuWh+=(v.GpuW.Value+Last.GpuW.Value)*dt/7200;GpuIntervals++;}
                }
            }
            Data.Enqueue(v); Recent.Enqueue(v); Last=v;
            while(Recent.Count>130 || (v.At-Recent.Peek().At).TotalSeconds>120) Recent.Dequeue();
            while(Data.Count>43200 || (v.At-Data.Peek().At).TotalHours>24) Data.Dequeue();
        }
        public string Export() {
            var lines=new StringBuilder(UiText.Get("Čas;Zdroj;Ultra;Výkon z baterie W;CPU celkem W;Z toho jádra W;Využití CPU %;NVIDIA W;Využití GPU %;RAM GiB;Disk MB/s;Jas %;Frekvence Hz\r\n"));
            foreach(var v in Data) {
                var source=!v.Ac.HasValue?"":v.Ac.Value?UiText.Get("Síť"):UiText.Get("Baterie");
                object[] values={v.At.ToString("yyyy-MM-dd HH:mm:ss.fff"),source,v.Ultra?UiText.Get("Ano"):UiText.Get("Ne"),v.Discharge,v.CpuW,v.CoresW,v.CpuPc,v.GpuW,v.GpuPc,v.Memory,v.Disk,v.Brightness,v.Hertz==0?(int?)null:v.Hertz};
                lines.AppendLine(String.Join(";",values.Select(x=>x==null?"":x is double?((double)x).ToString("F3"):x.ToString())));
            }
            return lines.ToString();
        }
    }
    internal sealed class Telemetry : IDisposable {
        [StructLayout(LayoutKind.Sequential)] struct Memory { public uint Length,Load;public ulong Total,Available,TotalPage,AvailablePage,TotalVirtual,AvailableVirtual,Extended; }
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref Memory data);
        readonly Action<Metric> send; readonly Thread worker;
        readonly AutoResetEvent changed=new AutoResetEvent(false);
        volatile bool stop=false,gpu=false;
        public volatile bool Ultra=false,Quiet=false;
        public Telemetry(Action<Metric> publish) {
            send=publish;
            worker=new Thread(Run) { IsBackground=true,Priority=ThreadPriority.BelowNormal,Name="Sonda měření" };
            worker.Start();
        }
        public void SetGpu(bool on) {gpu=on;changed.Set();}
        public void Wake(){changed.Set();}
        public void Dispose(){stop=true;changed.Set();if(worker.Join(1200))changed.Dispose();}
        void Run(){
            Nvidia nv=null;
            var apps=new AppUsage();
            var sw=Stopwatch.StartNew();
            long appAt=0,panelAt=0;
            List<HotProcess> loads=new List<HotProcess>();
            int? light=null;int hz=0;
            try {
                using(var counters=new Counters()){
                    while(!stop) {
                        var v=new Metric {At=DateTime.Now,Ultra=Ultra};
                        try {
                            v.RecordBattery(BatterySample.Read());
                            counters.Sample(v);
                            if(gpu) { if(nv==null) nv=new Nvidia();nv.Read(v); }
                            else if(nv!=null) {nv.Dispose();nv=null;}
                            Memory info=new Memory {Length=64};
                            if(GlobalMemoryStatusEx(ref info)) {v.Total=info.Total/1073741824.0;v.Memory=(info.Total-info.Available)/1073741824.0;}
                            if(sw.ElapsedMilliseconds>=appAt && !Quiet) {loads=apps.Poll(); appAt=sw.ElapsedMilliseconds+(Ultra?13000:6000);}
                            if(sw.ElapsedMilliseconds>=panelAt && !Quiet) {
                                light=PanelControl.Brightness();hz=PanelControl.Hz();
                                panelAt=sw.ElapsedMilliseconds+(Ultra?30000:12000);
                            }
                            v.Brightness=light;v.Hertz=hz;v.Apps=loads;
                        } catch(Exception) {}
                        if(!stop) send(v);
                        changed.WaitOne(Quiet?8000:Ultra?4000:2000);
                    }
                }
            } finally { if(nv!=null) nv.Dispose(); }
        }
    }
}
