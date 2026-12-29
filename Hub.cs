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

partial class App {
    readonly string[] extraPages={"Courses","Dashboard","Subtitles","Automation","Statistics","Help"};
    TextBlock performance,nowPlaying,graphLabel;
    System.Windows.Shapes.Polyline activity;
    PerformanceCounter cpu;
    List<PerformanceCounter> gpu=new List<PerformanceCounter>();
    bool countersStarted;
    Dialog Card(Grid grid,int col,int row,string title){
        var stack=new StackPanel();
        var b=new Border{Style=(Style)Application.Current.FindResource("Card"),Child=stack,Margin=new Thickness(col==0?0:8,0,col==0?8:0,16)};
        Grid.SetColumn(b,col);Grid.SetRow(b,row);grid.Children.Add(b);
        stack.Children.Add(new TextBlock{Text=title,FontSize=18,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,0,12)});
        return new Dialog{content=stack};
    }
    void Hub(){
        var view=Get<ScrollViewer>("SettingsPage");
        var grid=new Grid{MaxWidth=1160};
        for(int i=0;i<2;i++){grid.ColumnDefinitions.Add(new ColumnDefinition());grid.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});}
        view.Content=grid;view.ScrollToHome();
        if(page=="Courses"){Courses(grid);return;}
        if(page=="Automation"){Automation(Card(grid,0,0,"Automation center"),Card(grid,1,0,"Saved rules"));return;}
        if(page=="Help"){Support(Card(grid,0,0,"Help & troubleshooting"),Card(grid,1,0,"Backup & recovery"));return;}
        if(page=="Subtitles"){Speech(Card(grid,0,0,"Offline transcription"),Card(grid,1,0,"Subtitle tools"));return;}
        var files=Inventory(lib).Where(f=>f.Found).ToList();
        var a=Card(grid,0,0,"Transfer activity");
        var b=Card(grid,1,0,"Storage by format");
        nowPlaying=Note("",true);a.content.Children.Add(nowPlaying);
        var canvas=new Grid{Background=Brush("Field"),Height=96,Margin=new Thickness(0,12,0,10)};
        activity=new System.Windows.Shapes.Polyline{Stretch=Stretch.None,StrokeThickness=2,Stroke=Brush("Violet"),StrokeLineJoin=PenLineJoin.Round};
        canvas.SizeChanged+=(s,e)=>{if(activity!=null&&activity.Parent==canvas)Live();};canvas.Children.Add(activity);a.content.Children.Add(canvas);
        graphLabel=Note("");a.content.Children.Add(graphLabel);
        performance=Note("");performance.Margin=new Thickness(0,8,0,8);a.content.Children.Add(performance);
        a.Button("Open queue",()=>{Page("Home");Expand(true);});
        double sum=files.Sum(x=>(double)x.Size);
        b.Note(files.Count+" library files   ·   "+Studio.Size(sum)+" used   ·   "+Studio.Size(Free(opt.Folder))+" free");
        if(files.Count==0)b.Note("Downloaded and converted files will appear here.");
        foreach(var g in files.GroupBy(x=>x.Extension).OrderByDescending(g=>g.Sum(x=>x.Size)).Take(4)){
            var bytes=g.Sum(x=>x.Size);
            b.Label(g.Key+"     "+Studio.Size(bytes));
            b.content.Children.Add(new ProgressBar{Height=6,Maximum=Math.Max(1,sum),Value=bytes,Foreground=Brush("Violet"),Background=Brush("Chip"),BorderThickness=new Thickness(0)});
        }
        b.Button("Open library",()=>Page("History"));
        var c=Card(grid,0,1,"Downloads");var d=Card(grid,1,1,page=="Dashboard"?"Recent files":"Largest files");
        foreach(var period in new[]{1,7,30}){
            var since=DateTime.Today.AddDays(1-period).ToUniversalTime().Ticks;
            var recent=lib.History.Where(j=>!j.Local&&j.Finished>=since).ToList();
            c.Label((period==1?"Today":"Last "+period+" days")+"      "+recent.Sum(j=>j.Count)+" files   ·   "+Studio.Size(recent.Sum(j=>(double)j.Bytes)));
        }
        c.Note("Includes saved playlist items and sidecar files. Private jobs are excluded.");
        c.Button("New download",()=>Page("Home"));
        var listing=page=="Dashboard"?files:files.OrderByDescending(f=>f.Size).ToList();
        foreach(var f in listing.Take(4)){
            var item=Note(Studio.Size(f.Size)+"     "+f.Title);item.Margin=new Thickness(0,4,0,6);item.ToolTip=f.Path;
            item.Cursor=System.Windows.Input.Cursors.Hand;item.MouseLeftButtonUp+=(s,e)=>OpenFolder(Path.GetDirectoryName(f.Path),f.Path);d.content.Children.Add(item);
        }
        if(files.Count==0)d.Note("Select a file here to reveal it in Explorer.");
        d.Button("Find duplicates and renamed files",ScanLibrary);
        d.Button("Refresh",Hub);
        Live();
        if(!testing&&!countersStarted)InitCounters();
    }
    async void InitCounters(){
        countersStarted=true;
        var counters=new List<PerformanceCounter>();PerformanceCounter proc=null;
        await Task.Run(()=>{
            try{proc=new PerformanceCounter("Processor","% Processor Time","_Total");proc.NextValue();}catch{}
            try{
                string pid="pid_"+Process.GetCurrentProcess().Id+"_";
                foreach(var n in new PerformanceCounterCategory("GPU Engine").GetInstanceNames().Where(n=>n.StartsWith(pid)).Take(24)){
                    var pc=new PerformanceCounter("GPU Engine","Utilization Percentage",n);
                    pc.NextValue();counters.Add(pc);
                }
            }catch{}
        });
        cpu=proc;gpu=counters;
    }
    void Live(){
        if(activity==null)return;
        var peak=Math.Max(1,speeds.Max());
        double width=((Grid)activity.Parent).ActualWidth>1?((Grid)activity.Parent).ActualWidth:320;
        activity.Points=new PointCollection(speeds.Select((x,i)=>new Point(6+i*(width-12)/(speeds.Length-1),86-76*x/peak)));
        nowPlaying.Text=(speeds.Last()==0?"0 KB":Studio.Size(speeds.Last()))+"/s     ·     "+active.Count+" active     ·     "+lib.Queue.Count(x=>x.State=="Waiting")+" waiting";
        graphLabel.Text="Last 32 seconds     ·     Peak "+(speeds.Max()==0?"0 KB":Studio.Size(speeds.Max()))+"/s";
        string load="—",graphics="—";
        try{if(cpu!=null)load=cpu.NextValue().ToString("0")+"%";}catch{}
        try{if(gpu.Any())graphics=gpu.Max(x=>x.NextValue()).ToString("0")+"%";}catch{}
        using(var p=Process.GetCurrentProcess())performance.Text="CPU "+load+"    ·    Downverse GPU "+graphics+"    ·    RAM "+Studio.Size(p.WorkingSet64);
    }
    async void Fingerprint(Entry j,Entry historyItem){
        var paths=j.Files().ToList();
        var computed=await Task.Run(()=>{
            var hashes=new Dictionary<string,string>();
            foreach(string path in paths)try{hashes[path]=SystemTools.Hash(path);}catch{}
            return hashes;
        });
        if(!closing){historyItem.Prints=computed;Save();}
    }
    internal static Dictionary<string,string> FileIndex(IEnumerable<string> paths){
        var index=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(string path in paths.Distinct(StringComparer.OrdinalIgnoreCase)){
            try{if(File.Exists(path))index[path]=SystemTools.Hash(path);}catch{}
        }
        return index;
    }
    async void ScanLibrary(){
        var d=new Dialog(window,"Library scan","Close");
        d.Note("Compare file contents and reconnect missing files renamed in the same folder. No files are deleted.");
        var label=Note("Reading files…");d.content.Children.Add(label);
        var files=Inventory(lib);
        var paths=files.Where(f=>f.Found).Select(x=>x.Path).ToList();
        var missing=files.Where(x=>!x.Found&&x.Job.Prints.ContainsKey(x.Path)).ToList();
        var task=Task.Run(()=>{
            foreach(string dir in missing.Select(m=>Path.GetDirectoryName(m.Path)).Distinct())try{paths.AddRange(Scan(dir).Keys);}catch{}
            return FileIndex(paths);
        });
        d.box.Loaded+=async(s,e)=>{
            var hashes=await task;if(!d.box.IsVisible)return;
            int linked=0;
            foreach(var file in files.Where(x=>x.Found))if(hashes.ContainsKey(file.Path))file.Job.Prints[file.Path]=hashes[file.Path];
            foreach(var f in missing){
                var found=hashes.FirstOrDefault(x=>x.Value==f.Job.Prints[f.Path]&&Path.GetDirectoryName(x.Key)==Path.GetDirectoryName(f.Path));
                if(found.Key==null)continue;
                foreach(var j in lib.Queue.Concat(lib.History).Where(x=>x.Outputs.Contains(f.Path))){
                    j.Outputs[j.Outputs.IndexOf(f.Path)]=found.Key;
                    if(j.File==f.Path)j.File=found.Key;
                    j.Prints.Remove(f.Path);j.Prints[found.Key]=found.Value;
                }
                if(lib.Stars.Remove(f.Path))lib.Stars.Add(found.Key);
                if(lib.Collections.ContainsKey(f.Path)){lib.Collections[found.Key]=lib.Collections[f.Path];lib.Collections.Remove(f.Path);}
                linked++;
            }
            var groups=hashes.GroupBy(x=>x.Value).Where(g=>g.Count()>1).ToList();
            label.Text=linked+" reconnected   ·   "+groups.Count+" matching groups";
            foreach(var group in groups.Take(100))d.Note(String.Join("\n",group.Select(x=>x.Key))+"\n");
            Save();
        };d.box.ShowDialog();
        await task;
        if(page=="Statistics"||page=="Dashboard")Hub();
    }
    internal string Diagnostics(){
        return "Downverse 10.0\nWindows "+Environment.OSVersion.Version+"\n"+String.Join("\n",SystemTools.Names.Select(n=>n+"   "+(File.Exists(SystemTools.DirectoryFor(n)==null?"":Path.Combine(SystemTools.DirectoryFor(n),n))?"available":"check installation")))+
          "\n"+String.Join("\n",lib.Queue.Where(x=>!x.Settings.Private).GroupBy(x=>x.State).Select(g=>g.Key+"   "+g.Count()))+
          "\n"+String.Join("\n",lib.Queue.Where(j=>!j.Settings.Private&&j.State=="Failed").Select(j=>Engine.Advice(j.Error)).Distinct());
    }
    void Support(Dialog a,Dialog b){
        a.Note("Paste links in Downloads and choose your format. Playlist links include every available item. Use Preview to select fewer items. Ctrl+L focuses input and Ctrl+F searches the queue.");
        a.Label("Smart video detection");
        a.Note("Paste multiple pages into Downloads and choose Scan links or View links. Copy the results, save a text file or choose Use links. For a single page, Downverse checks for a player and fills in a single clear video. Check the suggested title or type your own, then click Download. Use Review for multiple matches. If a scan misses a video, choose Manual browser. Press Play and select a stream, or choose Pick on page and click a purple label. Use selected returns to Downloads. Protected videos may be unavailable.");
        a.Note("Use Converter for local files. In Editor, drag waveform edges to trim, then export or add more clips. Subtitles works locally.");
        a.Label("Troubleshooting");
        if(lib.Recovered)a.Note("The last settings file was unreadable. Downverse loaded the automatic backup.");
        a.Note(Engine.Missing==""?"Core tools detected.":("Missing "+Engine.Missing));
        var errors=lib.Queue.Where(j=>j.State=="Failed"&&!j.Settings.Private).ToList();
        foreach(string tip in errors.Select(x=>Engine.Advice(x.Error)).Distinct())a.Note(tip);
        if(!errors.Any())a.Note("No failed public jobs. If a site changes, check tool updates in Settings.");
        a.Button("Inspect failed jobs",()=>{Page("Home");Expand(true);Get<ComboBox>("StateFilter").SelectedItem="Failed";});
        a.Button("Export anonymous diagnostics",()=>{
            var p=new SaveFileDialog{FileName="Downverse-diagnostics.txt",Filter="Text|*.txt"};
            if(p.ShowDialog(window)==true)try{File.WriteAllText(p.FileName,Diagnostics());}catch(Exception ex){MessageBox.Show(ex.Message);}
        });
        a.Note("Reports include versions, component status, counts and general advice. URLs, filenames, paths and raw logs are excluded.");
        a.Button("Verify local media",async()=>{
            var pick=new OpenFileDialog{Multiselect=true};if(pick.ShowDialog(window)!=true)return;
            foreach(var path in pick.FileNames)try{
                await Task.Run(()=>Studio.Capture(Engine.FF,new[]{"-v","error","-xerror","-nostdin","-protocol_whitelist","file,pipe","-i",path,"-map","0:V?","-map","0:a?","-f","null","-"},new Worker(),null,-1));
                a.Note(Path.GetFileName(path)+"   ·   Decoded successfully");
            }catch(Exception ex){a.Note(Path.GetFileName(path)+"   ·   "+ex.Message);}
        });
        b.Note("Back up preferences and presets. Backups exclude queue links, history and automation rules. Restore keeps your current queue.");
        b.Button("Back up settings",()=>Preferences(false));
        b.Button("Restore settings",()=>Preferences(true));
        b.Label("Application tools");
        b.Note("Close other work in Downverse before repair. Restart Downverse to activate the bundled versions.");
        #if LITE
        b.Button("Download verified components",async()=>{
#else
        b.Button("Restore bundled components",async()=>{
#endif
            if(!Idle||updatingTools||testing){b.Note("Wait until the queue and updates are idle.");return;}
            updatingTools=true;
            try{await Task.Run(()=>SystemTools.Repair());b.Note("Repair complete. Restart Downverse.");}
            catch(Exception ex){b.Note(ex.Message);}finally{updatingTools=false;}
        });
        b.Button("Verify a release checksum",()=>{
            var p=new OpenFileDialog{Filter="Windows executable or ZIP|*.exe;*.zip"};
            if(p.ShowDialog(window)!=true)return;
            var d=new Dialog(window,"Check release","Verify");var hash=d.Field("Expected SHA-256 from a trusted source","");
            d.apply.Click+=async(s,e)=>{try{var v=await Task.Run(()=>SystemTools.Hash(p.FileName));d.warning.Text=v.Equals(hash.Text.Trim(),StringComparison.OrdinalIgnoreCase)?"Checksum matches.":"Checksum mismatch. Do not run this file.";}catch(Exception ex){d.warning.Text=ex.Message;}};
            d.box.ShowDialog();
        });
        var names=new[]{"Keep history","1 day","7 days","30 days","90 days"};int[] days={0,1,7,30,90};
        var retention=b.List("Automatically clear completed records",names,names[Math.Max(0,Array.IndexOf(days,lib.Retention))]);
        retention.SelectionChanged+=(s,e)=>{lib.Retention=days[retention.SelectedIndex];Save();};
        b.Note("Applies on startup and hourly to dated records. Media files are kept. Use Private before pasting to skip saving a job.");
    }
    internal string BackupSettings(){
        var backup=new Library{Fast=lib.Fast,Lean=lib.Lean,Defaults=opt,Presets=lib.Presets,Workers=lib.Workers,Adaptive=lib.Adaptive,Theme=lib.Theme,Accent=lib.Accent,Notify=lib.Notify,KeepOnTaskbar=lib.KeepOnTaskbar,Smart=lib.Smart,AutoPlayer=lib.AutoPlayer,BandStart=lib.BandStart,BandEnd=lib.BandEnd,BandLimit=lib.BandLimit,Shortcut=lib.Shortcut,Language=lib.Language,Glass=lib.Glass,Tint=lib.Tint,Wallpaper=lib.Wallpaper,TextSize=lib.TextSize,Hidden=lib.Hidden,Simple=lib.Simple,Network=lib.Network,Battery=lib.Battery,Alternative=lib.Alternative,Slim=lib.Slim};
        return backup.Serialize();
    }
    void Preferences(bool restore){
        FileDialog pick=restore?(FileDialog)new OpenFileDialog():new SaveFileDialog{FileName="Downverse-settings.json"};
        pick.Filter="Downverse preferences|*.json";
        if(pick.ShowDialog(window)!=true)return;
        try{
            if(!restore){File.WriteAllText(pick.FileName,BackupSettings());return;}
            var b=Library.Restore(File.ReadAllText(pick.FileName));
            if(b.Workers<1||b.Workers>6||b.Presets==null||b.Presets.Values.Concat(new[]{b.Defaults}).Any(o=>o==null||!Engine.Video.Contains(o.VideoType)||!Engine.Audio.Contains(o.AudioType)||!Engine.Resolutions.Contains(o.Resolution)||!Engine.Rates.Contains(o.Rate)||!Path.IsPathRooted(o.Folder)))throw new Exception("Invalid preferences.");
            if(MessageBox.Show("Replace preferences and presets from this trusted backup?","Downverse",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
            b.CheckApp=lib.CheckApp;b.WebProfile=lib.WebProfile;b.Bookmarks=lib.Bookmarks;b.Courses=lib.Courses;b.RememberSites=lib.RememberSites;b.History=lib.History;b.Queue=lib.Queue;b.Rules=lib.Rules;b.Collections=lib.Collections;b.Stars=lib.Stars;b.AutoResume=lib.AutoResume;b.AutoUpdate=lib.AutoUpdate;b.Monitor=lib.Monitor;b.Retention=lib.Retention;b.HotKeys=lib.HotKeys;
            lib=b;ApplyTheme();Personalize();Sidebar();Destination();Get<CheckBox>("Level").IsChecked=opt.Normalize;Page("Tools");Save();
        }catch(Exception ex){MessageBox.Show(ex.Message,"Downverse");}
    }
}

}
