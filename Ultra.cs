using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Linq;
using System.ComponentModel;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Sonda {
    internal class Rule {
        public readonly Guid Area,Key;
        public readonly string Name;
        public readonly Func<uint,uint> Value;
        public readonly bool Optional;
        public Rule(string area,string key,string text,Func<uint,uint> target,bool optional) {
            Area=new Guid(area);Key=new Guid(key);Name=text;Value=target;Optional=optional;
        }
    }

    internal interface IPlans {
        Guid Active();
        Guid Clone(Guid previous);
        void SetActive(Guid id);
        bool Ours(Guid id);
        void Remove(Guid id);
        uint? Read(Guid id,Rule r,bool ac);
        void WriteDC(Guid id,Rule r,uint val);
        bool OnBattery();
        int? Brightness();
        int Hz();
        bool Light(int level);
        bool Refresh(int hz);
    }

    internal sealed class WindowsPlans : IPlans {
        const string Power="powrprof.dll";
        [DllImport(Power)] static extern uint PowerGetActiveScheme(IntPtr root,out IntPtr p);
        [DllImport(Power)] static extern uint PowerDuplicateScheme(IntPtr root,ref Guid old,ref IntPtr copy);
        [DllImport(Power)] static extern uint PowerReadDCValueIndex(IntPtr root,ref Guid plan,ref Guid group,ref Guid setting,out uint value);
        [DllImport(Power)] static extern uint PowerReadACValueIndex(IntPtr root,ref Guid plan,ref Guid group,ref Guid setting,out uint value);
        [DllImport(Power)] static extern uint PowerWriteDCValueIndex(IntPtr root,ref Guid plan,ref Guid group,ref Guid setting,uint value);
        [DllImport(Power)] static extern uint PowerSetActiveScheme(IntPtr root,ref Guid plan);
        [DllImport(Power)] static extern uint PowerWriteFriendlyName(IntPtr root,ref Guid plan,IntPtr group,IntPtr setting,byte[] buf,uint length);
        [DllImport(Power)] static extern uint PowerReadFriendlyName(IntPtr root,ref Guid plan,IntPtr group,IntPtr setting,[Out]byte[] buf,ref uint length);
        [DllImport(Power)] static extern uint PowerDeleteScheme(IntPtr root,ref Guid plan);
        [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);
        static readonly IntPtr Nil=IntPtr.Zero;
        static void Check(uint rc) {if(rc!=0) throw new Win32Exception((int)rc);}
        static Guid Unpack(IntPtr ptr) {
            if(ptr==Nil) throw new InvalidOperationException(UiText.Get("Windows nevrátily identifikátor plánu."));
            try {return (Guid)Marshal.PtrToStructure(ptr,typeof(Guid));} finally {LocalFree(ptr);}
        }
        public Guid Active(){IntPtr p;Check(PowerGetActiveScheme(Nil,out p));return Unpack(p);}
        static string Title(Guid id){return "Sonda Ultra "+id.ToString("N").Substring(0,12);}
        public Guid Clone(Guid previous){
            IntPtr copy=Nil;
            Check(PowerDuplicateScheme(Nil,ref previous,ref copy));
            var id=Unpack(copy);
            if(id==Guid.Empty || id==previous) throw new InvalidOperationException(UiText.Get("Kopie nevznikla."));
            byte[] name=Encoding.Unicode.GetBytes(Title(id)+"\0");
            try {
                Check(PowerWriteFriendlyName(Nil,ref id,Nil,Nil,name,(uint)name.Length));
                if(!Ours(id)) throw new InvalidOperationException(UiText.Get("Nelze ověřit vlastnictví pomocného plánu."));
            } catch {
                if(Active()!=id) Check(PowerDeleteScheme(Nil,ref id));
                throw;
            }
            return id;
        }
        public bool Ours(Guid id) {
            byte[] text=new byte[512];uint count=(uint)text.Length;
            uint rc=PowerReadFriendlyName(Nil,ref id,Nil,Nil,text,ref count);
            return rc==0 && count<=text.Length && Encoding.Unicode.GetString(text,0,(int)count).TrimEnd('\0')==Title(id);
        }
        public void Remove(Guid id) {
            if(!Ours(id) || id==Active()) throw new InvalidOperationException(UiText.Get("Pomocný plán nelze bezpečně odebrat."));
            Check(PowerDeleteScheme(Nil,ref id));
        }
        public void SetActive(Guid id) {
            Check(PowerSetActiveScheme(Nil,ref id));
            if(Active()!=id) throw new InvalidOperationException(UiText.Get("Windows přepnuly na jiný plán."));
        }
        public uint? Read(Guid id,Rule r,bool ac) {
            Guid group=r.Area,key=r.Key;uint v;
            uint rc=ac?PowerReadACValueIndex(Nil,ref id,ref group,ref key,out v):PowerReadDCValueIndex(Nil,ref id,ref group,ref key,out v);
            if(rc!=0) return null;
            return v;
        }
        public void WriteDC(Guid id,Rule r,uint val) {
            Guid group=r.Area,key=r.Key; Check(PowerWriteDCValueIndex(Nil,ref id,ref group,ref key,val));
        }
        public bool OnBattery() {var b=BatterySample.Read();return b.Known && b.Present && !b.Ac;}
        public int? Brightness(){return PanelControl.Brightness();}
        public int Hz(){return PanelControl.Hz();}
        public bool Light(int level){return PanelControl.SetLight(level);}
        public bool Refresh(int hz){return PanelControl.SetHz(hz);}
    }

    internal class UltraPlan {
        const string cpu="54533251-82be-4824-96c1-47b60b740d00";
        internal static readonly Rule[] Rules={
            new Rule(cpu,"893dee8e-2bef-41e0-89c6-b55d0929964c","Min. CPU",v=>Math.Min(v,5u),true),
            new Rule(cpu,"893dee8e-2bef-41e0-89c6-b55d0929964d","Min. CPU 1",v=>Math.Min(v,5u),true),
            new Rule(cpu,"bc5038f7-23e0-4960-96da-33abaf5935ec","Limit CPU",v=>Math.Min(v,70u),false),
            new Rule(cpu,"bc5038f7-23e0-4960-96da-33abaf5935ed","Limit CPU 1",v=>Math.Min(v,70u),true),
            new Rule(cpu,"be337238-0d82-4146-a960-4f3749d470c7","Turbo",v=>0,false),
            new Rule(cpu,"36687f9e-e3a5-4dbf-b1dc-15eb381c6863","EPP",v=>Math.Max(90u,v),true),
            new Rule(cpu,"36687f9e-e3a5-4dbf-b1dc-15eb381c6864","EPP 1",v=>Math.Max(90u,v),true),
            new Rule("de830923-a562-41af-a086-e3a2c6bad2da","e69653ca-cf7f-4f05-aa73-cb833fa90ad4",UiText.Get("Spořič Windows"),v=>100,true),
            new Rule("7516b95f-f776-4464-8c53-06167f40cc99","3c0bc021-c8a8-4e07-a973-6b14cbcb2b7e",UiText.Get("Vypnutí displeje"),v=>v==0?120u:Math.Min(120u,v),true)
        };
        readonly IPlans api;
        readonly string file;
        Guid old,id;
        int originalLight=-1,originalHz=-1;
        public bool HasCopy { get{return id!=Guid.Empty;} }
        public bool IsCurrent {get{return HasCopy && api.Active()==id;}}
        public UltraPlan(IPlans backend,string path){api=backend;file=path;}
        public string Note="";
        public int Checked;
        // A protected recovery file is written before activating anything. Only a tagged copy can be deleted.
        void Persist() {
            if(file==null) return;
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            byte[] b=Encoding.UTF8.GetBytes(old.ToString("D")+"|"+id.ToString("D")+"|"+originalLight+"|"+originalHz);
            var data=ProtectedData.Protect(b,null,DataProtectionScope.CurrentUser);
            using(var f=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None)){f.Write(data,0,data.Length);f.Flush(true);}
        }
        public void Recover() {
            if(file==null || !File.Exists(file)) return;
            string[] parts=Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(file),null,DataProtectionScope.CurrentUser)).Split('|');
            if(parts.Length!=4) throw new InvalidDataException(UiText.Get("Neúplné údaje pro obnovu."));
            Guid prior=Guid.Parse(parts[0]),mine=Guid.Parse(parts[1]);
            if(mine==Guid.Empty || prior==Guid.Empty || mine==prior) throw new InvalidDataException(UiText.Get("Nelze určit původní plán."));
            if(!api.Ours(mine)) {
                if(api.Active()==mine) throw new InvalidOperationException(UiText.Get("Aktivní plán byl přejmenován. Zvol původní plán ve Windows."));
                File.Delete(file);return;
            }
            originalLight=Int32.Parse(parts[2]);originalHz=Int32.Parse(parts[3]);
            old=prior;id=mine;
            Restore();
        }
        public void Prepare(bool dim,bool lowHz) {
            if(HasCopy || (file!=null && File.Exists(file))) throw new InvalidOperationException(UiText.Get("Nejprve obnov původní plán."));
            old=api.Active();Note="";Checked=0;
            originalLight=-1;originalHz=-1;
            var missing=new List<string>();
            var copy=api.Clone(old);
            if(copy==old || copy==Guid.Empty) throw new InvalidOperationException(UiText.Get("Neplatná kopie plánu."));
            id=copy;
            try {
                if(!api.Ours(id)) throw new InvalidOperationException(UiText.Get("Neznámý plán."));
                int? light=(dim||lowHz)?api.Brightness():null;
                if(dim && light>35) originalLight=light.Value;
                if(lowHz && light.HasValue && api.Hz()>60) originalHz=api.Hz();
                if(!light.HasValue && (dim||lowHz)) missing.Add(UiText.Get("ovládání panelu"));
                Persist();
                foreach(var r in Rules) {
                    var before=api.Read(old,r,false);
                    if(!before.HasValue && r.Optional) {if(!r.Name.EndsWith(" 1"))missing.Add(r.Name);continue;}
                    if(!before.HasValue) throw new InvalidOperationException(UiText.Get("Chybí položka ")+r.Name+".");
                    var desired=r.Value(before.Value);
                    if(api.Read(id,r,false)!=desired) api.WriteDC(id,r,desired);
                    if(api.Read(id,r,false)!=desired || api.Read(old,r,true)!=api.Read(id,r,true)) throw new InvalidOperationException(UiText.Get("Kontrola nastavení selhala u ")+r.Name+".");
                    Checked++;
                }
                if(api.Active()!=old) throw new InvalidOperationException(UiText.Get("Během přípravy se změnil aktivní plán."));
                if(missing.Count>0) Note=UiText.Get("Nedostupné: ")+String.Join(", ",missing)+". ";
            } catch {Restore();throw;}
        }
        public void Enable(bool dim,bool lowHz) {
            if(!api.OnBattery()) throw new InvalidOperationException(UiText.Get("Notebook už není na baterii."));
            Prepare(dim,lowHz);
            try {
                if(!api.OnBattery() || api.Active()!=old) throw new InvalidOperationException(UiText.Get("Zdroj nebo plán se změnil."));
                api.SetActive(id);
                if(originalLight>35 && api.OnBattery() && api.Brightness()>35 && !api.Light(35)) Note+=UiText.Get("Jas se nezměnil. ");
                if(originalHz>60 && api.OnBattery() && api.Hz()>60 && !api.Refresh(60)) Note+=UiText.Get("60 Hz není dostupných. ");
                if(!api.OnBattery()) Restore();
            } catch {Restore();throw;}
        }
        public void Restore() {
            if(!HasCopy) return;
            if(id==old || !api.Ours(id)) throw new InvalidOperationException(UiText.Get("Kopie byla změněna. Obnov napájecí plán ve Windows."));
            if(api.Active()==id) {
                bool resetHz=originalHz>60 && api.Hz()==60;
                bool resetLight=originalLight>35 && api.Brightness()==35;
                api.SetActive(old);
                if(resetHz && api.Hz()==60 && !api.Refresh(originalHz)) Note+=UiText.Get("Zkontroluj frekvenci panelu. ");
                if(resetLight && api.Brightness()==35 && !api.Light(originalLight)) Note+=UiText.Get("Zkontroluj jas. ");
            }
            api.Remove(id);
            id=Guid.Empty;
            if(file!=null && File.Exists(file)) File.Delete(file);
        }
    }
}
