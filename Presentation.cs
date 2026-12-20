using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;

namespace Sonda {
    internal class Category : INotifyPropertyChanged {
        public string Title {get;private set;}
        public string Heading {get;private set;}
        public string Icon {get;private set;}
        public Func<Item,bool> Match;
        int amount=-1;
        public string Badge { get{return amount<0?"":amount.ToString();} }
        public int Count {get{return amount;} set{
            if(amount==value) return;
            amount=value;
            if(PropertyChanged!=null) PropertyChanged(this,new PropertyChangedEventArgs("Badge"));
        }}
        public event PropertyChangedEventHandler PropertyChanged;
        public Category(string label,string name,string icon,Func<Item,bool> test) { Title=label;Heading=name;Icon=icon;Match=test; }
    }
    internal class LineItem {
        public Item Device;
        public Change Event;
        public string Name { get;private set; }
        public string Icon { get;private set; }
        public string Status { get;private set; }
        public string Line {get;private set;}
        public string Tone {get;private set;}
        public string Tile {get;private set;}
        public string Time {get{return Event!=null ? Event.Time : Device.Earlier && Device.RemovedAt.HasValue ? Device.RemovedAt.Value.ToString(UiText.Get("d. M. yyyy HH:mm")) : "";}}
        public Visibility Clock {get{return Time=="" ? Visibility.Collapsed : Visibility.Visible;}}
        public LineItem(Item d,Change e) {
            Device=d;Event=e;
            Name=d.IsPort?d.Name:Hardware.First(d.Report,d.Name);
            string type=d.Caption;
            if(d.IsPort) type=d.NoData?"USB":Hardware.First(d.Description,"USB");
            string code=d.Pair==""? "" : "VID "+d.Vid+"   PID "+d.Pid;
            Line=code=="" ? type : code+"    ·    "+type;
            Status=e==null || d.IsPort?d.State:e.Action;
            if(e!=null && d.IsPort && e.Action==UiText.Get("Port zmizel")) Status=e.Action;
            bool off=d.NoData || d.Earlier || (e!=null && (e.Action==UiText.Get("Odpojeno") || e.Action==UiText.Get("Port zmizel")));
            bool warn=d.Error || d.Brief;
            Tone=warn ? "#AD4A15" : off ? "#617585":"#077360";
            Tile=warn ? "#FFF0DC" : off ? "#EEF2F5" : "#D9F3EC";
            Icon=warn ? "\uE7BA" : d.IsPort?"\uE88E":d.Com?"\uE756":d.Bt?"\uE702":d.Hid?"\uE765":d.Usb?"\uE88E":"\uE7F4";
        }
    }

    internal sealed class Measurement {
        public DateTime Start;
        public DateTime End {get{return Start.AddSeconds(30);}}
        public readonly HashSet<string> Added=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public readonly HashSet<string> ActivePorts=new HashSet<string>();
        public int Changes=0,Issues=0;
        public bool Interrupted=false;
        public Measurement(DateTime start) { Start=start; }
        public void Add(Change e) {
            if(e.At<Start || e.At>End || !e.Usb) return;
            Changes++;
            if(e.Action==UiText.Get("Připojeno") && e.Device.Bus=="USB") Added.Add(e.Device.Id);
            if(e.Device.IsPort && !e.Device.NoData && e.Action!=UiText.Get("Port zmizel")) ActivePorts.Add(e.Device.Name);
            if(e.Device.Error && e.Action!=UiText.Get("Odpojeno")) Issues++;
        }
        public string Outcome {
            get {
                if(Interrupted) return UiText.Get("Neúplné měření");
                if(Added.Count>0) return UiText.Get("Nové položky USB ve Windows: ")+Added.Count;
                if(Issues>0) return UiText.Get("USB hlásí problém");
                if(ActivePorts.Count>0) return UiText.Get("Změna na portu USB");
                if(Changes>0) return UiText.Get("Změna bez nového zařízení USB");
                return UiText.Get("Bez zaznamenané změny USB");
            }
        }
        public string Info(bool full) {
            if(Interrupted) return UiText.Get("Během testu se přerušilo čtení. Po obnovení ho zopakuj.");
            if(Changes>0) return UiText.Get("Změny USB v záznamu: ")+Changes+". "+(ActivePorts.Count==0?UiText.Get("Jedno zařízení může vytvořit více položek."):String.Join(", ",ActivePorts.Take(2)));
            return (full?"":UiText.Get("K dispozici byl jen seznam zařízení Windows. "))+UiText.Get("Samotné nabíjení nemusí být v systému vidět.");
        }
    }
}
