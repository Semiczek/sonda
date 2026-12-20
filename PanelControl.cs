using System;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;

namespace Sonda {
    internal static class PanelControl {
        [DllImport("user32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)] static extern bool EnumDisplaySettingsW(string device,int mode,[In,Out]byte[] dm);
        [DllImport("user32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)] static extern int ChangeDisplaySettingsExW(string device,[In,Out]byte[] dm,IntPtr window,uint flags,IntPtr option);
        [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
        static byte[] Mode(int i){
            var dm=new byte[220];dm[68]=220;
            return EnumDisplaySettingsW(null,i,dm)?dm:null;
        }
        static int Value(byte[] data,int pos){return data==null?0:BitConverter.ToInt32(data,pos);}
        static bool Match(byte[] a,byte[] b) {
            return a!=null && b!=null && Value(a,172)==Value(b,172) && Value(a,176)==Value(b,176)
                 && Value(a,168)==Value(b,168) && Value(a,180)==Value(b,180);
        }
        internal static int Hz(){return Value(Mode(-1),184);}
        internal static bool Supports(int hz) {
            if(GetSystemMetrics(80)!=1) return false;
            var current=Mode(-1);
            for(int i=0;i<2048;i++) {
                byte[] other=Mode(i); if(other==null) break;
                if(Match(current,other) && Value(other,184)==hz) return true;
            }
            return false;
        }
        internal static bool SetHz(int hz) {
            if(hz<48 || hz>600 || !Supports(hz) || !Brightness().HasValue) return false;
            var now=Mode(-1);
            if(now==null) return false;
            BitConverter.GetBytes(0x400000).CopyTo(now,72); // only DM_DISPLAYFREQUENCY
            BitConverter.GetBytes(hz).CopyTo(now,184);
            // CDS_TEST first. Never write the registry or change resolution.
            return ChangeDisplaySettingsExW(null,now,IntPtr.Zero,2,IntPtr.Zero)==0 &&
                   ChangeDisplaySettingsExW(null,now,IntPtr.Zero,0,IntPtr.Zero)==0 && Hz()==hz;
        }
        static ManagementObjectSearcher Query(string query) {
            var q=new ManagementObjectSearcher(@"root\wmi",query);
            q.Options.Timeout=TimeSpan.FromSeconds(2);
            return q;
        }
        public static int? Brightness() {
            try {
                using(var query=Query("SELECT Active,CurrentBrightness FROM WmiMonitorBrightness"))
                using(var set=query.Get()){
                    int? level=null;
                    foreach(ManagementObject panel in set) using(panel) {
                        if(!Convert.ToBoolean(panel["Active"])) continue;
                        if(level.HasValue) return null;
                        level=Convert.ToInt32(panel["CurrentBrightness"]);
                    }
                    return level;
                }
            }catch(Exception){return null;}
        }
        internal static bool SetLight(int level) {
            if(level<1 || level>100 || GetSystemMetrics(80)!=1) return false;
            try {
                using(var query=Query("SELECT * FROM WmiMonitorBrightnessMethods WHERE Active=TRUE"))
                using(var set=query.Get()) {
                    if(set.Count!=1) return false;
                    foreach(ManagementObject m in set) using(m) {
                        using(var input=m.GetMethodParameters("WmiSetBrightness")) {
                            input["Timeout"]=(uint)0; input["Brightness"]=(byte)level;
                            using(var ret=m.InvokeMethod("WmiSetBrightness",input,null)) return ret!=null && Convert.ToUInt32(ret["ReturnValue"])==0;
                        }
                    }
                }
            } catch(Exception) {}
            return false;
        }
    }
}
