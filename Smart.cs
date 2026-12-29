using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Win32;
namespace Drift {

public class Routine {
    public string Source,Kind,Match="";
    public Options Profile;
    public long Next;
    public bool Enabled=true;
    public Dictionary<string,long> Seen=new Dictionary<string,long>();
    public void Advance(DateTime now){
        DateTime t=new DateTime(Next,DateTimeKind.Utc).ToLocalTime();
        do {t=t.AddDays(Kind=="Weekly"?7:1);}while(t<=now);
        Next=t.ToUniversalTime().Ticks;
    }
}
public partial class Library {
    public List<Routine> Rules=new List<Routine>();
    public bool Battery,AutoResume,HotKeys,Simple;
    public bool Network=true,Alternative=true;
    public int Retention,Glass=94,TextSize=14;
    public string Wallpaper="",Tint="",Language="English",Hidden="";
    [ScriptIgnore]public bool Recovered;
    public int Prune(DateTime now){
        if(Retention<=0)return 0;
        long cutoff=now.AddDays(-Math.Min(3650,Retention)).Ticks;
        Predicate<Entry> expired=x=>x.Finished>0&&x.Finished<cutoff;
        var paths=History.Where(x=>expired(x)).SelectMany(x=>x.Files()).ToList();
        Queue.RemoveAll(x=>x.State=="Done"&&expired(x));
        int n=History.RemoveAll(expired);
        foreach(var path in paths){Stars.Remove(path);Collections.Remove(path);}
        return n;
    }
}
public partial class Entry {
    [ScriptIgnore]public bool Hold;
    public bool UsedAlternative;
    public Dictionary<string,string> Prints=new Dictionary<string,string>();
}
partial class App {
    static long Free(string folder){try{return new DriveInfo(Path.GetPathRoot(folder)).AvailableFreeSpace;}catch{return 0;}}
    internal static string Recommend(Media m,long free){
        var choices=m.Videos.Where(v=>v.Height>0 && v.Size>0).OrderByDescending(v=>v.Height);
        if(free<=0||!choices.Any())return "";
        var best=choices.FirstOrDefault(v=>v.Size+(v.Combined?0:m.Audio.Select(a=>a.Size).DefaultIfEmpty(0).First())<free*.45);
        return best==null?"  ·  Low space":"  ·  Suggested "+best.Height+"p";
    }
    internal static IEnumerable<Options> OutputsFor(Options o,bool both){
        if(o.ThumbnailOnly){yield return o;yield break;}
        var list=new List<Options>();
        foreach(bool mode in both?new[]{false,true}:new[]{o.Audio}){
            var opt=o.Copy();opt.Audio=mode;list.Add(opt);
        }
        foreach(string fmt in (o.Extras??"").Split(',')){
            if(fmt==""||fmt=="Original"||list.Any(x=>x.Format==fmt))continue;
            var opt=o.Copy();
            if(Engine.Video.Contains(fmt)){opt.Audio=false;opt.VideoType=fmt;}
            else if(Engine.Audio.Contains(fmt)){opt.Audio=true;opt.AudioType=fmt;}
            else continue;
            list.Add(opt);
        }
        foreach(var x in list)yield return x;
    }
    internal bool Fallback(Entry j,string error){
        var o=j.Settings;
        if(!lib.Alternative||j.UsedAlternative||j.Local||o.ThumbnailOnly||!Regex.IsMatch(error,"(?i)requested format is not available|no video formats|requested format not available"))return false;
        if(o.VideoId==""&&o.AudioIds==""&&o.Track==""&&(o.Audio||o.Resolution=="Best available"))return false;
        j.UsedAlternative=true;j.Combined=false;o.VideoId=o.AudioIds=o.Track="";o.Resolution="Best available";return true;
    }
    bool offline,battery,scanning;
    string watchMessage="";
    bool Held(Entry j){return !j.Local && (offline||battery);}
    void Pulse(){
        if(tick%5==1){
            offline=lib.Network&&!System.Net.NetworkInformation.NetworkInterface.GetIsNetworkAvailable();
            battery=lib.Battery&&System.Windows.Forms.SystemInformation.PowerStatus.PowerLineStatus==System.Windows.Forms.PowerLineStatus.Offline;
            foreach(var j in active.Keys.ToList())if(Held(j)&&j.State=="Running"&&!j.Hold){
                j.Hold=true;active[j].Stop();
            }
            if(tick==1||tick%3600==1){
                if(lib.Prune(DateTime.UtcNow)>0){Switch(history);if(history)OpenLibrary();Save();}
            }
            RunRules();
        }
        if(page=="Dashboard"||page=="Statistics")Live();
    }
    void ApplyRule(string url,bool disk,Options o){
        if(lib.Simple){
            o.Extras="";o.Start=o.End=o.Range=o.VideoId=o.AudioIds=o.Track="";
            o.ThumbnailOnly=o.Split=o.ToneMap=o.TrimSilence=false;return;
        }
        foreach(var rule in lib.Rules.Where(r=>r.Enabled&&r.Kind=="Match")){
            if((disk?Path.GetExtension(url):new Uri(url).Host).Equals(rule.Match,StringComparison.OrdinalIgnoreCase)){
                o.Audio=rule.Profile.Audio;o.AudioType=rule.Profile.AudioType;o.VideoType=rule.Profile.VideoType;
                o.Rate=rule.Profile.Rate;o.Resolution=rule.Profile.Resolution;o.Codec=rule.Profile.Codec;
                o.Folder=rule.Profile.Folder;o.Extras=rule.Profile.Extras;o.Organize=rule.Profile.Organize;return;
            }
        }
    }
    internal static Dictionary<string,long> Scan(string folder){
        return Directory.EnumerateFiles(folder).Where(x=>Regex.IsMatch(x,@"(?i)\.(mp4|mkv|webm|avi|mov|m4v|mp3|wav|aac|m4a|flac|opus|ogg|wmv)$"))
            .Select(x=>new FileInfo(x)).Where(f=>f.Exists&&(f.Attributes&FileAttributes.ReparsePoint)==0)
            .ToDictionary(f=>f.FullName,f=>f.LastWriteTimeUtc.Ticks,StringComparer.OrdinalIgnoreCase);
    }
    internal bool AutoJob(Routine r,string url){
        var o=r.Profile.Copy();bool disk=r.Kind=="Folder";
        o.Playlist=!disk&&(o.Playlist||Engine.IsPlaylistLink(url));o.Private=false;
        if(disk)o.ThumbnailOnly=false;
        int count=0;
        foreach(var setting in OutputsFor(o,false)){
            if(lib.Queue.Any(j=>j.State!="Done"&&j.State!="Failed"&&Release.Key(j.Url,j.Settings)==Release.Key(url,setting)))continue;
            lib.Queue.Add(new Entry{Url=url,Title=disk?Path.GetFileName(url):null,Local=disk,Settings=setting,State="Waiting"});count++;
        }
        return count>0;
    }
    async void RunRules(){
        if(scanning||closing||lib.Rules.Count==0)return;
        scanning=true;bool changed=false;
        try{
            foreach(var r in lib.Rules.Where(x=>x.Enabled&&x.Kind!="Match").ToArray()){
                try{
                    if(r.Kind=="Folder"){
                        var listing=await Task.Run(()=>Scan(r.Source));
                        if(closing||!r.Enabled||!lib.Rules.Contains(r))continue;
                        foreach(var kv in listing){
                            long stamp;
                            if(r.Seen.TryGetValue(kv.Key,out stamp)&&stamp==kv.Value)continue;
                            if(kv.Value>DateTime.UtcNow.AddSeconds(-12).Ticks)continue;
                            try{using(File.Open(kv.Key,FileMode.Open,FileAccess.Read,FileShare.Read)){}}
                            catch(IOException){continue;}
                            AutoJob(r,kv.Key);r.Seen[kv.Key]=kv.Value;changed=true;
                        }
                        foreach(string removed in r.Seen.Keys.Except(listing.Keys).ToList()){r.Seen.Remove(removed);changed=true;}
                    }else if(r.Next>0&&r.Next<=DateTime.UtcNow.Ticks){
                        AutoJob(r,r.Source);r.Advance(DateTime.Now);changed=true;
                    }
                }catch(Exception ex){watchMessage=ex.Message;}
            }
        }finally{
            scanning=false;
            if(changed&&!closing){Switch(history);SaveNow();Pump();if(page=="Automation")Hub();}
        }
    }
    void NewRule(string type){
        if(Get<CheckBox>("Private").IsChecked==true){MessageBox.Show("Turn off Private in Downloads before saving an automation.","Downverse");return;}
        var d=new Dialog(window,type=="Folder"?"Watch a folder":type=="Match"?"Apply a format rule":"Recurring download","Save rule");
        bool folder=type=="Folder",match=type=="Match";
        var src=d.Field(folder?"Watch folder":match?"Exact domain or extension, such as .mov":"One link or playlist",folder||match?"":remoteText.Trim());
        if(folder)d.Button("Browse",()=>{using(var pick=new System.Windows.Forms.FolderBrowserDialog())if(pick.ShowDialog()==System.Windows.Forms.DialogResult.OK)src.Text=pick.SelectedPath;});
        ComboBox repeat=null;TextBox time=null;
        if(!folder&&!match){repeat=d.List("Repeat",new[]{"Daily","Weekly"},"Daily");time=d.Field("First run in local time",""+DateTime.Now.AddHours(1).ToString("yyyy-MM-dd HH:mm",CultureInfo.InvariantCulture));}
        var preset=d.List("Output",new[]{"Current settings"}.Concat(lib.Presets.Keys).ToArray(),"Current settings");
        d.Note("Uses a snapshot of your settings and the current destination. Keep Downverse open. "+(folder?"Only new or modified files at the top level are processed. Use separate input and output folders.":match?"The first matching rule sets format, quality, organization and destination for manual batches.":"Each run creates a fresh job, including previously saved videos."));
        d.Note(opt.Folder);
        d.apply.Click+=async(s,e)=>{
            try{
                var r=new Routine{Kind=type,Source=src.Text.Trim(),Profile=(preset.SelectedIndex==0?opt:lib.Presets[(string)preset.SelectedItem]).Copy()};
                r.Profile.Folder=opt.Folder;
                if(folder){
                    if(!Directory.Exists(r.Source))throw new Exception("Choose an existing folder.");
                    r.Source=Path.GetFullPath(r.Source);
                    string dest=Path.GetFullPath(opt.Folder).TrimEnd('\\'),watch=r.Source.TrimEnd('\\');
                    if(dest.Equals(watch,StringComparison.OrdinalIgnoreCase)||lib.Rules.Any(x=>x.Kind=="Folder"&&
                        (Path.GetFullPath(x.Profile.Folder).TrimEnd('\\').Equals(watch,StringComparison.OrdinalIgnoreCase)||x.Source.TrimEnd('\\').Equals(dest,StringComparison.OrdinalIgnoreCase))))throw new Exception("Keep all watched folders separate from automation outputs.");
                    d.apply.IsEnabled=false;r.Seen=await Task.Run(()=>Scan(r.Source));if(!d.box.IsVisible)return;
                }else if(match){
                    if(!Regex.IsMatch(r.Source,@"^[\w.-]+$"))throw new Exception("Enter a domain or extension.");
                    r.Match=r.Source;
                }else{
                    int bad,dup;var urls=Engine.Parse(r.Source,out bad,out dup);
                    DateTime date;
                    if(bad!=0||urls.Count!=1)throw new Exception("Enter one valid link.");
                    if(!DateTime.TryParseExact(time.Text.Trim(),"yyyy-MM-dd HH:mm",CultureInfo.InvariantCulture,DateTimeStyles.AssumeLocal,out date)||date<=DateTime.Now)throw new Exception("Use a future time like 2027-01-05 18:30.");
                    r.Source=urls[0];r.Next=date.ToUniversalTime().Ticks;r.Kind=(string)repeat.SelectedItem;
                }
                lib.Rules.Add(r);Save();d.box.Close();Hub();
            }catch(Exception ex){d.apply.IsEnabled=true;d.warning.Text=ex.Message;}
        };d.box.ShowDialog();
    }
    void Automation(Dialog left,Dialog right){
        left.Note("Use your current output settings or save a preset in Downloads or Converter.");
        left.Button("Schedule a recurring download",()=>NewRule("Daily"));
        left.Button("Watch a folder for new media",()=>NewRule("Folder"));
        left.Button("Match a domain or extension",()=>NewRule("Match"));
        left.Label("Transfer preferences");
        left.Check("Pause downloads on battery",lib.Battery).Click+=(s,e)=>{lib.Battery=((CheckBox)s).IsChecked==true;Save();};
        left.Check("Wait for a network connection",lib.Network).Click+=(s,e)=>{lib.Network=((CheckBox)s).IsChecked==true;Save();};
        left.Check("Resume interrupted jobs on launch",lib.AutoResume).Click+=(s,e)=>{lib.AutoResume=((CheckBox)s).IsChecked==true;Save();};
        left.Check("Retry unavailable formats automatically",lib.Alternative).Click+=(s,e)=>{lib.Alternative=((CheckBox)s).IsChecked==true;Save();};
        left.Note("Retry uses automatic tracks and best available quality. Your output container stays the same.");
        left.Button("Bandwidth schedule",Bandwidth);
        if(!lib.Rules.Any())right.Note("No rules yet. Scheduled jobs and watched folders appear here.");
        right.Note(watchMessage);
        foreach(var r in lib.Rules){
            right.Label(r.Kind+"   ·   "+r.Profile.Format+(r.Next>0?"   ·   "+new DateTime(r.Next,DateTimeKind.Utc).ToLocalTime().ToString("g"):""));
            right.Note(r.Source+"\n→  "+r.Profile.Folder);
            right.Check("Enabled",r.Enabled).Click+=(s,e)=>{r.Enabled=((CheckBox)s).IsChecked==true;Save();};
            right.Button("Remove rule",()=>{lib.Rules.Remove(r);Save();Hub();});
        }
    }
}

}
