using System;
using System.IO;
using System.Text;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Threading;
using System.Linq;
using System.Diagnostics;

namespace Sonda {
    internal sealed class Change {
        public Item Device;
        public DateTime At;
        public string Action;
        public string Channel;
        public string Previous="";
        public string Time {get{return At.ToString("HH:mm:ss.fff");}}
        public bool Usb {get{return Device.IsPort || Device.Bus=="USB" || Device.Bus=="USBSTOR";}}
    }

    // Only the acquisition thread modifies the inventory. Items are never mutated after publication.
    internal sealed class Inventory {
        static readonly StringComparer Match=StringComparer.OrdinalIgnoreCase;
        readonly Dictionary<string,Item> devices=new Dictionary<string,Item>(Match);
        internal readonly List<Change> Pending=new List<Change>();
        internal bool Dirty;
        internal IEnumerable<Item> All {get{return devices.Values;}}
        internal void Seed(IEnumerable<Item> items) {
            foreach(var d in items) devices[d.Id]=d;
            Dirty=true;
        }
        void AddEvent(Item d,string verb,string via,DateTime at,string before) {
            Pending.Add(new Change {Device=d,At=at,Action=verb,Channel=via,Previous=before});
            Dirty=true;
        }
        internal void Arrive(Item d,string via,DateTime at) {
            Item prev;
            if(!devices.TryGetValue(d.Id,out prev)) {
                devices[d.Id]=d;
                AddEvent(d,d.IsPort?UiText.Get("Nový port"):UiText.Get("Připojeno"),via,at,"");
            } else if(!prev.Equivalent(d) && (!d.Brief || prev.Brief)) {
                devices[d.Id]=d;
                Dirty=true;
                if(d.IsPort || d.Error!=prev.Error)
                    AddEvent(d,d.IsPort?UiText.Get("Změna portu"):UiText.Get("Změna stavu"),via,at,prev.State);
            }
        }
        internal void Depart(string id,string via,DateTime at) {
            Item prev;
            if(!devices.TryGetValue(id,out prev)) return;
            devices.Remove(id);
            AddEvent(prev,prev.IsPort?UiText.Get("Port zmizel"):UiText.Get("Odpojeno"),via,at,prev.State);
        }
        internal void UpdateIds(string[] ids,bool onlyUsb,Func<string,Item> read,bool refresh) {
            var set=new HashSet<string>(ids,Match);
            var missing=devices.Values.Where(x=>!x.IsPort && (!onlyUsb || x.Bus=="USB") && !set.Contains(x.Id)).ToList();
            var now=DateTime.Now;
            foreach(var d in missing) Depart(d.Id,"Windows",now);
            foreach(string id in ids) {
                Item old;
                if(refresh || !devices.TryGetValue(id,out old) || old.Brief) Arrive(read(id),"Windows",now);
            }
        }
        internal void UpdatePorts(List<Item> list,int failed) {
            var now=DateTime.Now;
            if(failed==0) {
                var set=new HashSet<string>(list.Select(p=>p.Id),Match);
                foreach(var d in devices.Values.Where(x=>x.IsPort && !set.Contains(x.Id)).ToList()) Depart(d.Id,"USB hub",now);
            }
            foreach(var port in list) Arrive(port,"USB hub",now);
        }
    }

    internal sealed class Frame {
        public List<Item> Devices;
        public List<Change> Changes;
        public bool HasNative;
        public int Denied;
        public string Error="";
        public DateTime At;
    }

