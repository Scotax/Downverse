using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Input;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Microsoft.Win32;
using System.Windows.Media.Animation;

namespace Drift {
partial class App {
    string page="",remoteText="",localText="";
    bool local {get{return page=="Converter";}}
    // A manual opt-out is scoped to the links currently in the input.
    bool singleOnly;
    string singleInput, automaticRange="";
    bool PlaylistFor(string source) {
        return !local && !singleOnly && (opt.Playlist || Engine.IsPlaylistLink(source));
    }
    string PlaylistRange { get {return opt.Playlist?opt.Range:automaticRange;} }
    void TogglePlaylist() {
        bool enabled=Get<CheckBox>("Playlist").IsChecked==true;
        singleOnly=!enabled && !String.IsNullOrWhiteSpace(links.Text);
        singleInput=links.Text;
        automaticRange="";
        opt.Playlist=enabled && !InputsHavePlaylist();
        opt.Range="";
        Count();Save();
    }
    bool InputsHavePlaylist(){
        int bad,dup;
        return !local && Engine.Parse(OnlineText,out bad,out dup).Any(Engine.IsPlaylistLink);
    }
    long schedule;
    int slots=2;
    Point dragStart;
    Entry drag;
    static Brush Brush(string resource) {return (Brush)Application.Current.FindResource(resource);}
    void InitializeFeatures() {
        ApplyTheme();SetupRelease();
        Get<Border>("InputCard").SizeChanged+=(s,e)=>Txt("InputTitle").Visibility=Show(e.NewSize.Width>=520||local);
        Btn("Home").Click+=(s,e)=>Page("Home");
        Btn("Converter").Click+=(s,e)=>Page("Converter");
        Btn("ChooseFiles").Click+=(s,e)=>{
            var pick=new OpenFileDialog {Title="Select local media",Multiselect=true,Filter="Audio and video|*.mp4;*.mov;*.mkv;*.avi;*.webm;*.m4a;*.mp3;*.wav;*.aac;*.opus;*.ogg;*.flac;*.m4v;*.mka;*.ts;*.wmv;*.flv|All files|*.*"};
            if(pick.ShowDialog(window)==true) Append(String.Join(Environment.NewLine,pick.FileNames));
        };
        Btn("Theme").Click+=(s,e)=>{lib.Theme=dark?"Light":"Dark";ApplyTheme();Page(page);Save();};
        Btn("Schedule").Click+=(s,e)=>Schedule();
        Btn("Encoding").Click+=(s,e)=>ProOptions();
        Btn("FindVideos").Click+=(s,e)=>FindVideos();
        Btn("ManualBrowser").Click+=(s,e)=>ManualBrowser();
        Btn("Preview").Click+=(s,e)=>Inspect();
        Btn("Presets").Click+=(s,e)=>Presets();
        Btn("QueueTools").Click+=(s,e)=>QueueFile();
        Get<TextBox>("Filter").TextChanged+=(s,e)=>{if(expanded)Switch(false);};
        Get<CheckBox>("Private").Click+=(s,e)=>{ResetFind();if(Get<CheckBox>("Private").IsChecked==true){cache.Clear();images.Clear();picks.Clear();}Count();};
        Get<CheckBox>("Level").IsChecked=opt.Normalize;
        Get<CheckBox>("Level").Click+=(s,e)=>{opt.Normalize=Get<CheckBox>("Level").IsChecked==true;Save();};
        rows.AddHandler(Button.ClickEvent,new RoutedEventHandler((s,e)=>{
            var b=e.OriginalSource as Button;
            if(b==null || !(b.DataContext is Entry))return;
            var j=(Entry)b.DataContext;
            switch((string)b.Tag) {
                case "Info": Details(j);break;
                case "Act":Act(j);break;
                case "Remove":Remove(j);Switch(history);Save();break;
            }
        }));
        rows.PreviewMouseLeftButtonDown+=(s,e)=>{
            dragStart=e.GetPosition(rows);
            var obj=e.OriginalSource as FrameworkElement;
            drag=history || obj==null?null:obj.DataContext as Entry;
        };
        rows.MouseMove+=(s,e)=>{
            if(drag!=null && e.LeftButton==MouseButtonState.Pressed && Math.Abs(e.GetPosition(rows).Y-dragStart.Y)>7){
                Entry item=drag;drag=null; DragDrop.DoDragDrop(rows,new DataObject(typeof(Entry),item),DragDropEffects.Move);
            }
        };
        rows.DragOver+=(s,e)=>{if(e.Data.GetDataPresent(typeof(Entry))){e.Effects=DragDropEffects.Move;e.Handled=true;}};
        rows.Drop+=(s,e)=>{
            if(history||!e.Data.GetDataPresent(typeof(Entry)))return;
            var item=e.Data.GetData(typeof(Entry)) as Entry;
            var obj=e.OriginalSource as FrameworkElement;
            var target=obj==null?null:obj.DataContext as Entry;
            if(item!=null && item!=target && lib.Queue.Contains(item)){
                int index=target==null?lib.Queue.Count-1:lib.Queue.IndexOf(target);
                lib.Queue.Remove(item);lib.Queue.Insert(Math.Max(index,0),item);
                if(target!=null)item.Priority=target.Priority;
                Switch(false); Save();
            }
            e.Handled=true;
        };
        StartDesktop();
    }
    void Page(string next) {
        if(page=="Converter") localText=links.Text;
        if(page=="Home")remoteText=links.Text;
        if(page=="Editor" && next!="Editor")CloseEditor();
        StopAnalysis();ResetFind();page=next;history=page=="History";expanded=false;
        Txt("PageTitle").Text=Txt(next+"Name").Text;
        Get<Grid>("MainArea").BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(0.66,1,TimeSpan.FromMilliseconds(160)));
        Get<Grid>("EditorPage").Visibility=Show(page=="Editor");
        Get<Grid>("LibraryPage").Visibility=Show(history);
        bool config=page=="Tools"||extraPages.Contains(page);
        Get<ScrollViewer>("SettingsPage").Visibility=Show(config);
        Get<Grid>("Workspace").Visibility=Show(!config&&!history&&page!="Editor");
        foreach(var name in sidebar) {
            Btn(name).Background=name==page?Brush("Chip"):Brushes.Transparent;
            Btn(name).Foreground=Brush(name==page?"Violet":"Muted");
        }
        if(config){if(page=="Tools")Settings();else Hub();return;}
        if(history){Switch(true);OpenLibrary();return;}
        if(page=="Editor"){EditorScreen();return;}
        Expand(false);
        links.Text=local?localText:remoteText;
        Txt("Hint").Text=local?"Drop media files here or choose Add files":"Paste links, iframe code or a yt-dlp command";
        Txt("InputTitle").Visibility=Show(local||Get<Border>("InputCard").ActualWidth>=520);
        Txt("InputTitle").Text=local?"Local media":"Add links";
        Btn("Cards").Visibility=Btn("FindVideos").Visibility=Btn("Paste").Visibility=Btn("Import").Visibility=Get<CheckBox>("Playlist").Visibility=Show(!local);
        Get<StackPanel>("TitleBox").Visibility=Show(!local);
        Get<StackPanel>("EmbedArea").Visibility=Show(!local);
        Get<Grid>("Left").RowDefinitions[0].Height=new GridLength(local?215:276);
        Btn("Encoding").Visibility=Show(local&&!lib.Simple);
        Btn("ChooseFiles").Visibility=Get<CheckBox>("Level").Visibility=Show(local);
        Count();Switch(history);
    }
    List<string> Inputs(out int bad,out int dupes) {
        if(!local){
            var result=Engine.Parse(OnlineText,out bad,out dupes,opt.Playlist,!singleOnly);
            if(inputIssue!=""||(!String.IsNullOrWhiteSpace(embedBox.Text)&&LinkSpec.Address(embedBox.Text)=="")){
                bad=Math.Max(1,bad);result.Clear();
            }
            return result;
        }
        bad=dupes=0;
        var found=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var items=new List<string>();
        foreach(var line in links.Text.Split('\n')){
            string f=line.Trim().Trim('"');
            if(f=="")continue;
            if(f.IndexOfAny(Path.GetInvalidPathChars())>=0||!Path.IsPathRooted(f)||!File.Exists(f))bad++;
            else if(found.Add(f)) items.Add(f);else dupes++;
        }
        return items;
    }
    void Count() {
        Alert();int bad,dup;
        if(!local && singleOnly && singleInput!=links.Text)singleOnly=false;
        var input=Inputs(out bad,out dup);
        int n=input.Count;
        if(!local&&n>1)Btn("FindVideos").Content=input.All(u=>selections.ContainsKey(u)||scans.ContainsKey(u)&&scans[u].Status==System.Threading.Tasks.TaskStatus.RanToCompletion)?"View links":"Scan links";
        int playlists=input.Count(PlaylistFor);
        bool full=playlists>0 && PlaylistRange=="" && !input.Any(u=>picks.ContainsKey(u)&&picks[u].Playlist&&!String.IsNullOrEmpty(picks[u].Range));
        var toggle=Get<CheckBox>("Playlist");
        toggle.IsChecked=!local && (opt.Playlist || playlists>0);
        toggle.Content=playlists==0?"Download playlist":full?"Download entire playlist":"Download selected items";
        Txt("Hint").Visibility=Show(links.Text.Length==0);
        Btn("ClearInput").Visibility=Show(links.Text.Length>0||PageOnly);
        Btn("Preview").IsEnabled=n>0;
        Get<CheckBox>("Both").Content="Also save "+(opt.Audio?opt.VideoType:opt.AudioType);
        Get<CheckBox>("Both").Visibility=Show(!lib.Simple&&(local||!opt.ThumbnailOnly));
        SyncTitle(input);
        PreviewLater(n);
        Txt("Counter").Text=links.Text.Length==0&&!PageOnly?(local?"Originals are kept":"One link or command per line"):
            n+(local?" file":" link")+(n==1?"":"s")+(dup>0?"  ·  "+dup+" duplicate":"")+(bad>0?"  ·  "+bad+" invalid":"");
        if(!local&&bad==0&&n>0){
            int paired=input.Count(url=>ParentFor(url)!="");
            if(paired>0)Txt("Counter").Text+=n==1?"  ·  Embedding page attached":"  ·  "+paired+" with embedding page";
            if(PageOnly)Txt("Counter").Text="1 page to scan";
        }
        if(!local&&inputIssue!="")Alert(inputIssue);
        else if(!local&&!String.IsNullOrWhiteSpace(embedBox.Text)&&LinkSpec.Address(embedBox.Text)=="")Alert("Enter one valid page URL or clear the embedding page.");
        if(!local&&cardCourse!=""&&bad==0){var course=lib.Courses.FirstOrDefault(c=>c.Id==cardCourse);if(course!=null)Txt("Counter").Text+="  ·  "+course.Name;}
        if(playlists>0 && bad==0)Txt("Counter").Text+=full?"  ·  All playlist videos":"  ·  Selected items";
        Txt("Counter").Foreground=Brush(bad>0?"Error":"Muted");
        Txt("ActionText").Text=(schedule>DateTime.UtcNow.Ticks?"Schedule":local?"Convert":opt.ThumbnailOnly?"Save artwork":"Download")+(n>1?" "+n+(local?" files":" links"):"");
        if(n==1 && full && !opt.ThumbnailOnly && schedule<=DateTime.UtcNow.Ticks)Txt("ActionText").Text="Download playlist";
        TranslateBatch(n,full);
        if(!String.IsNullOrEmpty(opt.Extras)&&!opt.ThumbnailOnly){
            var outputs=OutputsFor(opt,Get<CheckBox>("Both").IsChecked==true).ToList();
            if(outputs.Count>1)Txt("ActionText").Text+="  ·  "+outputs.Count+" formats";
            Btn("Download").ToolTip=String.Join(", ",outputs.Select(x=>x.Format));
        }else Btn("Download").ToolTip="Start batch ("+lib.Shortcut+")";
        Btn("Schedule").Content=schedule>DateTime.UtcNow.Ticks?new DateTime(schedule,DateTimeKind.Utc).ToLocalTime().ToString("g"):"Schedule";
    }
    void Schedule() {
        var d=new Dialog(window,"Schedule batch","Apply");
        var when=schedule>DateTime.UtcNow.Ticks?new DateTime(schedule,DateTimeKind.Utc).ToLocalTime():DateTime.Now.AddHours(1);
        var date=new DatePicker{SelectedDate=when.Date};d.content.Children.Add(date);
        var time=d.Field("Local time (24-hour)",when.ToString("HH:mm"));
        d.Note("Applies to the next batch. Keep Downverse running or minimized. Downverse does not wake this PC.");
        d.Button("Start immediately",()=>{schedule=0;Count();d.box.Close();});
        d.apply.Click+=(s,e)=>{
            TimeSpan v;
            if(!date.SelectedDate.HasValue || !TimeSpan.TryParseExact(time.Text,@"hh\:mm",null,out v) || date.SelectedDate.Value.Add(v)<=DateTime.Now){d.warning.Text="Choose a future time like 18:30.";return;}
            schedule=date.SelectedDate.Value.Add(v).ToUniversalTime().Ticks;Count();d.box.Close();
        };d.box.ShowDialog();
    }
    void Presets() {
        var d=new Dialog(window,"Output presets","Close");
        Action<Options> use=o=>{
            singleOnly=false;automaticRange="";string folder=opt.Folder;lib.Defaults=o.Copy();opt.Folder=folder;Mode(opt.Audio);
            Get<CheckBox>("Playlist").IsChecked=opt.Playlist;Get<CheckBox>("Level").IsChecked=opt.Normalize;Count();Save();d.box.Close();
        };
        d.Button("1080p   ·   MP4",()=>use(new Options{Resolution="1080p"}));
        d.Button("4K   ·   MKV",()=>use(new Options{Resolution="2160p (4K)",VideoType="MKV"}));
        d.Button("320 kbps   ·   MP3",()=>use(new Options{Audio=true,Rate="320 kbps"}));
        foreach(var kv in lib.Presets) {
            var panel=new DockPanel();var del=new Button{Content="Remove"};
            del.Click+=(s,e)=>{lib.Presets.Remove(kv.Key);panel.Visibility=Visibility.Collapsed;Save();};
            DockPanel.SetDock(del,Dock.Right);panel.Children.Add(del);
            var b=new Button{Content=kv.Key};b.Click+=(s,e)=>use(kv.Value);
            panel.Children.Add(b);d.content.Children.Add(panel);
        }
        var name=d.Field("Name this preset","");
        d.Button("Save current settings",()=>{
            string label=name.Text.Trim();
            if(label==""||lib.Presets.ContainsKey(label)){d.warning.Text="Choose a new name.";return;}
            lib.Presets[label]=opt.Copy();Save();d.box.Close();
        });d.box.ShowDialog();
    }
    void QueueFile() {
        var d=new Dialog(window,"Transfer queue","Close");
        d.Note("Export saves links and individual format settings. Private jobs and local files are excluded. Imported jobs start paused and use your current output folder.");
        d.Button("Export queue",()=>{
            var pick=new SaveFileDialog{FileName="Downverse queue.json",Filter="Queue|*.json"};
            if(pick.ShowDialog(d.box)!=true)return;
            try {File.WriteAllText(pick.FileName,Export());d.box.Close();}catch(Exception e){d.warning.Text=e.Message;}
        });
        d.Button("Import queue",()=>{
            var pick=new OpenFileDialog{Filter="Queue|*.json"};
            if(pick.ShowDialog(d.box)!=true)return;
            try {
                if(new FileInfo(pick.FileName).Length>8000000)throw new Exception("Queue exceeds 8 MB.");
                ImportQueue(File.ReadAllText(pick.FileName));d.box.Close();
            }catch(Exception e){d.warning.Text=e.Message;}
        });d.box.ShowDialog();
    }
    internal string Export() {
        return new JavaScriptSerializer{MaxJsonLength=8000000}.Serialize(lib.Queue.Where(j=>!j.Local&&!j.Settings.Private)
            .Select(j=>new{j.Url,j.Priority,j.Settings,j.Combined,j.EmbeddingPage,j.CustomTitle}));
    }
    internal void ImportQueue(string json) {
        var batch=new JavaScriptSerializer{MaxJsonLength=8000000}.Deserialize<Entry[]>(json);
        var output=new List<Entry>();
        foreach(var j in batch){
            var o=j.Settings;int bad,dup;
            if(String.IsNullOrWhiteSpace(j.Url)||Engine.Parse(j.Url,out bad,out dup).SingleOrDefault()!=j.Url || o==null||!Engine.Video.Contains(o.VideoType)||!Engine.Audio.Contains(o.AudioType)
              || !Engine.Rates.Contains(o.Rate)||!Engine.Resolutions.Contains(o.Resolution)||!Regex.IsMatch(o.Range,@"^[0-9,-]{0,8192}$")
              || !Regex.IsMatch(o.Limit,@"^[0-9.]{0,10}$")|| !Regex.IsMatch(o.Languages,@"^[a-zA-Z0-9,-]{0,300}$")
              || !Regex.IsMatch(o.Track,@"^[a-zA-Z0-9-]{0,40}$")||!Regex.IsMatch(o.VideoId,@"^[a-zA-Z0-9_.-]{0,90}$")
              || !Regex.IsMatch(o.AudioIds,@"^[a-zA-Z0-9_.+-]{0,160}$"))throw new Exception("Invalid link or format settings.");
            if(o.Start==null || o.End==null)throw new Exception("Invalid trim settings.");
            Studio.Seconds(o.Start);Studio.Seconds(o.End);
            o.Folder=opt.Folder;o.Encoder="Auto";o.Private=false;
            output.Add(new Entry{Url=j.Url,EmbeddingPage=Engine.ParentPage(j.EmbeddingPage,j.Url),CustomTitle=Engine.CleanTitle(j.CustomTitle),Settings=o,State="Paused",Combined=j.Combined,Priority=Math.Max(-1,Math.Min(1,j.Priority))});
        }
        lib.Queue.AddRange(output);Switch(false);Save();
    }
}
}
