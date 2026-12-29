using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using System.Windows.Media.Animation;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Diagnostics;

[assembly: AssemblyTitle("Downverse")]
[assembly: AssemblyProduct("Downverse")]
[assembly: AssemblyVersion("10.0.6.0")]
[assembly: AssemblyFileVersion("10.0.6.0")]
[assembly: AssemblyInformationalVersion("10.0")]

namespace Drift {
static class Release {
    public static readonly bool Portable=Environment.GetCommandLineArgs().Contains("--portable") || File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Downverse.portable")) || File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"DownDock.portable")) || File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Drift.portable"));
    public static readonly string Data=Portable?Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"DriftData"):Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Drift");
    public static string Key(string source, Options o) {
        return Engine.Key(source,o.Playlist)+"|"+String.Join("|",o.ThumbnailOnly?"jpg":o.Audio?"audio":"video",o.Format,o.Quality,o.Start,o.End,o.VideoId,o.AudioIds,o.Range,o.Track,o.Normalize.ToString(),o.Split.ToString(),o.Folder,o.Organize,o.Naming,o.Subs?o.Languages:"",o.Cover.ToString(),o.Codec,o.ToneMap.ToString(),o.Denoise.ToString(),o.TagTitle,o.Artist,o.TrimSilence.ToString());
    }
    public static double Progress(IEnumerable<Entry> queue) {
        var tasks=queue.ToList(); if(tasks.Count==0)return 0;
        double avg=tasks.Where(x=>x.Bytes>0).Select(x=>(double)x.Bytes).DefaultIfEmpty(1).Average();
        double weight=0,total=0;
        foreach(var j in tasks){
            double size=j.Bytes>0?j.Bytes:avg;
            weight+=size;total+=size*(j.State=="Done"?1:Math.Min(.99,j.Percent/100));
        }
        return total/weight;
    }
    public static void Verify(string file,Worker worker){
        var f=new FileInfo(file);
        if(!f.Exists||f.Length==0)throw new IOException("Output is missing or empty.");
        if(new[]{".srt",".vtt",".ass",".lrc",".txt",".ttml",".json",".srv3"}.Contains(f.Extension.ToLowerInvariant()))return;
        string check=Studio.Capture(Engine.Probe,new[]{"-v","error","-protocol_whitelist","file,pipe","-show_entries","stream=codec_type","-of","csv=p=0",file},worker);
        if(!check.Contains("video")&&!check.Contains("audio")&&!check.Contains("subtitle"))throw new IOException("No readable media stream in "+f.Name);
    }
}
public partial class Entry {
    public List<string> Outputs=new List<string>();
    public string Channel="",Recovery="";
    public long Finished;
    public double Duration;
    public EditPlan Edit;
    [ScriptIgnore] public string DurationText{get{return Studio.Time(Duration);}}
    [ScriptIgnore] public Visibility HasDuration{get{return Duration>0?Visibility.Visible:Visibility.Collapsed;}}
    public IEnumerable<string> Files(){return Outputs!=null&&Outputs.Count>0?Outputs.AsEnumerable():String.IsNullOrEmpty(File)?Enumerable.Empty<string>():new[]{File};}
    public void Record(string path){
        if(Outputs==null)Outputs=new List<string>();
        if(!Outputs.Contains(path,StringComparer.OrdinalIgnoreCase))Outputs.Add(path);
        Count=Outputs.Count;File=path;
    }
}
public partial class Library {
    public bool Slim,GridView=true,Monitor,Welcomed;
    public bool Smart=true,RememberSites=true,AutoPlayer=true;
    public Dictionary<string,string> Collections=new Dictionary<string,string>();
    public List<string> Stars=new List<string>();
    public string BandStart="22:00",BandEnd="07:00",BandLimit="",Shortcut="Ctrl+Enter";
    public string RateAt(TimeSpan time,string fallback) {
        TimeSpan a,b;
        if(String.IsNullOrWhiteSpace(BandLimit)||!TimeSpan.TryParse(BandStart,out a)||!TimeSpan.TryParse(BandEnd,out b))return fallback;
        bool inside=a<=b?time>=a && time<b:time>=a || time<b;
        return inside && (fallback=="" || Studio.Number(BandLimit)<Studio.Number(fallback))?BandLimit:fallback;
    }
}
partial class App {
    readonly DispatcherTimer smartTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(800)};
    int smartVersion;
    Worker smartWorker;
    bool expanded;

    string[] sidebar={"Dashboard","Home","Browser","History","Courses","Converter","Editor","Subtitles","Automation","Statistics","Tools","Help"};
    void SetupRelease(){
        Btn("Setup").Visibility=Show(!lib.Welcomed);Btn("Setup").Click+=(s,e)=>QuickSetup();
        Btn("Collapse").Click+=(s,e)=>{lib.Slim=!lib.Slim;Sidebar();Save();};
        window.SizeChanged+=(s,e)=>Sidebar();
        foreach(var key in extraPages)Btn(key).Click+=(s,e)=>Page(key);
        Personalize();Sidebar();
        Btn("Browser").Click+=(s,e)=>BrowserWorkspace();
        Btn("Cards").Click+=(s,e)=>EditCards();
        window.Loaded+=(s,e)=>{if(!testing&&lib.CheckApp)CheckAppUpdate(false);};
        Btn("Editor").Click+=(s,e)=>Page("Editor");
        Btn("FocusQueue").Click+=(s,e)=>Expand(!expanded);
        Get<ComboBox>("StateFilter").ItemsSource=new[]{"All statuses","Running","Waiting","Paused","Failed","Done"};
        Get<ComboBox>("StateFilter").SelectedIndex=0;
        Get<ComboBox>("StateFilter").SelectionChanged+=(s,e)=>Switch(false);
        Btn("RetryFailed").Click+=(s,e)=>{
            foreach(var j in rows.Items.OfType<Entry>().Where(x=>x.State=="Failed").ToList()){
                j.State="Waiting";j.Due=0;j.Retry=0;j.Refresh();
            }
            Pump();Switch(false);Save();
        };
        Get<CheckBox>("Both").Click+=(s,e)=>Count();
        smartTimer.Tick+=(s,e)=>{smartTimer.Stop();Analyze();};
        window.PreviewKeyDown+=(s,e)=>{
            if(e.Key==Key.Escape && expanded){Expand(false);e.Handled=true;}
            if(e.Key==Key.F && Keyboard.Modifiers==ModifierKeys.Control && (page=="Home"||local)){
                Expand(true);Get<TextBox>("Filter").Focus();e.Handled=true;
            }
        };
        window.Closing+=(s,e)=>{StopAnalysis();ResetFind();CloseEditor();};
    }
    void Sidebar(){
        bool slim=lib.Slim || (window.ActualWidth>0?window.ActualWidth:window.Width)<1150;
        Get<Border>("Sidebar").Width=slim?75:186;
        foreach(string n in sidebar.Concat(new[]{"Brand","Collapse"}))Txt(n+"Name").Visibility=Show(!slim);
        Txt("Version").Visibility=Show(!slim);
    }
    void Expand(bool on){
        expanded=on && (page=="Home"||local);
        Grid.SetColumnSpan(Get<Grid>("Left"),expanded?3:1);
        Grid.SetRow(Get<Border>("QueueCard"),expanded?0:2);
        Grid.SetRowSpan(Get<Border>("QueueCard"),expanded?3:1);
        Get<Border>("InputCard").Visibility=Get<Border>("Output").Visibility=Show(!expanded);
        Get<DockPanel>("QueueFilters").Visibility=Show(expanded);
        Btn("FocusQueue").Content=expanded?"\uE73F":"\uE740";
        Btn("FocusQueue").ToolTip=expanded?"Compact queue (Esc)":"Expand and search queue (Ctrl+F)";
        Switch(history);
    }
    List<Entry> VisibleRows(bool past) {
        if(past)return lib.History;
        if(!expanded)return lib.Queue;
        string text=Get<TextBox>("Filter").Text.Trim();
        int filter=Get<ComboBox>("StateFilter").SelectedIndex;
        string status=Get<ComboBox>("StateFilter").SelectedItem as string;
        Txt("SearchHint").Visibility=Show(text.Length==0);
        return lib.Queue.Where(x=>(filter<=0||x.State==status) &&
            (x.Heading+" "+x.Url+" "+x.Channel+" "+x.Settings.Format).IndexOf(text,StringComparison.OrdinalIgnoreCase)>=0).ToList();
    }
    void StopAnalysis(){
        smartVersion++;smartTimer.Stop();
        if(smartWorker!=null)smartWorker.Stop();
        smartWorker=null;
    }
    void PreviewLater(int n){
        StopAnalysis();
        Get<Image>("PreviewImage").Visibility=Visibility.Collapsed;
        Txt("Estimate").Text="";
        if(n>0 && (page=="Home"||local) && AutomaticPreviews && !testing){
            Txt("Estimate").Text=n<=12?"Checking media…":"Choose Scan links to check the entire batch";
            if(n<=12)smartTimer.Start();
        }
    }
    static long Estimate(Media m,Options o){
        if(o.ThumbnailOnly)return 0;
        if(o.Audio && o.Rate!="Best available" && m.Duration>0 && Engine.Lossy(o.Format))return (long)(m.Duration*Studio.Number(o.Rate.Split(' ')[0])*125);
        var audio=m.Audio.FirstOrDefault();
        if(o.Audio)return audio==null?0:audio.Size;
        var v=m.Videos.FirstOrDefault(x=>o.Resolution=="Best available"||x.Height<=Studio.Number(o.Resolution.Split('p')[0]));
        if(v==null||v.Size<=0)return 0;
        return v.Size+(!v.Combined&&audio!=null?audio.Size:0);
    }
    internal async void Analyze() {
        int generation=smartVersion;
        int bad,dup;var urls=Inputs(out bad,out dup);
        bool disk=local;long total=0;int sized=0,read=0,duplicates=0;string suggestion="";
        var worker=smartWorker=new Worker();
        if(!disk){
            var scanned=await Look(urls);
            if(scanned==null||generation!=smartVersion)return;
            SyncTitle(urls);
            if(scanned.Length>0){
                if(bad==0&&AutomaticPreviews&&!submitting&&window.IsEnabled)AutoPick(urls,scanned,false);
                return;
            }
        }
        foreach(string source in urls){
            if(generation!=smartVersion||worker.Stopped)return;
            try{
                bool playlist=PlaylistFor(source);
                string parent=ParentFor(source),key=MediaKey(source,playlist,parent);
                Media media;
                if(!cache.TryGetValue(key,out media) || media.Fetched<DateTime.UtcNow.AddMinutes(-15)){
                    media=await Task.Run(()=>Media.Fetch(source,disk,playlist,worker,parent));
                    if(generation!=smartVersion)return;
                    if(cache.Count>=60)cache.Clear();cache[key]=media;
                }
                if(!disk&&urls.Count==1)SyncTitle(urls);
                read++;
                if(urls.Count==1&&!opt.Audio&&!disk)suggestion=Recommend(media,Free(opt.Folder));
                long bytes=OutputsFor(opt,Get<CheckBox>("Both").IsChecked==true).Sum(x=>Estimate(media,x));
                if(bytes>0){total+=bytes;sized++;}
                if(lib.History.Any(j=>Engine.Key(j.Url,j.Settings.Playlist)==Engine.Key(source,playlist)&&j.Files().Any()))duplicates++;
                if(read==1 && urls.Count==1){
                    string heading=SuggestedName(source,parent,playlist);
                    if(heading=="")heading=media.Title;
                    Txt("Counter").Text=(playlist&&media.Playlist.Count>0?media.Playlist.Count+" playlist items  ·  ":"")+heading+(media.Duration>0?"   ·   "+Studio.Time(media.Duration):"");
                    if(!disk&&!String.IsNullOrEmpty(media.Thumb)){
                        var art=await Photo(media.Thumb);
                        if(generation!=smartVersion)return;
                        Get<Image>("PreviewImage").Source=art;Get<Image>("PreviewImage").Visibility=Show(art!=null);
                    }
                }
            }catch{if(generation!=smartVersion)return;}
            if(!disk&&read==0&&urls.Count==1&&ShouldLook(source)){
                OfferBrowser(source);
                continue;
            }
            Txt("Estimate").Text=read==0?"No estimate available":(sized>0?"~"+Studio.Size(total)+(sized<urls.Count?" known":" estimated"):read+" inspected")+(duplicates>0?"  ·  "+duplicates+" in library":"")+suggestion;
            Txt("Estimate").ToolTip=Txt("Estimate").Text;
        }
    }
    void NewBatch(){
        if(Engine.Missing!=""){Alert("Missing "+Engine.Missing);return;}
        int bad,dupes;var input=Inputs(out bad,out dupes);
        if(!local&&inputIssue!=""){Alert(inputIssue);return;}
        if(bad>0||input.Count==0){Alert(local?"Choose existing media files.":"Add valid HTTP or HTTPS links first.");return;}
        var busy=new HashSet<string>(lib.Queue.Where(j=>j.State!="Done"&&j.State!="Failed").Select(j=>Release.Key(j.Url,j.Settings)));
        var jobs=new List<Entry>();int ignored=0;
        string custom=local?"":mainTitle.Custom;
        // Two different streams may share a page title. Keep their files distinct.
        var repeatedNames=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if(!local&&input.Count>1&&custom==""){
            var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var url in input){
                var name=SuggestedName(url,ParentFor(url),PlaylistFor(url));
                if(name!=""&&!seen.Add(name))repeatedNames.Add(name);
            }
        }
        int position=0;
        foreach(string url in input){
            position++;
            var title=TitleFor(url,custom,input.Count,position);
            var o=opt.Copy();o.Private=Get<CheckBox>("Private").IsChecked==true;
            o.Playlist=PlaylistFor(url);
            if(title==""){
                title=SuggestedName(url,ParentFor(url),o.Playlist);
                if(title!=""&&repeatedNames.Contains(title))title=Engine.CleanTitle(position.ToString("00")+" - "+title);
            }
            o.Range=o.Playlist&&!lib.Simple?PlaylistRange:"";
            if(local)o.ThumbnailOnly=false;
            ApplyRule(url,local,o);
            string requested=CommandFormat(url);
            if(requested!=""){o.Audio=Engine.Audio.Contains(requested)&&requested!="Original";if(o.Audio)o.AudioType=requested;else o.VideoType=requested;}
            Pick p;if(!picks.TryGetValue(url,out p)||p.Playlist!=o.Playlist)p=null;
            if(p!=null && p.Output!=null){
                o.Audio=Engine.Audio.Contains(p.Output)&&p.Output!="Original";
                if(o.Audio)o.AudioType=p.Output;else o.VideoType=p.Output;
            }
            LinkSpec card;
            if(!local&&commandOptions.TryGetValue(url,out card)&&!String.IsNullOrEmpty(card.Quality)){
                if(o.Audio&&Engine.Rates.Contains(card.Quality))o.Rate=card.Quality;
                else if(!o.Audio&&Engine.Resolutions.Contains(card.Quality))o.Resolution=card.Quality;
            }
            bool both=Get<CheckBox>("Both").IsChecked==true&&!o.ThumbnailOnly;
            foreach(var settings in OutputsFor(o,both)){
                bool audio=settings.Audio;
                var j=new Entry{CourseId=local||o.Private?"":cardCourse,Url=url,EmbeddingPage=ParentFor(url),CustomTitle=title,State="Waiting",Local=local,Title=local?Path.GetFileName(url):null,Settings=settings,Due=schedule};
                Media m;
                if(!o.Private && cache.TryGetValue(MediaKey(url,o.Playlist,j.EmbeddingPage),out m)){
                    j.Title=!o.Playlist&&title!=""?title:m.Title;j.Channel=m.Channel;j.Duration=m.Duration;j.Bytes=Estimate(m,settings);
                    ImageSource pic;if(m.Thumb!=null&&images.TryGetValue(m.Thumb,out pic))j.Picture=pic;
                }
                if(p!=null) {
                    if(p.Range!=null)settings.Range=p.Range;
                    if(p.Start!=null){settings.Start=p.Start;settings.End=p.End;settings.Split=false;}
                    if(!audio&&!local){settings.VideoId=p.Video;j.Combined=p.Combined;}
                    settings.AudioIds=audio?p.Audio.Split('+')[0]:p.Audio;
                    if(p.Bytes>0&&!audio)j.Bytes=p.Bytes;
                    j.Title=p.Title;j.Picture=p.Image??j.Picture;
                }
                if(title!="")j.Title=title;
                if(local)try{j.Bytes=new FileInfo(url).Length;}catch{}
                if(!busy.Add(Release.Key(url,settings))){ignored++;continue;}
                jobs.Add(j);
            }
        }
        if(jobs.Count>0){
            lib.Queue.AddRange(jobs);automaticRange="";if(local)links.Clear();else ClearOnline();schedule=0;
            foreach(var url in input)picks.Remove(url);
            Count();Expand(false);Save();Pump();
            rows.ScrollIntoView(jobs.Last());
        }
        if(ignored>0)Alert(ignored+" matching output(s) already queued.");
    }
}
partial class App {
    string previousClip="";
    void ClipboardTick(){
        if(testing||!lib.Monitor||page!="Home"||!window.IsActive||Get<CheckBox>("Private").IsChecked==true)return;
        try{
            string v=Clipboard.GetText();
            if(v==previousClip||v.Length>16000)return;
            previousClip=v;
            int bad,dup;
            var found=Engine.Parse(v,out bad,out dup,opt.Playlist,true);
            if(found.Count>0 && bad==0 && String.IsNullOrWhiteSpace(OnlineText))Append(v);
        }catch{}
    }
    void QuickSetup(){
        var d=new Dialog(window,"Welcome to Downverse 10.0","Finish");
        d.Note("Choose how Downverse handles new batches. You can change these preferences in Settings later.");
        var theme=d.List("Theme",new[]{"System","Light","Dark","AMOLED","Frosted glass"},lib.Theme);
        var smart=d.Check("Fetch metadata when I paste links",lib.Smart);
        d.Note("Previews contact the linked sites. Private mode disables automatic previews.");
        var taskbar=d.Check("Keep on taskbar when minimized",lib.KeepOnTaskbar);
        var notifications=d.Check("Show completion notifications",lib.Notify);
        d.Button("Choose output folder",()=>ChooseFolder());
        d.apply.Click+=(s,e)=>{
            lib.Welcomed=true;lib.Theme=(string)theme.SelectedItem;lib.Notify=notifications.IsChecked==true;
            lib.Smart=smart.IsChecked==true;lib.KeepOnTaskbar=taskbar.IsChecked==true;Btn("Setup").Visibility=Visibility.Collapsed;
            ApplyTheme();Page(page);Save();d.box.Close();
        };
        d.box.ShowDialog();
    }
    void ExtraSettings(Dialog d) {
        d.Button("Run quick setup",QuickSetup);
        d.Label("Site sign-ins");
        var keep=d.Check("Keep me signed in to sites in Downverse",lib.RememberSites);
        keep.Click+=(s,e)=>{lib.RememberSites=keep.IsChecked==true;Save();};
        d.Note("The scan browser remembers site cookies on this Windows account. Private uses a separate temporary session. Turning this off leaves saved data in place.");
        var clear=d.Button("Clear saved site data",()=>{});
        clear.Click+=async(s,e)=>{
            if(MessageBox.Show(window,"Sign out of all sites in Downverse and clear this browser’s cookies, site storage and cache?","Downverse",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
            clear.IsEnabled=false;
            try{
                await Playback.ClearSites(Playback.ProfileRoot);
                foreach(var name in new[]{"Study","Work"})if(Directory.Exists(BrowserRoot(name)))await Playback.ClearSites(BrowserRoot(name));
                cache.Clear();images.Clear();ResetFind();
                MessageBox.Show(window,"Downverse’s saved site data was cleared.","Downverse");
            }catch(Exception ex){MessageBox.Show(window,"Could not clear site data. "+ex.Message,"Downverse");}
            finally{clear.IsEnabled=true;}
        };
        var previews=d.Check("Find embedded videos and preview pasted links automatically",lib.Smart);
        previews.Click+=(s,e)=>{lib.Smart=previews.IsChecked==true;Save();};
        var player=d.Check("Automatically check players loaded by JavaScript",lib.AutoPlayer);
        player.Click+=(s,e)=>{lib.AutoPlayer=player.IsChecked==true;Save();};
        d.Note("Check pages with no visible video link in muted, temporary browsers, up to two at once. Saved sign-ins stay separate.");
        var clipboard=d.Check("Watch clipboard on Downloads when empty",lib.Monitor);
        clipboard.Click+=(s,e)=>{lib.Monitor=clipboard.IsChecked==true;try{previousClip=Clipboard.GetText();}catch{}Save();};
        var shortcut=d.List("Start batch shortcut",new[]{"Ctrl+Enter","Ctrl+D"},lib.Shortcut);
        shortcut.SelectionChanged+=(s,e)=>{lib.Shortcut=(string)shortcut.SelectedItem;Save();};
        d.Button("Bandwidth schedule",Bandwidth);
    }
    void Bandwidth(){
            var box=new Dialog(window,"Bandwidth schedule","Apply");
            box.Note("Applies to each new or resumed transfer during this local time window. A lower per-job limit takes precedence.");
            var a=box.Field("From (HH:mm)",lib.BandStart);var b=box.Field("Until (HH:mm)",lib.BandEnd);
            var rate=box.Field("MB/s per job · blank disables",lib.BandLimit);
            box.apply.Click+=(s,e)=>{
                TimeSpan value;
                if(!TimeSpan.TryParseExact(a.Text,@"hh\:mm",null,out value)||!TimeSpan.TryParseExact(b.Text,@"hh\:mm",null,out value)||rate.Text!=""&&(!Regex.IsMatch(rate.Text,@"^\d{1,5}(\.\d{1,3})?$")||Studio.Number(rate.Text)<=0)){box.warning.Text="Check the time and speed.";return;}
                lib.BandStart=a.Text;lib.BandEnd=b.Text;lib.BandLimit=rate.Text;Save();box.box.Close();
            };box.box.ShowDialog();
    }
}

}
