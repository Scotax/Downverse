using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Input;
using System.Windows.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Reflection;
using System.Diagnostics;
using System.Globalization;
using System.Web.Script.Serialization;

namespace Drift {
partial class App {
    [STAThread] public static void Main() {
        try {
            using(var gate = new System.Threading.Mutex(false,@"Local\Drift.YtDlp.Desktop")) {
                bool acquired;
                try{acquired=gate.WaitOne(0);}catch(System.Threading.AbandonedMutexException){acquired=true;}
                if (!acquired) { if(Forward())return;MessageBox.Show("Downverse is already open.","Downverse"); return; }
                System.Net.ServicePointManager.SecurityProtocol|=System.Net.SecurityProtocolType.Tls12;
                DetectorRuntime.Initialize();
            var program = new Application();
                program.Resources=Load<ResourceDictionary>("Theme.xaml");
                #if !LITE
                if(!SystemTools.Ready()) {
                    var splash=new Window {Title="Downverse",Width=420,Height=150,WindowStartupLocation=WindowStartupLocation.CenterScreen,
                        ResizeMode=ResizeMode.NoResize,Content=new TextBlock {Text="Preparing Downverse’s built-in tools…",FontSize=18,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center}};
                    program.ShutdownMode=ShutdownMode.OnExplicitShutdown;
                    splash.Show();
                    var loading=Task.Run(()=>SystemTools.Install());
                    while(!loading.IsCompleted) {
                        Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Background,new Action(()=>{}));
                        System.Threading.Thread.Sleep(25);
                    }
                    loading.GetAwaiter().GetResult();
                    splash.Close();
                }
#endif
                var ui = new App(false);
                program.MainWindow=ui.window;program.ShutdownMode=ShutdownMode.OnMainWindowClose;
                program.Run(ui.window);
                gate.ReleaseMutex();
            }
        } catch(Exception ex) { MessageBox.Show(ex.ToString(),"Downverse could not start"); }
    }
    public static T Load<T>(string file) {
        using(var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(file)) return (T)XamlReader.Load(s);
    }
    internal Window window;
    internal Library lib;
    Options opt { get { return lib.Defaults; } }
    bool history, updating, closing, testing;
    TextBox links;
    ComboBox formats, qualities;
    ListBox rows;
    readonly Dictionary<Entry,Worker> active = new Dictionary<Entry,Worker>();
    readonly Dictionary<Entry,List<string>> logs = new Dictionary<Entry,List<string>>();
    readonly DispatcherTimer saveTimer = new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(450)};
    T Get<T>(string name) where T:FrameworkElement { return (T)window.FindName(name); }
    Button Btn(string name) { return Get<Button>(name); }
    TextBlock Txt(string name) { return Get<TextBlock>(name); }
    static Brush Color(string hex) { return (Brush)new BrushConverter().ConvertFromString(hex); }
    static Visibility Show(bool yes) { return yes ? Visibility.Visible : Visibility.Collapsed; }
    public App(bool test) {
        testing=test;
        try { lib=test?new Library():Library.Load(); }
        catch(Exception ex) {
            MessageBox.Show("Could not read the saved queue. Changes will stay in memory for this session.\n"+ex.Message,"Downverse");
            lib=new Library(); testing=true;
        }
        window=Load<Window>("Main.xaml");
        var screen=SystemParameters.WorkArea;
        window.Width=Math.Min(screen.Width,window.Width);
        window.Height=Math.Min(screen.Height,window.Height);
        links=Get<TextBox>("Links"); rows=Get<ListBox>("Rows"); rows.ItemTemplate=Load<DataTemplate>("Row.xaml");
        Get<Grid>("QueueSpace").SizeChanged+=(s,e)=>{
            Get<Canvas>("Drawing").Visibility=Show(e.NewSize.Height>=195);
            Txt("EmptyNote").Visibility=Show(e.NewSize.Height>=85);
        };
        formats=Get<ComboBox>("Format"); qualities=Get<ComboBox>("Quality");
        saveTimer.Tick+=(s,e)=>SaveNow();
        Btn("Video").Click+=(s,e)=>Mode(false);
        Btn("Audio").Click+=(s,e)=>Mode(true);
        formats.SelectionChanged+=(s,e)=>{
            if(updating || formats.SelectedItem==null) return;
            if(opt.Audio) opt.AudioType=(string)formats.SelectedItem;
            else opt.VideoType=(string)formats.SelectedItem;
            Quality(); Count(); Save();
        };
        qualities.SelectionChanged+=(s,e)=>{
            if(updating || qualities.SelectedItem==null) return;
            if(opt.Audio) opt.Rate=(string)qualities.SelectedItem;
            else opt.Resolution=(string)qualities.SelectedItem;
            Count();
            Save();
        };
        Get<CheckBox>("Playlist").IsChecked=opt.Playlist;
        Get<CheckBox>("Playlist").Click+=(s,e)=>TogglePlaylist();
        Btn("Folder").Click+=(s,e)=>OpenFolder(opt.Folder);
        Btn("Browse").Click+=(s,e)=>ChooseFolder();
        Btn("Tools").Click+=(s,e)=>Page("Tools");
        Btn("Advanced").Click+=(s,e)=>Advanced();
        Btn("Download").Click+=(s,e)=>Enqueue();
        SetUpInput();
        Btn("Paste").Click+=(s,e)=>{
            try { Append(Clipboard.GetText()); } catch { Alert("Clipboard busy. Try Ctrl+V in the links box."); }
        };
        Btn("Import").Click+=(s,e)=>{
            var pick=new Microsoft.Win32.OpenFileDialog { Filter="Text files|*.txt|All files|*.*" };
            if(pick.ShowDialog(window)==true) Import(pick.FileName);
        };
        window.PreviewDragOver+=(s,e)=>{
            if(e.Data.GetDataPresent(typeof(Entry)))return;
            e.Effects=e.Data.GetDataPresent(DataFormats.FileDrop)||e.Data.GetDataPresent(DataFormats.UnicodeText)?DragDropEffects.Copy:DragDropEffects.None;
            e.Handled=true;
        };
        window.PreviewDrop+=(s,e)=>{
            if(e.Data.GetDataPresent(typeof(Entry)))return;
            if(page=="Editor" && e.Data.GetDataPresent(DataFormats.FileDrop)){
                string[] files=(string[])e.Data.GetData(DataFormats.FileDrop);
                if(files.Length>0)LoadEditor(files[0]); e.Handled=true;return;
            }
            if(e.Data.GetDataPresent(DataFormats.FileDrop)) {
                foreach(var p in (string[])e.Data.GetData(DataFormats.FileDrop)) {
                    if(p.EndsWith(".txt",StringComparison.OrdinalIgnoreCase)){Page("Home");Import(p);}
                    else if(File.Exists(p)){Page("Converter");Append(p);}
                }
            } else if(e.Data.GetDataPresent(DataFormats.UnicodeText)){
                if(page!="Home")Page("Home");Append(e.Data.GetData(DataFormats.UnicodeText) as string);
            }
            e.Handled=true;
        };
        window.PreviewKeyDown+=(s,e)=>{
            if ((Keyboard.Modifiers & ModifierKeys.Control)==0) return;
            if((e.Key==Key.Enter && lib.Shortcut=="Ctrl+Enter" || e.Key==Key.D && lib.Shortcut=="Ctrl+D") && (page=="Home" || local) && !expanded) { e.Handled=true; Enqueue(); }
            if(e.Key==Key.L) { e.Handled=true; if(page!="Home"&&!local)Page("Home");Expand(false);links.Focus(); links.SelectAll(); }
        };
        Btn("Queue").Click+=(s,e)=>{if(history)Page("Home");else Expand(!expanded);};
        Btn("History").Click+=(s,e)=>Page("History");
        Btn("ClearDone").Click+=(s,e)=>{
            if(history) lib.History.Clear();
            else foreach(var j in lib.Queue.Where(j=>j.State=="Done").ToList()) Remove(j);
            Switch(history);Save();
        };
        Btn("PauseAll").Click+=(s,e)=>{
            bool pause=lib.Queue.Any(j=>j.State=="Waiting" || j.State=="Running");
            foreach(var j in lib.Queue) {
                if(pause && (j.State=="Waiting" || j.State=="Running")) Pause(j);
                else if(!pause && j.State=="Paused" && !active.ContainsKey(j)) j.State="Waiting";
            }
            Switch(false); Pump(); Save();
        };
        window.Closing+=(s,e)=>{
            closing=true;
            foreach(var w in active.Values) w.Stop();
            foreach(var j in lib.Queue.Where(j=>j.Settings.Private && j.State!="Done"))Studio.Clean(j);
            StopDesktop();
            SaveNow();
        };
        InitializeFeatures(); Mode(opt.Audio); Destination(); Page("Home");
        if(!testing)StartIntegration();
        if(Engine.Missing!="") Alert("Missing "+Engine.Missing+". See app settings.");
    }
    void Save() { if(!testing && !closing) saveTimer.Start(); }
    void SaveNow() {
        saveTimer.Stop();
        if(testing) return;
        try { lib.Save(); } catch(Exception ex) { Alert("Queue could not be saved. "+ex.Message); }
    }
    void Alert(string msg="") { Txt("Alert").Text=msg; Txt("Alert").Visibility=Show(msg.Length>0); }
    void Mode(bool audio) {
        opt.Audio=audio;
        foreach(string key in new[]{"Audio","Video"}) {
            bool on = audio==(key=="Audio");
            Btn(key).Background=on?Brush("Surface"):Brushes.Transparent;
            Btn(key).Foreground=Brush(on?"Violet":"Muted");
        }
        updating=true;
        formats.ItemsSource=audio?Engine.Audio:Engine.Video; formats.SelectedItem=opt.Format;
        updating=false; Quality(); Count(); Save();
    }
    void Quality() {
        updating=true;
        bool fixedRate=opt.Audio && !Engine.Lossy(opt.Format);
        Txt("QualityLabel").Text=opt.Audio?"Audio quality":"Video quality";
        qualities.ItemsSource=fixedRate?new[]{"Source quality"}:opt.Audio?Engine.Rates:Engine.Resolutions;
        if(fixedRate) qualities.SelectedIndex=0;
        else qualities.SelectedItem=opt.Quality;
        qualities.IsEnabled=!fixedRate;
        qualities.ToolTip=opt.Audio?"Target bitrate when converting audio.":"Maximum height when known. Lower resolutions may be used.";
        updating=false;
    }
    void Destination() {
        var path=opt.Folder;
        string home=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)+"\\";
        if(path.StartsWith(home,StringComparison.OrdinalIgnoreCase)) path=path.Substring(home.Length);
        Txt("Destination").Text=path; Btn("Browse").ToolTip=opt.Folder;
    }
    void ChooseFolder() {
        using(var pick=new System.Windows.Forms.FolderBrowserDialog { Description="Choose where to save new downloads",SelectedPath=opt.Folder }) {
            if(pick.ShowDialog()==System.Windows.Forms.DialogResult.OK) { opt.Folder=pick.SelectedPath; Destination(); Save(); }
        }
    }
    void OpenFolder(string folder,string file=null) {
        try {
            Directory.CreateDirectory(folder);
            var arg=Engine.Quote(folder);
            if(file!=null && File.Exists(file) && Path.GetFullPath(file).StartsWith(Path.GetFullPath(folder).TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase))
                arg="/select,"+Engine.Quote(file);
            Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),arg){UseShellExecute=false});
        } catch(Exception ex) { Alert(ex.Message); }
    }
    void Import(string path) {
        try {
            if(new FileInfo(path).Length>1000000 || !path.EndsWith(".txt",StringComparison.OrdinalIgnoreCase)) { Alert("Use a .txt file smaller than 1 MB.");return; }
            Append(File.ReadAllText(path));
        } catch(Exception ex) { Alert(ex.Message); }
    }
    void Append(string text) {
        if(String.IsNullOrWhiteSpace(text)) {Alert("No links to paste."); return;}
        links.AppendText((links.Text.Length==0?"":Environment.NewLine)+text.Trim()); links.ScrollToEnd();
    }
    void Switch(bool past) {
        history=past;

        rows.ItemsSource=null;
        rows.ItemsSource=VisibleRows(past);
        Summary();
    }
    void Summary() {
        if(expanded){
            var visible=VisibleRows(false);
            if(!rows.Items.OfType<Entry>().SequenceEqual(visible))rows.ItemsSource=visible;
            Btn("RetryFailed").IsEnabled=visible.Any(j=>j.State=="Failed");
        }
        Txt("Badge").Text=rows.Items.Count.ToString();
        Btn("Queue").Content=history?"History":"Queue";
        Btn("QueueTools").Visibility=Show(!history);
        Btn("ClearDone").Content=history?"Clear history":"Clear finished";
        Btn("ClearDone").Visibility=Show(history?lib.History.Any():lib.Queue.Any(j=>j.State=="Done"));
        bool pause=lib.Queue.Any(j=>j.State=="Waiting" || j.State=="Running");
        Btn("PauseAll").Content=pause?"Pause all":"Resume all";
        Btn("PauseAll").Visibility=Show(!history && (pause || lib.Queue.Any(j=>j.State=="Paused")));
        Get<StackPanel>("Empty").Visibility=Show(rows.Items.Count==0);
        Txt("EmptyTitle").Text=expanded && lib.Queue.Count>0?"No matching jobs":history?"No history yet":"Your queue is empty";
        Txt("EmptyNote").Text=expanded && lib.Queue.Count>0?"Try a different status or search term.":history?"Completed downloads will appear here.":local?"Choose media files above to start converting.":"Add links above and choose your format to begin.";
    }
    void Remove(Entry j) {
        if(active.ContainsKey(j)) active[j].Stop();
        lib.Queue.Remove(j); lib.History.Remove(j); logs.Remove(j);
        if(!active.ContainsKey(j) && j.State!="Done") Task.Run(()=>Studio.Clean(j));
    }
    void Pause(Entry j) {
        j.Hold=false;j.State="Paused"; j.Due=0; if(active.ContainsKey(j)) active[j].Stop(); Render(j);
    }
    void Act(Entry j) {
        if(j.State=="Done") {OpenFolder(j.Settings.Folder,j.File); return;}
        if(j.State=="Waiting"||j.State=="Running") Pause(j);
        else if(!active.ContainsKey(j)) { j.State="Waiting"; j.Retry=0; j.Due=0; Render(j); Pump(); }
        Summary(); Save();
    }
    void Render(Entry j,string detail=null,double progress=-1) {
        j.Detail=detail;
        if(j.State=="Running" && detail=="Processing…")j.Progress=Math.Max(0,j.Progress);
        else if(j.State!="Paused") j.Progress=progress;
        j.Refresh();
    }
    internal bool Idle {get{return active.Count==0;}}
    internal static int TransferWidth(bool fast,bool adaptive,int simultaneous,int retries,string limit){
        if(!String.IsNullOrEmpty(limit))return 1;
        int target=fast?Math.Min(12,16/Math.Max(1,simultaneous)):adaptive?Math.Min(6,8/Math.Max(1,simultaneous)):3;
        return Math.Max(1,target>>Math.Min(4,Math.Max(0,retries)));
    }
    internal void Pump() {
        if(closing) return;
        var now=DateTime.UtcNow.Ticks;
        int capacity=Math.Max(1,Math.Min(6,lib.Adaptive?Math.Min(lib.Workers,slots):lib.Workers));
        int pending=lib.Queue.Count(x=>x.State=="Waiting"&&!x.Local&&x.Due<=now)+active.Keys.Count(x=>!x.Local);
        foreach(var j in lib.Queue.Where(x=>x.State=="Waiting" && x.Due<=now).OrderByDescending(x=>x.Priority)) {
            if(active.Count>=capacity) break;
            if(!testing && Held(j))continue;
            if(active.Keys.Any(x=>Engine.Key(x.Url,x.Settings.Playlist)==Engine.Key(j.Url,j.Settings.Playlist)))continue;
            if(j.Local && active.Keys.Any(x=>x.Local))continue;

            var worker=new Worker(); active[j]=worker;
            j.Limit=lib.RateAt(DateTime.Now.TimeOfDay,j.Settings.Limit);
            j.Fragments=TransferWidth(lib.Fast,lib.Adaptive,Math.Min(capacity,pending),j.Retry,j.Limit);
            j.Hold=false;j.State="Running"; j.Error=null; j.Recovery=""; j.Speed=0; j.Remaining=-1; logs[j]=new List<string>();Render(j);
            Task.Run(()=>{
                var error=Engine.Run(j,worker,line=>window.Dispatcher.BeginInvoke(new Action(()=>Line(j,line))));
                window.Dispatcher.BeginInvoke(new Action(()=>Finish(j,worker,error)));
            });
        }
        Summary();
    }
    void Line(Entry j,string line) {
        if(closing || j.State!="Running" || !logs.ContainsKey(j)) return;
        var parts=line.Split('|');
        if(parts[0]=="ITEM" && parts.Length==3) {
            int index,total;
            if(int.TryParse(parts[1],out index)) {
                j.PlaylistPosition="Item "+index+(int.TryParse(parts[2],out total)?" of "+total:"");
                j.Refresh();
            }
        }
        else if(parts[0]=="DURATION" && parts.Length>=2) {j.Duration=Studio.Number(parts[1]);j.Refresh();}
        else if(parts[0]=="CHANNEL") {try{j.Channel=new JavaScriptSerializer().Deserialize<string>(line.Substring(8));}catch{}}
        else if(parts[0]=="THUMB" && !j.Settings.Private) {
            try{Picture(j,new JavaScriptSerializer().Deserialize<string>(line.Substring(6)));}catch{}
        } else if(parts[0]=="ENC" && parts.Length>1) Render(j,"Encoding  ·  "+parts[1]+"%",Studio.Number(parts[1]));
        else if(parts[0]=="PROG" && parts.Length>=4) {
            if(parts.Length>=8){
                if(Studio.Number(parts[4])>0)j.Bytes=(long)Studio.Number(parts[4]);
                j.Speed=Studio.Number(parts[5]); j.Remaining=Studio.Number(parts[6]);
            }
            double n;
            if(!Double.TryParse(parts[1].Trim().TrimEnd('%'),NumberStyles.Float,CultureInfo.InvariantCulture,out n)) n=-1;
            string detail=(n>=0?parts[1].Trim():"Downloading")+(parts[2].Contains("/")?"  ·  "+parts[2].Trim():"")+(parts[3].Contains(":")?"  ·  "+parts[3]+" left":"");
            Render(j,detail,n);
        } else if(parts[0]=="POST") {j.Speed=0; Render(j,"Processing…");}
        else if(line.StartsWith("TITLE|")||line.StartsWith("FILE|")) {
            try {
                string value=new JavaScriptSerializer().Deserialize<string>(line.Substring(line.IndexOf('|')+1));
                if(parts[0]=="TITLE") {j.Title=!j.Settings.Playlist&&!String.IsNullOrEmpty(j.CustomTitle)?j.CustomTitle:value; Render(j,"Downloading…");if(expanded)Summary();}
                else {j.Record(value);Save();}
            } catch(Exception) {Log(j,line);}
        } else Log(j,line);
    }
    void Log(Entry j,string line) {
        var list=logs[j];list.Add(line.StartsWith("LOG|")?line.Substring(4):line);
        if(list.Count>80) list.RemoveAt(0);
    }
    void Finish(Entry j,Worker worker,string error) {
        active.Remove(j);
        if(closing) return;
        if(!lib.Queue.Contains(j)) {Task.Run(()=>Studio.Clean(j));Pump();return;}
        j.Speed=0;
        if(lib.Queue.Contains(j)) {
            if(worker.Stopped) j.State=j.Hold?"Waiting":"Paused";
            else if(error!=null && Fallback(j,error)){j.State="Waiting";j.Due=0;}
            else if(error!=null && !j.Local && j.Retry<3 && System.Text.RegularExpressions.Regex.IsMatch(error,@"(?i)timeout|timed out|connection|network|temporary failure|resolve|HTTP Error 5\d\d|429")) {
                j.State="Waiting";j.Error=error;j.Due=DateTime.UtcNow.AddSeconds(15*Math.Pow(2,j.Retry++)).Ticks;slots=Math.Max(1,slots-1);
            }
            else if(error!=null || j.Count==0) { j.State="Failed";j.Error=error??"No files returned. Check link or playlist range."; }
            else {
                j.State="Done";j.Finished=DateTime.UtcNow.Ticks;
                try{j.Bytes=j.Files().Sum(path=>new FileInfo(path).Length);}catch{}

                if(!j.Settings.Private)lib.History.Insert(0,new Entry {CustomTitle=j.CustomTitle,EmbeddingPage=j.EmbeddingPage,Title=j.Title,Url=j.Url,State="Done",Settings=j.Settings,Count=j.Count,File=j.File,Local=j.Local,Bytes=j.Bytes,Picture=j.Picture,Combined=j.Combined,Outputs=j.Files().ToList(),Duration=j.Duration,Channel=j.Channel,Finished=j.Finished});
                
                if(!j.Settings.Private){Fingerprint(j,lib.History.First());AddCompletedLessons(j);Save();}
                if(history) {Switch(true);OpenLibrary();}
            }
            Render(j);
            if(j.State=="Done"||j.State=="Failed") Completed(j);
        }
        Save(); Pump();
    }
}
}
