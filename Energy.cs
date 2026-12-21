using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Sonda {
    internal class UsbPower {
        public string Note="",Connector="",Pair="";
        public int? MilliAmps;
        public int? Error;
        public bool Identified;
        public string Headline {
            get {
                if(MilliAmps.HasValue) return UiText.Get("Deklarované maximum    ")+MilliAmps.Value+" mA    ·    "+(MilliAmps.Value*0.005).ToString("F2")+UiText.Get(" W při 5 V");
                return Identified?UiText.Get("Bez údaje o maximálním proudu"):UiText.Get("Skutečný odběr není známý");
            }
        }
        public string Summary {
            get {return String.Join("   ·   ",new[]{Connector,Pair,Note}.Where(s=>s!=""));}
        }
    }

    internal static partial class Hardware {
        // Only standard reads through the hub. No port reset, power switching, or vendor requests.
        static byte[] Query(SafeFileHandle h,uint control,byte[] input,out int error) {
            IntPtr mem=Marshal.AllocHGlobal(input.Length);
            try {
                Marshal.Copy(input,0,mem,input.Length);
                uint n;
                bool success=DeviceIoControl(h,control,mem,(uint)input.Length,mem,(uint)input.Length,out n,IntPtr.Zero);
                error=success?0:Marshal.GetLastWin32Error();
                if(!success || n>input.Length || n==0) return new byte[0];
                var copy=new byte[(int)n];Marshal.Copy(mem,copy,0,(int)n);return copy;
            } finally {Marshal.FreeHGlobal(mem);}
        }
        static byte[] PortInput(int port,int length) {
            var data=new byte[length];BitConverter.GetBytes(port).CopyTo(data,0);return data;
        }
        static byte[] Descriptor(SafeFileHandle h,int port,byte kind,byte index,int length,out int error) {
            byte[] b=PortInput(port,length+12);
            b[4]=0x80;b[5]=6;b[6]=index;b[7]=kind;
            BitConverter.GetBytes((ushort)length).CopyTo(b,10);
            return Query(h,0x220410,b,out error);
        }
        internal static int? DecodeMax(byte[] conf,int active,bool super) {
            if(active==0 || conf.Length<21 || conf[12]!=9 || conf[13]!=2 || conf[17]!=active ||
               BitConverter.ToUInt16(conf,14)<9 || BitConverter.ToUInt16(conf,14)>conf.Length-12) return null;
            return conf[20]*(super?8:2);
        }
        public static UsbPower PowerOf(Item port) {
            var p=new UsbPower();
            if(port==null || !port.IsPort || port.Port<1 || port.Port>255 || String.IsNullOrEmpty(port.Parent))
                throw new InvalidOperationException(UiText.Get("Neplatný port USB."));
            IntPtr names=Marshal.AllocHGlobal(8192);
            string path;
            try {
                Marshal.WriteInt32(names,0);
                if(CM_Get_Device_Interface_ListW(ref HubClass,port.Parent,names,4096,0)!=0 ||
                   String.IsNullOrEmpty(path=Marshal.PtrToStringUni(names)) || path.Length>=4095 ||
                   Marshal.ReadInt16(names,(path.Length+1)*2)!=0)
                    throw new InvalidOperationException(UiText.Get("Rozbočovač nelze jednoznačně určit. Obnov seznam pomocí F5."));
            } finally {Marshal.FreeHGlobal(names);}
            using(var h=CreateFileW(path,0,3,IntPtr.Zero,3,0,IntPtr.Zero)) {
                if(h.IsInvalid) throw new InvalidOperationException(UiText.Get("Windows neumožnily přečíst rozbočovač."));
                int err;
                var c=Query(h,0x220458,PortInput(port.Port,4096),out err);
                if(c.Length>=16) {
                    int props=BitConverter.ToInt32(c,8);
                    p.Connector=(props&8)!=0?"USB-C":(props&1)!=0?UiText.Get("Přístupný port"):UiText.Get("Interní port");
                    int partner=BitConverter.ToUInt16(c,14);
                    if(partner>0) p.Connector+=UiText.Get("  ·  sdílený konektor s portem ")+partner;
                }
                var state=Query(h,0x220448,PortInput(port.Port,4096),out err);
                if(state.Length<35) throw new InvalidOperationException(UiText.Get("Stav portu není k dispozici. Kód ")+err+".");
                int status=BitConverter.ToInt32(state,31);
                if(status!=0 && status!=1) {
                    p.Note=UiText.Get("Stav portu: ")+(status>1 && status<PortStates.Length?PortStates[status]:status.ToString())+".";
                    return p;
                }
                // A request sent to an empty hub port normally never reaches a physical device.
                var device=Descriptor(h,port.Port,1,0,18,out err);
                if(status==0) {
                    if(device.Length>=30 && device[12]==18 && device[13]==1)
                        p.Note=UiText.Get("Během čtení se změnil stav. Zkontroluj port znovu.");
                    else {
                        p.Error=err;
                        p.Note=UiText.Get("Bez datového spojení. ")+(err!=0?UiText.Get("Kód Windows ")+err+". ":"")+UiText.Get("Zařízení se přesto může nabíjet.");
                    }
                    return p;
                }
                if(state[4]!=18 || state[5]!=1) { p.Note=UiText.Get("Zařízení nemá čitelný popis USB."); return p; }
                p.Pair=BitConverter.ToUInt16(state,12).ToString("X4")+":"+BitConverter.ToUInt16(state,14).ToString("X4");
                if(p.Pair!=port.Pair || (device.Length>=30 && !state.Skip(4).Take(18).SequenceEqual(device.Skip(12).Take(18)))) {
                    p.Note=UiText.Get("Zařízení se změnilo. Počkej na aktualizaci a dotaz zopakuj.");return p;
                }
                p.Identified=true;
                int active=state[22];
                if(active==0){p.Note=UiText.Get("Windows nemají aktivní konfiguraci USB.");return p;}
                var v=PortInput(port.Port,16);v[4]=16;v[8]=4;
                var speed=Query(h,0x22045C,v,out err);
                bool super=speed.Length>=16 ? (speed[12]&1)!=0 : state[23]>=3;
                if(speed.Length<16 && !super && BitConverter.ToUInt16(state,6)>=0x0300) {
                    p.Note=UiText.Get("Rychlost připojení nelze spolehlivě ověřit.");return p;
                }
                for(int index=0;index<Math.Min(16,(int)state[21]);index++) {
                    var config=Descriptor(h,port.Port,2,(byte)index,65535,out err);
                    p.MilliAmps=DecodeMax(config,active,super);
                    if(p.MilliAmps.HasValue) break;
                }
                var check=Query(h,0x220448,PortInput(port.Port,4096),out err);
                if(check.Length<35 || BitConverter.ToInt32(check,31)!=1 || !state.Skip(4).Take(23).SequenceEqual(check.Skip(4).Take(23))) {
                    p.MilliAmps=null;p.Note=UiText.Get("Připojení se během kontroly změnilo. Zopakuj dotaz."); return p;
                }
                p.Note=p.MilliAmps.HasValue ? UiText.Get("USB hlásí limit konfigurace. Okamžitý proud ani napětí neměří.") : UiText.Get("Aktivní konfigurace neposkytla čitelný údaj bMaxPower.");
                return p;
            }
        }
    }

    internal class BatterySample {
        [DllImport("powrprof.dll")]
        static extern int CallNtPowerInformation(int level,IntPtr input,int inputLength,[Out] byte[] output,int outputLength);
        public DateTime At=DateTime.Now;
        public bool Known,Ac,Present,Charging,Discharging;
        public int? Percent;
        // Watts flowing into the notebook battery. Negative means discharge. Missing is not zero.
        public double? Watts,RemainingWh,FullWh;
        public bool CanCompare {get{return Known && Present && !Ac && Discharging && Watts.HasValue && Watts.Value<0;}}
        public string Mode {get {
            if(!Known) return UiText.Get("Stav není k dispozici");
            if(!Present) return UiText.Get("Bez baterie");
            if(Charging) return UiText.Get("Nabíjení baterie");
            if(Discharging) return UiText.Get("Vybíjení baterie");
            return Ac?UiText.Get("Napájení ze sítě"):UiText.Get("Baterie v klidu");
        }}
        public static BatterySample Read() {
            var data=new byte[32];
            if(CallNtPowerInformation(5,IntPtr.Zero,0,data,data.Length)!=0) return new BatterySample();
            return Parse(data);
        }
        internal static BatterySample Parse(byte[] b) {
            var s=new BatterySample {Known=true,Ac=b[0]!=0,Present=b[1]!=0,Charging=b[2]!=0,Discharging=b[3]!=0};
            if(!s.Present) return s;
            uint max=BitConverter.ToUInt32(b,8),left=BitConverter.ToUInt32(b,12);
            if(max>0 && max!=UInt32.MaxValue && left!=UInt32.MaxValue && left<=max) {
                s.Percent=(int)Math.Round(left*100.0/max);
                if(max>=2000 && max<=1000000) {s.RemainingWh=left/1000.0;s.FullWh=max/1000.0;}
            }
            int raw=BitConverter.ToInt32(b,16);
            if(raw!=Int32.MinValue && raw!=-1 && raw!=Int32.MaxValue &&
                ((raw<0 && s.Discharging && !s.Charging) || (raw>0 && s.Charging && !s.Discharging)))
                s.Watts=raw/1000.0;
            return s;
        }
    }

    internal sealed class EnergyLog {
        public readonly Queue<BatterySample> Samples=new Queue<BatterySample>();
        public readonly Queue<BatterySample> Recent=new Queue<BatterySample>();
        public BatterySample Last;
        public double InWh,OutWh;
        public long ValidIntervals;
        public void Add(BatterySample x) {
            if(Last!=null && x.Watts.HasValue && Last.Watts.HasValue) {
                double dt=(x.At-Last.At).TotalSeconds;
                if(dt>0 && dt<=3.5 && x.Ac==Last.Ac && Math.Sign(x.Watts.Value)==Math.Sign(Last.Watts.Value)) {
                    double wh=(x.Watts.Value+Last.Watts.Value)*0.5*dt/3600.0;
                    if(wh>0) InWh+=wh;else OutWh-=wh;
                    ValidIntervals++;
                }
            }
            Last=x; Samples.Enqueue(x);Recent.Enqueue(x);
            while(Recent.Count>126) Recent.Dequeue();
            while(Samples.Count>86400 || (x.At-Samples.Peek().At).TotalHours>24) Samples.Dequeue();
        }
        public string Csv() {
            var b=new StringBuilder(UiText.Get("Čas;Stav baterie;Na adaptéru;Zbývá (%);Nabíjení (W);Vybíjení (W)\r\n"));
            foreach(var s in Samples) b.AppendLine(String.Join(";",new[]{s.At.ToString("yyyy-MM-dd HH:mm:ss.fff"),s.Mode,
                !s.Known?"":s.Ac?UiText.Get("Ano"):UiText.Get("Ne"),s.Percent.HasValue?s.Percent.ToString():"",
                s.Watts>0?s.Watts.Value.ToString("F3"):"",s.Watts<0?(-s.Watts.Value).ToString("F3"):""}));
            return b.ToString();
        }
    }

    // Paired comparison of the whole computer while on battery. Never infers USB current.
    internal class Comparison {
        public int Phase;
        public bool Running,Done;
        public string Result="";
        public DateTime Began;
        readonly List<double> samples=new List<double>();
        readonly double[] median=new double[3],deviation=new double[3];
        DateTime previous;
        bool PauseExpired(DateTime now) {
            if(Phase==0 || (now>=previous && (now-previous).TotalSeconds<=90)) return false;
            Stop(UiText.Get("Pauza byla příliš dlouhá. Zkus test znovu."));
            return true;
        }
        public void Begin(DateTime now) {
            if(Done || Running || PauseExpired(now)) return;
            Began=previous=now; Running=true; samples.Clear();
        }
        public void Stop(string reason) { Result=reason; Running=false;Done=true; }
        static double Median(IEnumerable<double> list) {
            var a=list.OrderBy(n=>n).ToArray();
            return (a[a.Length/2]+a[(a.Length-1)/2])*0.5;
        }
        public void Feed(BatterySample s) {
            if(Done) return;
            if(!s.CanCompare) { Stop(UiText.Get("Měření skončilo. Notebook musí po celou dobu hlásit vybíjení baterie bez adaptéru."));return; }
            if(!Running) {
                PauseExpired(s.At);
                return;
            }
            double seconds=(s.At-Began).TotalSeconds;
            if(s.At<=previous || (s.At-previous).TotalSeconds>3.5) {Stop(UiText.Get("Během testu vypadly údaje baterie. Zkus měření znovu."));return;}
            previous=s.At;
            if(seconds>=5) samples.Add(-s.Watts.Value);
            if(seconds<30) return;
            if(samples.Count<18){Stop(UiText.Get("V tomto kroku chybí dostatek vzorků."));return;}
            double m=Median(samples);median[Phase]=m;
            deviation[Phase]=Median(samples.Select(x=>Math.Abs(x-m)));
            Running=false; Phase++;
            if(Phase<3) return;
            double change=median[1]-(median[0]+median[2])/2;
            double noise=Math.Max(0.35,Math.Max(Math.Abs(median[0]-median[2]),deviation.Max()*2));
            string values=String.Join("  /  ",median.Select(x=>x.ToString("F2")))+" W";
            if(change<=noise) Stop(UiText.Get("Nárůst nelze odlišit od běžného kolísání. Mediány ve třech krocích byly ")+values+".");
            else Stop(UiText.Get("Odhad navýšení odběru celého notebooku ≈ ")+change.ToString("F2")+UiText.Get(" W. Zahrnuje ztráty i jiné vlivy. Mediány: ")+values+".");
        }
    }
}
