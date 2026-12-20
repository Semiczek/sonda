using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Sonda {
    // PnP and USB hub queries only. No device interface is claimed or configured.
    internal static partial class Hardware {
        const string Cm="cfgmgr32.dll";
        const uint Present=0x100, ByEnumerator=1, BufferSmall=0x1A;
        static Guid HubClass = new Guid("f18a0e88-c30c-11d0-8815-00a0c906bed8");
        [DllImport(Cm,CharSet=CharSet.Unicode,ExactSpelling=true)] static extern uint CM_Get_Device_ID_ListW(string filter, IntPtr list, uint count, uint flags);
        [DllImport(Cm,CharSet=CharSet.Unicode,ExactSpelling=true)] static extern uint CM_Locate_DevNodeW(out uint node, string id, uint flags);
        [DllImport(Cm)] static extern uint CM_Get_DevNode_Status(out uint state, out uint problem, uint node, uint flags);
        [DllImport(Cm)] static extern uint CM_Get_Parent(out uint parent, uint node, uint flags);
        [DllImport(Cm,CharSet=CharSet.Unicode,ExactSpelling=true)] static extern uint CM_Get_Device_IDW(uint node, StringBuilder id, uint letters, uint flags);
        [DllImport(Cm,ExactSpelling=true)] static extern uint CM_Get_DevNode_Registry_PropertyW(uint node,uint property,out uint type,IntPtr data,ref uint bytes,uint flags);
        [StructLayout(LayoutKind.Sequential)] struct Key { public Guid fmtid; public uint pid; }
        [DllImport(Cm,ExactSpelling=true)] static extern uint CM_Get_DevNode_PropertyW(uint node,ref Key key,out uint type,IntPtr data,ref uint bytes,uint flags);
        [DllImport(Cm,CharSet=CharSet.Unicode,ExactSpelling=true)] static extern uint CM_Get_Device_Interface_ListW(ref Guid gid,string filter,IntPtr data,uint letters,uint flags);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true,ExactSpelling=true)] static extern SafeFileHandle CreateFileW(string path,uint access,uint share,IntPtr sa,uint mode,uint attrs,IntPtr template);
        [DllImport("kernel32.dll",SetLastError=true)] static extern bool DeviceIoControl(SafeFileHandle h,uint control,IntPtr input,uint inputLen,IntPtr output,uint outputLen,out uint actual,IntPtr overlapped);

        // One reusable buffer owned by each acquisition thread.
        internal sealed class Reader : IDisposable {
            IntPtr mem;
            uint capacity;
            public Reader() { Allocate(32768); }
            void Allocate(uint chars) {
                IntPtr next=Marshal.AllocHGlobal(checked((int)chars*2));
                Dispose(); mem=next; capacity=chars;
            }
            public void Dispose() {
                if(mem!=IntPtr.Zero) Marshal.FreeHGlobal(mem);
                mem=IntPtr.Zero;
            }
            string[] MultiList(int kind) {
                if(mem==IntPtr.Zero) throw new ObjectDisposedException("Reader");
                while(true) {
                    Marshal.WriteInt32(mem,0);
                    uint rc=kind==2 ? CM_Get_Device_Interface_ListW(ref HubClass,null,mem,capacity,0)
                        : CM_Get_Device_ID_ListW(kind==0?null:"USB",mem,capacity,(kind==3?0:Present)|(kind==0?0:ByEnumerator));
                    if(rc==0) break;
                    if(rc!=BufferSmall || capacity>=4194304) throw new InvalidOperationException(UiText.Get("Seznam zařízení • chyba CM 0x")+rc.ToString("X"));
                    Allocate(capacity*2);
                }
                List<string> ids=new List<string>();
                int at=0;
                while(at<capacity && Marshal.ReadInt16(mem,at*2)!=0) {
                    string id=Marshal.PtrToStringUni(IntPtr.Add(mem,at*2));
                    ids.Add(id); at+=id.Length+1;
                }
                return ids.ToArray();
            }
            public string[] Ids(bool usb) { return MultiList(usb?1:0); }
            public List<Item> EarlierUsb() {
                string[] known=MultiList(3);
                var now=new HashSet<string>(Ids(true),StringComparer.OrdinalIgnoreCase);
                return known.Where(id=>!now.Contains(id)).Select(id=>DescribeCore(id,true))
                    .OrderByDescending(d=>d.RemovedAt??d.ArrivedAt).ThenBy(d=>d.Name).ToList();
            }
            DateTime? ReadDate(uint node,uint pid) {
                uint bytes=8,type;
                var key=new Key { fmtid=new Guid("83da6326-97a6-4088-9453-a1923f573b29"),pid=pid };
                if(CM_Get_DevNode_PropertyW(node,ref key,out type,mem,ref bytes,0)!=0 || type!=16 || bytes!=8) return null;
                long f=Marshal.ReadInt64(mem);
                if(f<=0 || f>2650467743999999999L) return null;
                return DateTime.FromFileTime(f);
            }
            string Read(uint node,uint prop) {
                uint bytes=capacity*2, type;
                if(CM_Get_DevNode_Registry_PropertyW(node,prop,out type,mem,ref bytes,0)!=0 ||
                   (type!=1 && type!=2 && type!=7) || bytes<2 || bytes>capacity*2) return "";
                return Marshal.PtrToStringUni(mem,(int)bytes/2).TrimEnd('\0').Replace("\0","\n").Trim();
            }
            string ReadKey(uint node,string guid,uint pid) {
                uint bytes=capacity*2, type;
                Key k=new Key { fmtid=new Guid(guid),pid=pid };
                if(CM_Get_DevNode_PropertyW(node,ref k,out type,mem,ref bytes,0)!=0 ||
                    type!=18 || bytes<2 || bytes>capacity*2) return "";
                return Marshal.PtrToStringUni(mem,(int)bytes/2).TrimEnd('\0').Trim();
            }
            public Item Describe(string id) { return DescribeCore(id,false); }
            Item DescribeCore(string id,bool earlier) {
                Item d=new Item(id);
                d.Earlier=earlier;
                uint node,state,fault,parent;
                if(CM_Locate_DevNodeW(out node,id,earlier?1u:0u)!=0) {
                    d.State=earlier?UiText.Get("Nepřítomné"):UiText.Get("Krátký výskyt"); d.Brief=!earlier;
                    return d;
                }
                string label=Read(node,13),desc=Read(node,1);
                d.Report=ReadKey(node,"540b947e-8b40-45bc-a8a2-6a0b894cbda2",4);
                d.Name=First(label,d.Report,desc,d.Name);
                d.Description=desc; d.Kind=Read(node,8); d.Company=Read(node,12);
                d.Location=Read(node,14); d.Service=Read(node,5);
                d.HardwareId=Read(node,2); d.Compatible=Read(node,3);
                d.Driver=ReadKey(node,"a8b865dd-2e3d-4094-ad97-e593a70c75d6",3);
                d.FindIds(id+" "+d.HardwareId);
                if(d.Bus=="USB") {
                    d.ArrivedAt=ReadDate(node,102);
                    if(earlier) d.RemovedAt=ReadDate(node,103);
                }
                if(earlier) {d.State=UiText.Get("Nepřítomné"); return d;}
                if(CM_Get_Parent(out parent,node,0)==0) {
                    var path=new StringBuilder(512);
                    if(CM_Get_Device_IDW(parent,path,512,0)==0) d.Parent=path.ToString();
                }
                if(CM_Get_DevNode_Status(out state,out fault,node,0)==0) {
                    d.Error=(state&0x400)!=0 || fault!=0;
                    d.State=d.Error ? UiText.Get("Kód ")+fault : (state&8)!=0 ? UiText.Get("Aktivní") : UiText.Get("Přítomné");
                }
                if(d.Kind.Equals("Unknown",StringComparison.OrdinalIgnoreCase) || id.StartsWith(@"USB\UNKNOWN",StringComparison.OrdinalIgnoreCase)
                   || d.HardwareId.IndexOf("DEVICE_DESCRIPTOR_FAILURE",StringComparison.OrdinalIgnoreCase)>=0) d.Error=true;
                return d;
            }
            public List<Item> Ports(out int inaccessible) {
                inaccessible=0;
                var ports=new List<Item>();
                int i=0;
                foreach(string path in MultiList(2).OrderBy(p=>p,StringComparer.OrdinalIgnoreCase)) {
                    i++;
                    // FILE_ANY_ACCESS on the hub; no GENERIC_READ, GENERIC_WRITE or configuration requests.
                    using(var h=CreateFileW(path,0,3,IntPtr.Zero,3,0,IntPtr.Zero)) {
                        uint used;
                        Marshal.WriteInt32(mem,0);
                        if(h.IsInvalid || !DeviceIoControl(h,0x220408,mem,512,mem,512,out used,IntPtr.Zero) || used<7) {
                            inaccessible++; continue;
                        }
                        int n=Marshal.ReadByte(mem,6);
                        string[] fields=path.Split('#');
                        string tag=fields.Length>2? fields[1]+@"\"+fields[2] : path;
                        bool partial=false;
                        for(int port=1;port<=n;port++) {
                            Marshal.WriteInt32(mem,port);
                            // USB_NODE_CONNECTION_INFORMATION_EX is packed to one byte (usbioctl.h).
                            if(!DeviceIoControl(h,0x220448,mem,4096,mem,4096,out used,IntPtr.Zero) || used<35) {
                                partial=true; continue;
                            }
                            int status=Marshal.ReadInt32(mem,31);
                            Item d=new Item("HUBPORT\\"+tag+"\\"+port);
                            d.Name=UiText.Get("Rozbočovač ")+i+"  ·  Port "+port;
                            d.Kind="USB port"; d.IsPort=true; d.Port=port; d.Location=UiText.Get("Rozbočovač ")+i+", port "+port;
                            d.Parent=@"USB\"+tag;
                            d.State=status>=0 && status<PortStates.Length?PortStates[status]:UiText.Get("Stav ")+status;
                            d.Error=status>=2 && status<=8; d.NoData=status==0;
                            if(status==1 && Marshal.ReadByte(mem,4)==18 && Marshal.ReadByte(mem,5)==1) {
                                d.Vid=((ushort)Marshal.ReadInt16(mem,12)).ToString("X4");
                                d.Pid=((ushort)Marshal.ReadInt16(mem,14)).ToString("X4");
                                int bcd=(ushort)Marshal.ReadInt16(mem,6);
                                d.Description=String.Format(UiText.Get("USB {0:X}.{1:X2}   ·   třída 0x{2:X2}"),bcd>>8,bcd&255,Marshal.ReadByte(mem,8));
                                d.Report=Marshal.ReadByte(mem,24)!=0?UiText.Get("USB rozbočovač"):UiText.Get("USB zařízení");
                            }
                            ports.Add(d);
                        }
                        if(partial) inaccessible++;
                    }
                }
                return ports;
            }
        }
        public static string First(params string[] values) { return values.FirstOrDefault(x=>!String.IsNullOrWhiteSpace(x))??""; }
        static readonly string[] PortStates={UiText.Get("Bez datového spojení"),UiText.Get("Připojeno"),UiText.Get("Chyba identifikace"),UiText.Get("Chyba portu"),UiText.Get("Nadproud"),UiText.Get("Chybí napájení"),UiText.Get("Chybí kapacita"),UiText.Get("Příliš mnoho rozbočovačů"),UiText.Get("Starší rozbočovač"),UiText.Get("Probíhá připojení"),UiText.Get("Reset portu")};
    }

    internal sealed class Item {
        public readonly string Id;
        public string Name { get; set; }
        public string Kind { get; set; }
        public string State { get; set; }
        public string Bus { get; set; }
        public string Vid="",Pid="",Company="",Service="",Location="",Parent="",Report="",Description="",HardwareId="",Compatible="",Driver="";
        public bool Error {get;set;}
        public bool NoData {get;set;}
        public bool IsPort,Brief,Earlier;
        public int Port;
        public DateTime? ArrivedAt,RemovedAt;
        public string Pair {get{return Vid!="" && Pid!="" ? Vid+":"+Pid : "";}}
        public string Caption {get{return Hardware.First(Kind,Bus,"PnP");}}
        public string Summary {get{return Hardware.First(Pair,IsPort?UiText.Get("Čeká na data"):Bus);}}
        public bool Usb {get{return Bus=="USB" || Bus=="USBSTOR" || Parent.StartsWith(@"USB\",StringComparison.OrdinalIgnoreCase) || Kind=="USB";}}
        public bool Com {get{return Kind=="Ports" || Regex.IsMatch(Name,@"\bCOM\d+\b",RegexOptions.IgnoreCase);}}
        public bool Hid {get{return Kind=="HIDClass" || Bus=="HID";}}
        public bool Bt {get{return Kind=="Bluetooth" || Bus.StartsWith("BTH",StringComparison.OrdinalIgnoreCase);}}
        public string Search {get{return String.Join(" ",new string[] {Name,Kind,Id,Report,Description,Company,Service,Location,HardwareId,Compatible,State,Pair,Caption});}}
        public Item(string id) {
            Id=id; State=UiText.Get("Přítomné"); Kind="";
            var p=id.Split('\\'); Bus=p[0].ToUpperInvariant(); Name=p.Length>1?p[1]:id;
            FindIds(id);
        }
        static readonly Regex Pattern=new Regex(@"VID_([0-9A-F]{4})&PID_([0-9A-F]{4})(?![0-9A-F])",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        public void FindIds(string path) {
            var match=Pattern.Match(path);
            if(match.Success) { Vid=match.Groups[1].Value.ToUpperInvariant();Pid=match.Groups[2].Value.ToUpperInvariant(); }
        }
        public bool Equivalent(Item b) {
            return Id==b.Id && State==b.State && Pair==b.Pair && Kind==b.Kind && Name==b.Name && Report==b.Report && ArrivedAt==b.ArrivedAt &&
                Location==b.Location && Driver==b.Driver && Service==b.Service && Error==b.Error && Parent==b.Parent &&
                Company==b.Company && Description==b.Description && Compatible==b.Compatible && HardwareId==b.HardwareId;
        }
    }

    internal sealed class Signal {
        public string Id; public bool Removed; public DateTime At;
    }
    internal sealed class Notifications : IDisposable {
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        delegate uint Notify(IntPtr h,IntPtr ctx,int action,IntPtr data,uint size);
        [DllImport("cfgmgr32.dll")] static extern uint CM_Register_Notification(IntPtr filter,IntPtr context,Notify cb,out IntPtr handle);
        [DllImport("cfgmgr32.dll")] static extern uint CM_Unregister_Notification(IntPtr handle);
        IntPtr token;
        readonly Notify callback;
        readonly Action<Signal> deliver;
        public bool Enabled {get; private set;}
        public Notifications(Action<Signal> accept) {
            deliver=accept; callback=OnNotify;
            // CM_NOTIFY_FILTER, device instance, all instances, MAX_DEVICE_ID_LEN = 200.
            byte[] f=new byte[416];
            BitConverter.GetBytes(f.Length).CopyTo(f,0); f[4]=2; f[8]=2;
            IntPtr ptr=Marshal.AllocHGlobal(f.Length);
            try {
                Marshal.Copy(f,0,ptr,f.Length);
                Enabled=CM_Register_Notification(ptr,IntPtr.Zero,callback,out token)==0;
            } catch(EntryPointNotFoundException) { Enabled=false; }
            finally {Marshal.FreeHGlobal(ptr);}
        }
        uint OnNotify(IntPtr handle,IntPtr context,int action,IntPtr data,uint length) {
            // Copy the transient string while valid. Defer all property calls to the worker.
            try {
                if(action>=7 && action<=9 && length>=10 && data!=IntPtr.Zero && Marshal.ReadInt32(data)==2) {
                    var s=Marshal.PtrToStringUni(IntPtr.Add(data,8),Math.Min(200,(int)(length-8)/2));
                    int zero=s.IndexOf('\0'); if(zero>=0) s=s.Substring(0,zero);
                    if(s.Length!=0) deliver(new Signal {Id=s,Removed=action==9,At=DateTime.Now});
                }
            } catch(Exception) { /* managed exceptions must never cross the callback boundary */ }
            return 0;
        }
        public void Dispose() {
            if(Enabled) { CM_Unregister_Notification(token); Enabled=false; }
            GC.KeepAlive(callback);
        }
    }
}