    internal sealed class Sensor : IDisposable {
        readonly Thread thread;
        readonly Action<Frame> send;
        readonly ConcurrentQueue<Signal> events=new ConcurrentQueue<Signal>();
        readonly AutoResetEvent wake=new AutoResetEvent(false);
        volatile bool stop=false, refresh=false;
        public volatile bool Slow;
        public Sensor(Action<Frame> onUpdate) {
            send=onUpdate;
            thread=new Thread(Loop) { IsBackground=true,Name="Sonda Plug and Play" };
        }
        public void Start() { thread.Start(); }
        public void Refresh() { refresh=true; wake.Set(); }
        public void Dispose() {
            stop=true; wake.Set();
            if(thread.Join(1800)) wake.Dispose();
        }
        void OnSignal(Signal s) { events.Enqueue(s); wake.Set(); }
        static List<Item> ReadPorts(Hardware.Reader reader,out int failed) {
            try { return reader.Ports(out failed); }
            catch(InvalidOperationException) { failed=-1; return new List<Item>(); }
        }
        void Loop() {
            while(!stop) {
                try { using(var native=new Notifications(OnSignal))
                      using(var reader=new Hardware.Reader()) Monitor(native,reader); }
                catch(Exception e) {
                    if(!stop) {
                        send(new Frame{ Error=UiText.Get("Čtení přerušeno. Další pokus za 3 s.  ")+e.Message, At=DateTime.Now });
                        wake.WaitOne(3000);
                    }
                }
            }
        }
        void Monitor(Notifications native,Hardware.Reader reader) {
            var pool=new Inventory();
            int denied;
            pool.Seed(reader.Ids(false).Select(reader.Describe));
            pool.Seed(ReadPorts(reader,out denied));
            var sw=Stopwatch.StartNew();
            long nextUsb=0, nextAll=1800, nextPorts=300, nextFull=60000, settle=long.MaxValue;
            while(!stop) {
                long t=sw.ElapsedMilliseconds;
                bool force=refresh;
                if(force) refresh=false;
                Signal ev;
                while(events.TryDequeue(out ev)) {
                    if(ev.Removed) pool.Depart(ev.Id,"Plug and Play",ev.At);
                    else pool.Arrive(reader.Describe(ev.Id),"Plug and Play",ev.At);
                    settle=t+1100; nextPorts=t;
                }
                bool low=Slow && native.Enabled;
                if(t>=nextUsb || force) {
                    int oldCount=pool.Pending.Count;
                    pool.UpdateIds(reader.Ids(true),true,reader.Describe,false);
                    if(pool.Pending.Count!=oldCount) {settle=t+1100; nextPorts=t;}
                    nextUsb=t+(low?2000:55);
                }
                if(t>=nextAll || t>=nextFull || t>=settle || force) {
                    bool full=t>=nextFull || t>=settle || force;
                    pool.UpdateIds(reader.Ids(false),false,reader.Describe,full);
                    if(full) {nextFull=t+(low?240000:60000);settle=long.MaxValue;}
                    nextAll=t+(low?9500:1800);
                }
                if(t>=nextPorts || force) {
                    int before=denied;
                    var live=ReadPorts(reader,out denied);
                    if(denied!=before) pool.Dirty=true;
                    if(denied>=0) pool.UpdatePorts(live,denied);
                    nextPorts=t+(low?5000:denied!=0 ? 3000 : 300);
                }
                if(force || pool.Dirty) {
                    send(new Frame { Devices=pool.All.ToList(), Changes=pool.Pending.ToList(),
                        Denied=denied, HasNative=native.Enabled, At=DateTime.Now });
                    pool.Pending.Clear(); pool.Dirty=false;
                }
                wake.WaitOne((int)Math.Min(low?2000:55,Math.Max(1,Math.Min(settle,nextUsb)-sw.ElapsedMilliseconds)));
            }
        }
    }

    // Export deliberately excludes the unique device instance path and hardware serial suffixes.
    internal static class Exporter {
        internal static string Cell(string field) {
            string v=(field??"").Replace("\r"," ").Replace("\n"," ").Replace("\t"," ").Trim();
            if(v.Length>0 && "=+-@".IndexOf(v[0])>=0) v="'"+v;
            return "\""+v.Replace("\"","\"\"")+"\"";
        }
        public static string Write(IEnumerable<Item> items,IEnumerable<Change> changes) {
            var b=new StringBuilder();
            b.AppendLine(UiText.Get("Čas;Událost;Název;Typ;Sběrnice;VID;PID;Stav při čtení;Výrobce;Služba;Verze ovladače;Umístění;Zdroj;Poslední připojení podle Windows;Poslední odpojení podle Windows"));
            Action<Item,string,string,string> append=delegate(Item d,string time,string action,string via) {
                var fields=new[]{time,action,d.Name,d.Kind,d.Bus,d.Vid,d.Pid,d.State,d.Company,d.Service,d.Driver,d.Location,via,
                    d.ArrivedAt.HasValue?d.ArrivedAt.Value.ToString("yyyy-MM-dd HH:mm:ss.fff"):"",
                    d.RemovedAt.HasValue?d.RemovedAt.Value.ToString("yyyy-MM-dd HH:mm:ss.fff"):""};
                b.AppendLine(String.Join(";",fields.Select(Cell)));
            };
            var stamp=DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff");
            foreach(var d in items) append(d,stamp,UiText.Get("Snímek"),d.IsPort?"USB hub":"Windows");
            foreach(var e in changes) append(e.Device,e.At.ToString("yyyy-MM-dd HH:mm:ss.fff"),e.Action,e.Channel);
            return b.ToString();
        }
    }
}
