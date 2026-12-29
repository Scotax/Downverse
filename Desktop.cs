using System;
using System.IO;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Shell;
using System.Threading.Tasks;
using Microsoft.Win32;
using Forms=System.Windows.Forms;

namespace Drift {
partial class App {
    bool dark,updatingTools;
    string toolsStatus="",after="Do nothing";
    Forms.NotifyIcon tray;
    Window mini;
    TextBlock miniLabel;
    ProgressBar miniBar;
    Button miniPause;
    DispatcherTimer clock=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
    double[] speeds=new double[32];
    int tick;
    static string[] accents={"Iris","Ocean","Jade","Rose","Amber","Slate"};
    void ApplyTheme() {
        dark=lib.Theme=="Dark" || lib.Theme=="AMOLED" || lib.Theme=="System" && Convert.ToInt32(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",1)??1)==0;
        int i=Math.Max(0,Array.IndexOf(accents,lib.Accent));
        string normal=new[]{"#5048E5","#1266D9","#007E68","#B9336C","#AC550F","#475978"}[i];
        string bright=new[]{"#A6B5FF","#78BAFF","#54DFC3","#FF8DC2","#FFBB73","#ADC9FF"}[i];
        var app=Application.Current.Resources;
        app["Base"]=Color(dark?"#0B1020":"#F4F5FA");
        app["Surface"]=Color(dark?"#161D32":"#FFFFFF");
        app["Field"]=Color(dark?"#0E1527":"#FAFAFD");
        app["Ink"]=Color(dark?"#F2F3FC":"#191D32");
        app["Muted"]=Color(dark?"#ABB3CC":"#656D85");
        app["Line"]=Color(dark?"#2B3650":"#DFE2ED");
        app["Error"]=Color(dark?"#FF97A9":"#B82D4C");
        app["Violet"]=Color(dark?bright:normal);
        app["Action"]=Color(normal);
        app["Chip"]=Color((dark?"#24":"#14")+(dark?bright:normal).Substring(1));
        if(lib.Theme=="AMOLED"){app["Base"]=Brushes.Black;app["Surface"]=Color("#0B0B0E");app["Field"]=Brushes.Black;}
        if(lib.Theme=="Frosted glass"){
            app["Base"]=new LinearGradientBrush(System.Windows.Media.Color.FromRgb(216,222,255),System.Windows.Media.Color.FromRgb(214,246,241),38);
            app["Surface"]=Color("#DDFEFFFE");app["Line"]=Color("#BCCBDE");
        }
        Btn("Theme").Content=dark?"\uE706":"\uE708";
        CustomColors();if(formats!=null)Mode(opt.Audio);
    }
    void Settings() {
        var pageBox=Get<ScrollViewer>("SettingsPage");
        var grid=new Grid {MaxWidth=1020};
        for(int i=0;i<2;i++)grid.ColumnDefinitions.Add(new ColumnDefinition());
        pageBox.Content=grid;
        Func<int,string,Dialog> make=(col,title)=>{
            var d=new Dialog();
            var content=new StackPanel();
            content.Children.Add(new TextBlock{Text=title,FontSize=20,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,0,13)});
            d.content=content;
            var card=new Border{Style=(Style)Application.Current.FindResource("Card"),Child=content,VerticalAlignment=VerticalAlignment.Top,Margin=new Thickness(col==1?9:0,0,col==1?0:9,10)};
            Grid.SetColumn(card,col);grid.Children.Add(card);return d;
        };
        var a=make(0,"Appearance & behavior");
        var theme=a.List("Theme",new[]{"System","Light","Dark","AMOLED","Frosted glass"},lib.Theme);
        var accent=a.List("Accent",accents,lib.Accent);
        theme.SelectionChanged+=(s,e)=>{lib.Theme=(string)theme.SelectedItem;ApplyTheme();Page("Tools");Save();};
        accent.SelectionChanged+=(s,e)=>{lib.Accent=(string)accent.SelectedItem;ApplyTheme();Page("Tools");Save();};
        var notify=a.Check("Desktop notifications",lib.Notify);
        notify.Click+=(s,e)=>{lib.Notify=notify.IsChecked==true;Save();};
        var taskbar=a.Check("Keep on taskbar when minimized",lib.KeepOnTaskbar);
        taskbar.ToolTip="Turn off to minimize to the system tray only. Downloads continue either way.";
        taskbar.Click+=(s,e)=>{lib.KeepOnTaskbar=taskbar.IsChecked==true;Save();};
        var count=a.List("Maximum simultaneous jobs",new[]{"1","2","3","4","5","6"},lib.Workers.ToString());
        count.SelectionChanged+=(s,e)=>{lib.Workers=count.SelectedIndex+1;Pump();Save();};
        var adaptive=a.Check("Adapt concurrency and fragment count",lib.Adaptive);
        adaptive.Click+=(s,e)=>{lib.Adaptive=adaptive.IsChecked==true;Save();Pump();};
        var speed=a.Check("High throughput for segmented video",lib.Fast);
        speed.Click+=(s,e)=>{lib.Fast=speed.IsChecked==true;Save();};
        a.Note("Use up to 12 parallel fragments on supported streams. Speed limits still apply. Retry pressure reduces concurrency.");
        var lean=a.Check("Low memory mode",lib.Lean);
        lean.Click+=(s,e)=>{lib.Lean=lean.IsChecked==true;localArt.Clear();images.Clear();cache.Clear();Save();};
        a.Note("Skip library thumbnails and background previews. Manual detection and previews remain available.");
        a.Button("Customize workspace",Customize);
        ExtraSettings(a);
        a.Label("Shortcuts");
        a.Note("Ctrl+L selects input. Ctrl+F searches the queue. Drag a queue row to change its order.");
        var b=make(1,"Tools & storage");
        foreach(var tool in new[]{Engine.Yt,Engine.FF,Engine.Probe,Engine.Node}) {
            if(tool==null)continue;
            var ver=FileVersionInfo.GetVersionInfo(tool).FileVersion;
            b.Note(Path.GetFileNameWithoutExtension(tool)+"     ·     "+(String.IsNullOrEmpty(ver)?"Included":ver));
        }
        var auto=b.Check("Automatically update tools at startup",lib.AutoUpdate);
        auto.Click+=(s,e)=>{lib.AutoUpdate=auto.IsChecked==true;Save();};
        b.Note("Checks GitHub and Node.js for new builds. Updates apply after restarting Downverse. Your other installations are unchanged.");
        b.Button(updatingTools?"Checking…":"Check and install tool updates",()=>UpdateTools()).IsEnabled=!updatingTools;
        if(toolsStatus!="")b.Note(toolsStatus);
        ReleaseControls(b);
        b.Label("Downverse 10.0 Stable   ·   "+(Release.Portable?"Portable":"Local profile"));
        b.Note("Settings and the media index are stored under "+Release.Data+".");
        b.Button("Windows integration",WindowsSettings);
        b.Button("Backup, repair and diagnostics",()=>Page("Help"));
        b.Label("Your files");
        b.Note(opt.Folder);
        b.Note("Downverse saves the queue and recent files, including source links. Private jobs skip these lists on disk.");
        b.Note("Removing a task clears its temporary workspace. Completed files stay in your output folder.");
        b.Button("Open output folder",()=>OpenFolder(opt.Folder));
    }
    async void UpdateTools() {
        if(testing||updatingTools)return;updatingTools=true;
        if(page=="Tools")Settings();
        try { toolsStatus=await Task.Run(()=>SystemTools.Update()); }
        catch(Exception ex){toolsStatus="Update unavailable. "+ex.Message;}
        updatingTools=false;if(page=="Tools")Settings();
    }
    void StartDesktop(){
        Btn("Mini").Click+=(s,e)=>Compact();
        Btn("Power").Click+=(s,e)=>{
            var d=new Dialog(window,"After the queue finishes","Apply");
            var action=d.List("One-time action",new[]{"Do nothing","Sleep","Shut down"},after);
            d.Note("Runs only after every job succeeds. You have 60 seconds to cancel. Save other work first. This setting resets when Downverse closes.");
            d.apply.Click+=(a,b)=>{after=(string)action.SelectedItem;Btn("Power").Content="After queue   ·   "+after;d.box.Close();};d.box.ShowDialog();
        };
        window.TaskbarItemInfo=new TaskbarItemInfo();
        window.StateChanged+=(s,e)=>{
            if(window.WindowState==WindowState.Minimized && !lib.KeepOnTaskbar)window.Hide();
        };
        Stats();
        if(testing)return;
        tray=new Forms.NotifyIcon{Text="Downverse",Icon=System.Drawing.Icon.ExtractAssociatedIcon(Forms.Application.ExecutablePath),Visible=true};
        var menu=new Forms.ContextMenuStrip();
        menu.Items.Add("Open Downverse",null,(s,e)=>Restore());
        menu.Items.Add("Compact view",null,(s,e)=>Compact());
        menu.Items.Add("Pause / resume all",null,(s,e)=>Btn("PauseAll").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));
        menu.Items.Add("Exit",null,(s,e)=>window.Close());
        tray.ContextMenuStrip=menu;tray.DoubleClick+=(s,e)=>Restore();
        clock.Tick+=(s,e)=>Stats();clock.Start();
        tray.BalloonTipClicked+=(s,e)=>{Restore();Page("History");};
        QuickTask("Pause or resume transfers","M 3,2 L 8,2 8,18 3,18 Z M 12,2 L17,2 17,18 12,18 Z",()=>Btn("PauseAll").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));
        QuickTask("Open folder","M1,4 L8,4 10,6 19,6 19,17 1,17 Z",()=>OpenFolder(opt.Folder));
        QuickTask("Compact view","M1,3 L19,3 19,17 1,17 Z M3,5 L3,15 17,15 17,5 Z M10,10 L16,10 16,14 10,14 Z",Compact);
        if(lib.AutoUpdate)window.Loaded+=(s,e)=>UpdateTools();
    }
    void QuickTask(string label,string geometry,Action command) {
        var icon=new DrawingImage(new GeometryDrawing(Brush("Violet"),null,Geometry.Parse(geometry)));
        var button=new ThumbButtonInfo{Description=label,ImageSource=icon};
        button.Click+=(s,e)=>command();window.TaskbarItemInfo.ThumbButtonInfos.Add(button);
    }
    void StopDesktop() {
        StopIntegration();clock.Stop();if(tray!=null){tray.Visible=false;tray.Dispose();}
        if(mini!=null)mini.Close();
    }
    void Restore(){
        if(closing)return;
        window.Show();window.WindowState=WindowState.Normal;window.Activate();
        if(mini!=null)mini.Close();
    }
    void Compact(){
        if(mini!=null){mini.Activate();return;}
        mini=new Window {Title="Downverse  ·  Compact",Width=424,Height=177,Topmost=true,WindowStartupLocation=WindowStartupLocation.CenterScreen,ResizeMode=ResizeMode.NoResize};
        var panel=new StackPanel{Margin=new Thickness(20,15,20,12)};mini.Content=panel;
        miniLabel=new TextBlock{TextTrimming=TextTrimming.CharacterEllipsis,FontWeight=FontWeights.SemiBold};
        miniBar=new ProgressBar{Height=6,Maximum=1,Foreground=Brush("Violet"),Margin=new Thickness(0,15,0,13)};
        panel.Children.Add(miniLabel);panel.Children.Add(miniBar);
        var buttons=new System.Windows.Controls.Primitives.UniformGrid{Rows=1};
        miniPause=new Button();miniPause.Click+=(s,e)=>Btn("PauseAll").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var restore=new Button{Content="Full view",Style=(Style)Application.Current.FindResource("Light")};
        restore.Click+=(s,e)=>mini.Close();buttons.Children.Add(miniPause);buttons.Children.Add(restore);panel.Children.Add(buttons);
        mini.Closed+=(s,e)=>{mini=null;Restore();};
        window.Hide();mini.Show();Stats();
    }
    internal void Stats() {
        tick++;ClipboardTick();if(!testing)Pulse();var running=active.Keys.ToArray();
        double rate=running.Sum(x=>x.Speed);
        Array.Copy(speeds,1,speeds,0,speeds.Length-1);speeds[speeds.Length-1]=rate;
        if(lib.Adaptive && tick%10==0) {
            if(rate>0 && running.Length>=slots && rate>=speeds[21]*0.9)slots=Math.Min(slots+1,lib.Workers);
            else if(speeds[21]>0 && rate<speeds[21]*0.4)slots=Math.Max(1,slots-1);
        }
        if(lib.Queue.Any(x=>x.State=="Waiting" && x.Due<=DateTime.UtcNow.Ticks) && running.Length<lib.Workers)Pump();
        double peak=Math.Max(1,speeds.Max());
        Get<System.Windows.Shapes.Polyline>("Graph").Points=new PointCollection(speeds.Select((v,i)=>new Point(i*3.94,26-v/peak*23)));
        Txt("Speed").Text=rate>0?Studio.Size(rate)+"/s":"0 KB/s";
        int n=lib.Queue.Count,done=lib.Queue.Count(x=>x.State=="Done");
        double fraction=Release.Progress(lib.Queue);
        fraction=Math.Max(0,Math.Min(fraction,1));
        double bytes=lib.Queue.Sum(x=>(double)x.Bytes),eta=running.Length==0?0:running.Max(x=>x.Remaining);
        double left=lib.Queue.Where(x=>x.State=="Waiting" || x.State=="Running").Sum(x=>x.Bytes*(1-x.Percent/100));
        bool known=rate>0 && left>0 && lib.Queue.All(x=>x.State=="Done" || x.Bytes>0);
        if(known)eta=left/rate;
        var summary=n==0?"Ready":done+" / "+n+" complete   ·   "+fraction.ToString("P0")+(bytes>0?"   ·   "+Studio.Size(bytes)+" known":"")+(eta>0?"   ·   ~"+Studio.Time(eta)+(known?" left":" active"):"");
        Txt("Overall").Text=(battery?"On battery  ·  ":offline?"Offline  ·  ":"")+summary+(n==0?"    ·    "+Studio.Size(Free(opt.Folder))+" free":"");
        if(mini!=null){
            miniLabel.Text=Txt("Speed").Text+"    "+summary;miniBar.Value=fraction;
            miniPause.Content=Btn("PauseAll").Content;miniPause.IsEnabled=Btn("PauseAll").Visibility==Visibility.Visible;
        }
        var task=window.TaskbarItemInfo;task.ProgressValue=fraction;
        task.ProgressState=running.Length>0?(fraction==0?TaskbarItemProgressState.Indeterminate:TaskbarItemProgressState.Normal):lib.Queue.Any(x=>x.State=="Paused")?TaskbarItemProgressState.Paused:TaskbarItemProgressState.None;
    }
    void Completed(Entry j) {
        if(testing)return;
        if(lib.Notify && tray!=null) {
            string text=j.Settings.Private?"Private job":j.Heading;
            try{tray.ShowBalloonTip(3500,"Downverse   ·   "+j.State,text.Substring(0,Math.Min(128,text.Length))+(j.State=="Done"&&!j.Settings.Private?"   ·   Open Library":""),j.State=="Done"?Forms.ToolTipIcon.Info:Forms.ToolTipIcon.Warning);}catch{}
        }
        if(after=="Do nothing" || !lib.Queue.All(x=>x.State=="Done"))return;
        string action=after;after="Do nothing";Btn("Power").Content="After queue   ·   Do nothing";
        Restore();
        var d=new Dialog(window,action+" in 60 seconds","Cancel action");
        var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};int left=60;
        d.Note("Your queue has finished. Save other work. Closing this dialog cancels the action.");
        d.apply.Click+=(s,e)=>d.box.Close();
        d.box.Closed+=(s,e)=>timer.Stop();
        timer.Tick+=(s,e)=>{
            if(closing || lib.Queue.Any(x=>x.State!="Done")){d.box.Close();return;}
            d.warning.Text=action+" in "+(--left)+" seconds";
            if(left>0)return;
            timer.Stop();d.box.Close();SaveNow();
            try {
                if(action=="Sleep")Forms.Application.SetSuspendState(Forms.PowerState.Suspend,false,false);
                else Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"shutdown.exe"),"/s /t 0"){UseShellExecute=false,CreateNoWindow=true});
            }catch(Exception ex){MessageBox.Show(ex.Message,"Downverse");}
        };
        timer.Start();d.box.ShowDialog();
    }
}
}
