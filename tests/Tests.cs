using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Web.Script.Serialization;
namespace Drift {
partial class Tests {
    static App a;
    static void Check(bool passed,string message) {
        if(!passed) throw new Exception(message);
        Console.WriteLine("OK "+message);
    }
    static void Screenshot(string name,int width,int height,FrameworkElement content=null) {
        var view=content??(FrameworkElement)a.window.Content;
        view.Measure(new Size(width,height));view.Arrange(new Rect(0,0,width,height));view.UpdateLayout();
        var bitmap=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
        bitmap.Render(view);
        var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bitmap));
        using(var f=File.Create("build/"+name+".png")) enc.Save(f);
    }
    static void Click(string name) {
        var button=(Button)a.window.FindName(name);button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
    static void Wait(Func<bool> done) {
        var end=DateTime.Now.AddSeconds(75);
        do {
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(()=>{}));
            Thread.Sleep(30);
            if(DateTime.Now>end) throw new Exception("Timeout");
        } while(!done());
    }
    [STAThread] public static int Main(string[] args) {
        try {
            if(args.Length>0 && args[0]!="--taskbar" && args[0]!="--browser" && typeof(Tests).Assembly.GetManifestResourceNames().Contains("tools.zip")){
                string folder=Path.Combine(Directory.GetParent(args[1]).FullName,"runtime");
                SystemTools.Install(folder);
                Check(SystemTools.Names.All(n=>File.Exists(Path.Combine(folder,n))),"unpack bundled tools");
                Check(Path.GetDirectoryName(Engine.Yt)==folder && Path.GetDirectoryName(Engine.FF)==folder,"using bundled executables");
                Check(Studio.Capture(Path.Combine(folder,"node.exe"),new[]{"--version"},new Worker()).StartsWith("v"),"bundled JavaScript runtime");
            }
            DetectorRuntime.Initialize();
            var program = new Application();
            program.Resources=App.Load<ResourceDictionary>("Theme.xaml");
            if(args.Length>0&&args[0]=="--browser"){
                int code=1;
                program.ShutdownMode=ShutdownMode.OnExplicitShutdown;
                program.Dispatcher.BeginInvoke(new Action(()=>{
                    try{code=BrowserTest(args[1],args[2]);}
                    catch(Exception ex){Console.WriteLine(ex);}
                    finally{program.Shutdown();}
                }));
                program.Run();
                return code;
            }
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(program.Dispatcher));
            a=new App(true);
            Check(a.lib.KeepOnTaskbar&&a.window.ShowInTaskbar,"new profiles minimize to the Windows taskbar");
            var upgraded=Library.Restore(@"{""Tray"":true,""Workers"":4}");
            Check(upgraded.KeepOnTaskbar&&upgraded.Workers==4,"upgrade from the old tray default preserves other preferences");
            upgraded.KeepOnTaskbar=false;
            Check(!Library.Restore(upgraded.Serialize()).KeepOnTaskbar,"tray-only opt-in survives a restart");
            if(args.Length>0&&args[0]=="--taskbar"){
                var w=a.window;
                w.ShowActivated=false;w.WindowStartupLocation=WindowStartupLocation.Manual;
                w.Left=-30000;w.Top=-30000;w.Show();
                w.WindowState=WindowState.Minimized;
                Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(()=>{}));
                Check(w.WindowState==WindowState.Minimized&&w.ShowInTaskbar&&w.IsVisible,"minimized main window stays visible to the taskbar");
                w.WindowState=WindowState.Normal;
                Check(w.IsVisible&&w.WindowState==WindowState.Normal,"restore the main window from minimized state");
                Click("Tools");
                var setting=Children<CheckBox>((ScrollViewer)w.FindName("SettingsPage")).Single(b=>b.Content as string=="Keep on taskbar when minimized");
                setting.IsChecked=false;setting.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                w.WindowState=WindowState.Minimized;
                Check(!w.IsVisible&&!Library.Restore(a.BackupSettings()).KeepOnTaskbar,"tray-only setting hides the minimized window and survives backup");
                w.Close();return 0;
            }
            DetectorChecks();
            foreach(string key in new[]{"Dashboard","Statistics","Automation","Subtitles","Help"}){
                Click(key);Screenshot(key,1254,781);
                Check(((ScrollViewer)a.window.FindName("SettingsPage")).Visibility==Visibility.Visible,key+" navigation");
            }
            Click("Home");
            var rule=new Routine{Kind="Weekly",Next=DateTime.UtcNow.AddDays(-8).Ticks};
            rule.Advance(DateTime.Now);Check(rule.Next>DateTime.UtcNow.Ticks&&rule.Next<DateTime.UtcNow.AddDays(7).Ticks,"recurring schedule catches up once");
            var demo=new Library{Retention=7,AutoResume=true};
            for(int i=0;i<125;i++)demo.Queue.Add(new Entry{Url="https://example.invalid/"+i,Settings=new Options(),State="Running"});
            demo.History.Add(new Entry{State="Done",Finished=DateTime.UtcNow.AddDays(-20).Ticks,Url="https://example.invalid/test",Settings=new Options()});
            var copy=Library.Restore(demo.Serialize());Check(copy.Queue.Count==125&&copy.Queue.All(x=>x.State=="Waiting"),"recover 125 interrupted jobs");
            Check(copy.Prune(DateTime.UtcNow)==1&&copy.History.Count==0,"automatic retention");
            Check(App.OutputsFor(new Options{Extras="MP4,MP3,MKV,FLAC"},true).Count()==4,"multiple output combinations");
            var unavailable=new Entry{Settings=new Options{VideoId="12"}};
            Check(a.Fallback(unavailable,"Requested format is not available")&&unavailable.Settings.VideoId==""&&!a.Fallback(unavailable,"Requested format is not available"),"one compatible fallback");
            var noSpace=new Entry{Settings=new Options{Folder=Environment.CurrentDirectory},Bytes=long.MaxValue};
            bool lowSpace=false;try{Studio.Space(noSpace);}catch(IOException){lowSpace=true;}
            Check(lowSpace,"low disk space prevented");
            var sample=new Media();sample.Videos.Add(new StreamChoice{Height=1080,Size=2000});sample.Videos.Add(new StreamChoice{Height=720,Size=300});
            Check(App.Recommend(sample,1000).Contains("720")&&App.Recommend(sample,10).Contains("Low space"),"storage-aware suggestion");
            var disabled=new Routine{Kind="Match",Match="example.invalid",Profile=new Options{Audio=true,AudioType="WAV"}};
            a.lib.Rules.Add(disabled);var snapshot=Library.Restore(a.lib.Serialize());
            Check(snapshot.Rules.Single().Profile.Format=="WAV","persistent domain rule");
            a.lib.Rules.Clear();
            var automatic=new Routine{Kind="Daily",Profile=new Options{Extras="MP3"}};
            Check(a.AutoJob(automatic,"https://www.youtube.com/playlist?list=PLabcdef")&&a.lib.Queue.Count==2&&a.lib.Queue.All(x=>x.Settings.Playlist),"recurring playlist creates both outputs");
            Check(!a.Diagnostics().Contains("PLabcdef")&&!a.BackupSettings().Contains("PLabcdef"),"diagnostics and preferences exclude job URLs");
            a.lib.Queue.Clear();
            Screenshot("home",1254,781);
            Click("Collapse");Screenshot("slim",945,618); Click("Collapse");
            Click("Editor");Screenshot("editor",1254,781);Click("Home");
            Check(typeof(App).Assembly.GetName().Version.ToString()=="10.0.6.0","version 10.0");
            var large=new Entry{State="Running",Progress=50,Bytes=900};
            Check(Math.Abs(Release.Progress(new[]{large,new Entry{State="Done",Bytes=100}})-.55)<.001,"byte-weighted progress");
            var old=Library.Restore(@"{""Queue"":[{""Url"":""https://example.invalid/"",""State"":""Running"",""Settings"":{},""File"":""previous.mp4""}]}");
            Check(old.Queue[0].State=="Paused" && old.Queue[0].Outputs.Count==1 && old.Queue[0].Recovery!="","restore interrupted v2 queue");
            old.BandLimit="1.5";
            Check(old.RateAt(TimeSpan.FromHours(1),"")=="1.5" && old.RateAt(TimeSpan.FromHours(10),"")=="","overnight bandwidth limit");
            Click("Tools");Screenshot("settings",1134,785);
            Click("Converter");Screenshot("converter",1134,785);
            Click("Theme");Click("Home");Screenshot("light",1134,785);Click("Theme");
            Screenshot("small",864,530);
            int bad,dupes;
            Check(Engine.Parse("https://a.b/p?list=a&v=b\nhttps://a.b/p?list=a&v=b\nfile:///bad --version\n# comment",out bad,out dupes).Count==1 && bad==1 && dupes==1,"validation and deduplication");
            if(args.Length==0)return 0;
            string root=args[0];
            a.lib.Defaults.Folder=args[1];
            var links=(TextBox)a.window.FindName("Links");
            var parentDir=Directory.GetParent(args[1]).FullName;
            ScanTest(root,Path.Combine(parentDir,"discovered"));
            var mediaPath=Path.Combine(parentDir,"sample.mp4");
            var subs=Path.Combine(parentDir,"test.srt");
            File.WriteAllText(subs,"1\n00:00:00,100 --> 00:00:01,850\nDrift test\n");
            Check(App.ReadCues(File.ReadAllText(subs)).Count==1,"subtitle preview");
            Check(Studio.PreviewImage(mediaPath,false)!=null && Studio.PreviewImage(mediaPath,true)!=null,"decoded frame and waveform");
            var experiments=Path.Combine(parentDir,"pro");Directory.CreateDirectory(experiments);
            Check(Studio.Shift(File.ReadAllText(subs),-.2).Contains("00:00:00,000 --> 00:00:01,650"),"subtitle synchronization");
            var spoken=Path.GetFullPath("build/test-speech.wav");
            if(File.Exists(Studio.Model())&&File.Exists(spoken)){
                string generated=Studio.Transcribe(spoken,experiments,new Worker(),"en");
                Check(File.ReadAllText(generated).ToLowerInvariant().Contains("welcome"),"Whisper transcription of synthetic speech");
            }
            Check(Studio.Shift(File.ReadAllText(subs),0,t=>"translated").Contains("translated"),"translated cues retain timing");
            Check(App.Scan(parentDir).ContainsKey(mediaPath),"watched folder media discovery");
            Check(App.FileIndex(new[]{mediaPath,Path.Combine(parentDir,"second.mp4")}).Values.Distinct().Count()==1,"checksum duplicate detection");
            Check(Studio.Markers(mediaPath,new Worker()).Any(x=>x.Item2=="Silence"),"silence detection");
            foreach(string mode in new[]{"GIF","Frame","Thumbnail"})
                Check(File.Exists(Studio.Still(mediaPath,experiments,0,1,mode,new Worker())),mode+" export");
            Check(File.Exists(Studio.Sample(mediaPath,experiments,.1,1,1,new Worker())),"compression preview");
            foreach(string codec in new[]{"HEVC","AV1"}){
                var encode=new Entry{Local=true,Url=mediaPath,Settings=new Options{Codec=codec,Encoder="CPU",Folder=experiments,Artist="Drift Test",Denoise=true}};
                string file=null;
                var error=Engine.Run(encode,new Worker(),line=>{if(line.StartsWith("FILE|"))file=new JavaScriptSerializer().Deserialize<string>(line.Substring(5));});
                if(error!=null)Console.WriteLine(error);
                Check(error==null&&Studio.Probe(file,new Worker()).Contains(codec.ToLowerInvariant())&&Studio.Probe(file,new Worker()).Contains("Drift Test"),codec+" conversion with metadata and denoise");
            }
            var plan=new EditPlan{Speed=1.5,Flip=true,Vertical=true,Width=180,Height=320,Watermark="Drift: 100%",Subtitle=subs};
            plan.Clips.Add(new Cut{Start=0,End=1.5});
            var render=new Entry{Url=mediaPath,Local=true,Edit=plan,Settings=new Options{Folder=experiments}};
            var why=Engine.Run(render,new Worker(),l=>{if(l.StartsWith("FILE|"))render.Record(new JavaScriptSerializer().Deserialize<string>(l.Substring(5)));});
            if(why!=null)Console.WriteLine(why);
            Check(why==null&&Math.Abs(Media.Fetch(render.File,true,false,new Worker()).Duration-1)<.2,"vertical crop, flip, speed, watermark and caption retiming");
            var project=new EditPlan{Rotation=90,Left=4,Right=4,Width=120,Height=200,Subtitle=subs,Target=1};
            project.Clips.Add(new Cut{Start=0,End=1.0});project.Clips.Add(new Cut{Start=.75,End=1.75});
            var edits=Path.Combine(parentDir,"edits");
            var job=new Entry{State="Waiting",Url=mediaPath,Local=true,Settings=new Options{Folder=edits},Edit=project};
            a.lib.Queue.Add(job);a.Pump(); Wait(()=>a.Idle);
            if(job.Error!=null)Console.WriteLine(job.Error);
            Check(job.State=="Done" && job.Outputs.Count==2,"two clip outputs");
            var v=Media.Fetch(job.File,true,false,new Worker());
            Check(v.Videos[0].Height==200 && v.Videos[0].Width==120 && Math.Abs(v.Duration-1)<0.2,"crop, rotate, resize and clip duration");
            Check(Studio.Probe(job.File,new Worker()).Contains("mov_text"),"subtitle track embedded");
            var join=new Entry{State="Waiting",Url=mediaPath,Local=true,Settings=new Options{Folder=edits},Edit=new EditPlan()};
            join.Edit.Clips.Add(new Cut{Start=.25,End=1.25});join.Edit.Append.Add(mediaPath);
            a.lib.Queue.Add(join);a.Pump(); Wait(()=>a.Idle);
            if(join.Error!=null)Console.WriteLine(join.Error);
            Check(join.State=="Done" && Math.Abs(Media.Fetch(join.File,true,false,new Worker()).Duration-3)<.2,"merge video timeline");
            Check(App.Inventory(a.lib).Count==3,"multi-file library");
            a.lib.Stars.Add(job.File);a.lib.Collections[job.File]="Cuts";
            var restored=Library.Restore(a.lib.Serialize());
            Check(restored.Stars.Contains(job.File)&&restored.Collections[job.File]=="Cuts"&&App.Inventory(restored).Count==3,"favorites and collections survive reload");
            var missing=new Entry{File=Path.Combine(edits,"missing-video.mp4"),Settings=new Options()};
            restored.History.Add(missing);Check(App.Inventory(restored).Count(x=>!x.Found)==1,"missing file detection");
            Click("History");var until=DateTime.UtcNow.AddMilliseconds(1000);Wait(()=>DateTime.UtcNow>=until);Screenshot("library",1254,781);
            Click("Home");Click("FocusQueue");Screenshot("expanded",1254,781);
            var filter=(TextBox)a.window.FindName("Filter");filter.Text="unknown query";
            Check(((ListBox)a.window.FindName("Rows")).Items.Count==0,"expanded queue search");
            filter.Text="";Click("FocusQueue");
            a.lib.History.Clear();a.lib.Queue.Clear();
            Click("Converter");
            var both=(CheckBox)a.window.FindName("Both");both.IsChecked=true;
            a.lib.Defaults.Encoder="CPU";a.lib.Defaults.Folder=edits;
            links.Text=mediaPath;Click("Download");Wait(()=>a.Idle);
            Check(a.lib.Queue.Count==2 && a.lib.Queue.All(x=>x.State=="Done") && a.lib.Queue[1].Settings.Audio,"dual output per source");
            a.lib.History.Clear();a.lib.Queue.Clear();both.IsChecked=false;Click("Home");
            a.lib.Defaults.Folder=args[1];
            links.Text=root+"sample.mp4?x=1&y=2\n"+root+"sample.mp4?x=1&y=2\n"+root+"second.mp4";
            Click("Download");Click("Audio");
            Check(a.lib.Queue.Count==2 && !a.lib.Queue[0].Settings.Audio,"batched immutable options");
            Click("PauseAll");
            Wait(()=>a.lib.Queue.All(j=>j.State=="Paused") && a.Idle);
            Click("PauseAll");
            links.Text=root+"audio.mp4"; Click("Download");
            Screenshot("batch",1064,710);
            Wait(()=>a.lib.Queue.All(j=>j.State=="Done"||j.State=="Failed"));
            foreach(var j in a.lib.Queue) Console.WriteLine(j.State+" "+j.Title+" "+j.File+" "+j.Error);
            Screenshot("done",1064,710);
            Check(a.lib.Queue.All(j=>j.State=="Done" && File.Exists(j.File)),"three outputs");
            Check(a.lib.History.Count==3 && a.lib.Queue[2].File.EndsWith(".mp3"),"audio conversion and history");
            var original=a.lib.Queue[0].File;
            links.Text=root+"sample.mp4?x=1&y=2"; Click("Download");
            Click("Video");
            ((ComboBox)a.window.FindName("Quality")).SelectedIndex=3;
            ((ComboBox)a.window.FindName("Format")).SelectedIndex=1;
            a.lib.Defaults.Playlist=true;
            a.lib.Defaults.Range="1-2";
            links.Text=root+"second.mp4"; Click("Download");
            Wait(()=>a.lib.Queue.All(j=>j.State=="Done"||j.State=="Failed"));
            foreach(var j in a.lib.Queue.Skip(3)) Console.WriteLine(j.State+" "+j.File+" "+j.Error);
            Check(File.Exists(original) && a.lib.Queue[3].State=="Done" && a.lib.Queue[3].File.EndsWith(".mp3"),"same source saved as audio preserves the original video");
            Check(a.lib.Queue[4].State=="Done" && a.lib.Queue[4].File.EndsWith(".mkv"),"MKV remux with resolution limit and playlist options");
            var serializer=new JavaScriptSerializer();
            Check(serializer.Deserialize<Library>(serializer.Serialize(a.lib)).Queue[2].Settings.Audio,"library round trip");
            Click("ClearDone"); Check(a.lib.Queue.Count==0,"clear completed");
            Click("History");Check(((ListBox)a.window.FindName("Rows")).Items.Count==5,"history tab");
            Click("Home");
            a.lib.Defaults.Playlist=false;
            a.lib.Defaults.Range="1-2"; // inactive legacy range must not truncate automatic playlists
            string yt="https://www.youtube.com/playlist?list=PL_A-b123";
            string watch="https://www.youtube.com/watch?v=video123&list=PL_A-b123&index=5";
            string share="https://youtu.be/video123?si=code&list=PL_A-b123";
            var toggle=(CheckBox)a.window.FindName("Playlist");
            links.Text=yt;
            Check(toggle.IsChecked==true && ((TextBlock)a.window.FindName("ActionText")).Text=="Download playlist","automatic playlist UI without waiting for preview");
            Check(Engine.IsPlaylistLink(watch) && Engine.IsPlaylistLink(share) && Engine.SourceUrl(watch,true)==yt && Engine.SourceUrl(share,true)==yt,"shared links start with the complete playlist");
            Check(!Engine.IsPlaylistLink("https://www.youtube.com/watch?v=video123") && !Engine.IsPlaylistLink("https://www.youtube.com/@name/playlists"),"ordinary videos and channel pages stay single");
            Check(Engine.Parse(yt+"\n"+watch+"\n"+share,out bad,out dupes,false,true).Count==1 && dupes==2,"same playlist queued only once");
            var cmd=Engine.Arguments(new Entry{Url=watch, Settings=new Options{Playlist=true}});
            Check(cmd.Contains("--yes-playlist") && !cmd.Contains("\"-I\"") && cmd.EndsWith(Engine.Quote(yt)),"entire YouTube playlist command");
            links.Text=root+"playlist.html";
            toggle.IsChecked=false;toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Click("Download");Wait(()=>a.Idle);
            Check(a.lib.Queue.Single().Count==1 && !a.lib.Queue.Single().Settings.Playlist,"manual single-item override");
            Click("ClearDone");
            links.Text=root+"playlist.html";
            Check(toggle.IsChecked==true,"new paste resets single-item override");
            ((TextBox)a.window.FindName("CustomTitle")).Text="Workshop";
            Screenshot("playlist",1254,781);
            Click("Download");
            Check(a.lib.Queue.Single().Settings.Playlist && a.lib.Queue.Single().Settings.Range=="","auto mode queues unrestricted playlist");
            Check(toggle.IsChecked==false,"automatic switch resets for next batch");
            ((ComboBox)a.window.FindName("Format")).SelectedIndex=2;
            a.lib.Defaults.Playlist=false;
            links.Text=root+"audio.mp4\n"+root+"missing.mp4"; Click("Download");
            Wait(()=>a.lib.Queue.All(j=>j.State=="Done"||j.State=="Failed"));
            foreach(var j in a.lib.Queue) Console.WriteLine(j.State+" "+j.Count+" "+j.File+" "+j.Error);
            Check(a.lib.Queue[0].Count==3 && a.lib.Queue[0].State=="Done" && a.lib.Queue[0].Outputs.All(File.Exists),"all three playlist videos saved automatically");
            Check(a.lib.Queue[0].Outputs.All(f=>Path.GetFileName(f).Contains("Workshop - "))&&a.lib.Queue[0].Outputs.Distinct().Count()==3,"custom playlist title keeps separate numbered files");
            Check(a.lib.Queue[0].PlaylistPosition=="Item 3 of 3","playlist item progress");
            Check(a.lib.Queue[1].State=="Done" && a.lib.Queue[1].File.EndsWith(".webm"),"WebM conversion");
            Check(a.lib.Queue[2].State=="Failed" && a.lib.Queue[2].Error.Length>0,"missing media isolated");
            Check(Engine.Key("https://youtu.be/abcdefghijk?si=abc",false)==Engine.Key("https://www.youtube.com/watch?v=abcdefghijk&t=30",false),"smart duplicate matching");
            var media=Media.Fetch(root+"sample.mp4",false,false,new Worker());
            Check(media.Videos.Count>0 && media.Title.Length>0,"preview format data");
            var playlist=Media.Fetch(root+"playlist.html",false,true,new Worker());
            Check(playlist.Playlist.Count==3,"playlist preview");
            var local=Path.Combine(Directory.GetParent(args[1]).FullName,"sample.mp4");
            var clip=Media.Fetch(local,true,false,new Worker());
            Check(clip.Audio.Count==1 && clip.Videos.Count==1 && clip.Duration>=1.9,"local preview and tracks");
            Click("Converter");Click("Audio");
            var o=a.lib.Defaults;
            o.Normalize=true;o.Start="0.25";o.End="1.25";
            ((CheckBox)a.window.FindName("Private")).IsChecked=true;
            links.Text=local;Click("Download");
            Wait(()=>a.Idle);
            var song=a.lib.Queue.Last();
            Console.WriteLine(song.State+" "+song.File+" "+song.Error);
            Check(song.State=="Done" && File.Exists(song.File) && Math.Abs(Media.Fetch(song.File,true,false,new Worker()).Duration-1)<0.1,"normalized local audio and trim");
            Check(!a.lib.Serialize().Contains(song.WorkId)&&!a.lib.History.Any(j=>j.Local),"private jobs omitted from saved queue and history");
            Click("Video");o.VideoType="MP4";o.Encoder="CPU";o.Normalize=false;
            links.Text=local;Click("Download");Wait(()=>a.Idle);
            var vid=a.lib.Queue.Last();Console.WriteLine(vid.State+" "+vid.File+" "+vid.Error);
            Check(vid.State=="Done" && Math.Abs(Media.Fetch(vid.File,true,false,new Worker()).Duration-1)<0.1,"local video and trim");
            Click("Home");var data=a.Export();int saved=a.lib.Queue.Count;
            a.ImportQueue(data);Check(a.lib.Queue.Count==saved+3 && a.lib.Queue.Last().State=="Paused","queue import and export");
            a.Stats();Screenshot("results",1134,785);
            var parent=Directory.GetParent(args[1]).FullName;
            var options=new Options{Folder=args[1],ThumbnailOnly=true};
            var artwork=new Entry{Url=root+"poster.html",Settings=options};
            bool printed=false;var err=Engine.Run(artwork,new Worker(),line=>{if(line.StartsWith("FILE|"))printed=true;Console.WriteLine(line);});
            if(err!=null)Console.WriteLine(err);
            Check(printed && err==null && Directory.GetFiles(args[1],"*.jpg").Length>0,"thumbnail-only mode");
            var split=new Entry{Local=true,Url=Path.Combine(parent,"chapters.mkv"),Settings=new Options{Folder=args[1],Split=true,Encoder="CPU"}};
            err=Engine.Run(split,new Worker(),line=>Console.WriteLine(line));
            Check(err==null && Directory.GetFiles(args[1],"chapters*.mp4").Length==2,"split local chapters");
            var delayed=new Entry{Local=true,Url=local,State="Waiting",Due=DateTime.UtcNow.AddHours(1).Ticks,Settings=new Options{Folder=args[1],Audio=true}};
            a.lib.Queue.Add(delayed);a.Pump();Check(a.Idle,"deferred schedule");
            delayed.Due=DateTime.UtcNow.AddSeconds(-1).Ticks;a.Stats();Wait(()=>a.Idle);
            Check(delayed.State=="Done","scheduled job launched");
            var retry=new Entry{Url=root+"retry.html",Settings=new Options{Folder=edits,Playlist=true}};
            var partialOutput=new System.Collections.Generic.List<string>();
            err=Engine.Run(retry,new Worker(),line=>{if(line.StartsWith("FILE|"))partialOutput.Add(line);});
            Console.WriteLine("Playlist partial "+err+" saved "+partialOutput.Count);
            Check(err!=null && partialOutput.Count==1,"playlist keeps completed entries on failure");
            File.Copy(local,Path.Combine(parent,"repair.mp4"));
            err=Engine.Run(retry,new Worker(),line=>{if(line.StartsWith("FILE|"))partialOutput.Add(line);});
            Check(err==null && partialOutput.Count==2,"playlist retries only missing entries");
            var remote=new Entry {Url=root+"second.mp4",Settings=new Options{Folder=args[1],Start="0.25", End="1.25",Organize="Format",Normalize=true}};
            err=Engine.Run(remote,new Worker(),line=>Console.WriteLine(line));
            if(err!=null)Console.WriteLine(err);
            Check(err==null && Directory.GetFiles(Path.Combine(args[1],"MP4"),"*.mp4").Length>0,"remote trim, normalization and subfolder");
            return 0;
        } catch(Exception ex) {Console.WriteLine(ex);return 1;}
    }
}
}
