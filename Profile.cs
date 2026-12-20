using System;
using System.IO;
using System.Threading;

namespace Sonda {
    internal class ProfileStatus {
        public bool Active,Waiting,Busy,Fault;
        public string Message="";
    }

    // One foreground request arms one battery session. No startup task or service is installed.
    internal sealed class Profile : IDisposable {
        readonly UltraPlan plan;
        readonly IPlans api;
        readonly string lockName;
        readonly int monitorMs,transitionMs;
        readonly Action<ProfileStatus> update;
        readonly AutoResetEvent changed=new AutoResetEvent(false);
        readonly Thread worker;
        volatile bool stop,desired,light,frequency;
        public volatile bool Active;
        public string CloseError="";
        public Profile(Action<ProfileStatus> notify):this(notify,new WindowsPlans(),Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Sonda","ultra-v2.bin"),false){}
        internal Profile(Action<ProfileStatus> notify,IPlans settings,string path,bool simulated) {
            api=settings;
            lockName=simulated?Guid.NewGuid().ToString():@"Local\Sonda.Power.Controller.v2";
            monitorMs=simulated?30:2400;
            transitionMs=simulated?20:1500;
            plan=new UltraPlan(api,path);
            update=notify;
            worker=new Thread(Run){Name="Sonda správa napájení",IsBackground=true};
            worker.Start();
        }
        public void Set(bool enabled,bool dim,bool hz) {
            light=dim;frequency=hz;desired=enabled;changed.Set();
        }
        void Report(string message,bool waiting,bool busy,bool error) {
            if(!stop) update(new ProfileStatus {Active=Active,Waiting=waiting,Busy=busy,Fault=error,Message=message});
        }
        public void Dispose() {
            stop=true;desired=false;changed.Set();
            if(worker.Join(9500)) changed.Dispose();
            else CloseError=UiText.Get("Obnova ještě neskončila. Otevři Sondu znovu a ověř aktivní plán.");
        }
        void Run(){
            using(var gate=new Mutex(false,lockName)) {
                bool acquired=false;
                try {
                    try {acquired=gate.WaitOne(0);} catch(AbandonedMutexException){acquired=true;}
                    if(!acquired) {
                        Report(UiText.Get("Režim už spravuje jiné okno Sondy."),false,true,true);
                        return;
                    }
                    try {plan.Recover();}
                    catch(Exception e){Report(UiText.Get("Nepodařilo se obnovit plán. ")+e.Message,false,true,true);return;}
                    bool waiting=false;
                    while(!stop) {
                        try {
                            if(!desired) {
                                bool previous=plan.HasCopy;
                                if(previous) {
                                    Report(UiText.Get("Obnovuji plán…"),false,true,false);
                                    plan.Restore();
                                }
                                Active=false;waiting=false;
                                Report(previous?UiText.Get("Obnoveno. ")+plan.Note:"",false,false,false);
                            } else if(Active && (!api.OnBattery() || !plan.IsCurrent)) {
                                desired=false;
                                bool other=!plan.IsCurrent;
                                plan.Restore();Active=false;
                                Report((other?UiText.Get("Windows změnily plán. "):UiText.Get("Nabíječka připojena. Původní plán obnoven. "))+plan.Note,false,false,false);
                            } else if(!Active && api.OnBattery()) {
                                Report(UiText.Get("Nastavuji dočasný plán…"),false,true,false);
                                if(waiting && changed.WaitOne(transitionMs)) continue;
                                if(stop || !desired) continue;
                                plan.Enable(light,frequency);
                                Active=plan.IsCurrent;desired=Active;waiting=false;
                                Report(Active?plan.Note:UiText.Get("Zdroj napájení se změnil."),false,false,false);
                            } else if(!Active && !waiting) {
                                waiting=true;Report("",true,false,false);
                            }
                        } catch(Exception e){
                            desired=false;waiting=false;
                            string error=e.Message;
                            try {plan.Restore();} catch(Exception e2){error+=UiText.Get(" Obnova: ")+e2.Message;}
                            Active=plan.HasCopy;
                            Report(error,false,false,true);
                        }
                        if(!stop) changed.WaitOne(desired?monitorMs:Timeout.Infinite);
                    }
                } catch(Exception e) {Report(e.Message,false,true,true);}
                finally {
                    if(acquired) {
                        try {plan.Restore();Active=false;} catch(Exception e) {CloseError=e.Message;}
                        gate.ReleaseMutex();
                    }
                }
            }
        }
    }
}
