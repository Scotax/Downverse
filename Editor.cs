using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Diagnostics;
using System.Globalization;
using System.Threading.Tasks;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace Drift {
public class Cut {public double Start,End;}
public class EditPlan {
    public List<Cut> Clips=new List<Cut>();
    public List<string> Append=new List<string>();
    public string Subtitle="";
    public int Rotation,Width,Height,Left,Right,Top,Bottom;
    public double Target;
    public double Speed=1;
    public bool Flip,Vertical;
    public string Watermark="";
}
static partial class Studio {
    public static ImageSource PreviewImage(string source,bool waveform){
        try{
            string mode=waveform?"-filter_complex \"aformat=channel_layouts=mono,showwavespic=s=1100x112:colors=0x9875FA:scale=sqrt\"":"-vf \"scale=480:-2\"";
            var start=new ProcessStartInfo(Engine.FF,"-nostdin -v error -protocol_whitelist file,pipe -i "+Engine.Quote(source)+" "+mode+" -frames:v 1 -f image2pipe -vcodec png pipe:1"){
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
            using(var p=Process.Start(start))using(var data=new MemoryStream()){
                p.BeginErrorReadLine();
                var task=p.StandardOutput.BaseStream.CopyToAsync(data);
                if(!p.WaitForExit(25000)){p.Kill();return null;}
                task.Wait();
                if(data.Length==0)return null;
                data.Position=0;
                var b=new BitmapImage();b.BeginInit();b.CacheOption=BitmapCacheOption.OnLoad;b.StreamSource=data;b.EndInit();b.Freeze();return b;
            }
        }catch{return null;}
    }
    static string F(double value){return value.ToString("0.###",CultureInfo.InvariantCulture);}
    internal static string ExportEdit(Entry j,Worker w,Action<string> report){
        var plan=j.Edit;
        if(plan.Clips.Count==0 || plan.Clips.Count>1 && plan.Append.Count>0)throw new Exception("Use one clip for a merge.");
        var files=new[]{j.Url}.Concat(plan.Append).ToArray();
        var meta=files.Select(f=>Media.Parse(Probe(f,w),true)).ToList();
        if(meta.Any(m=>m.Videos.Count==0 || m.Duration<=0))throw new Exception("Select local videos with a known duration.");
        bool audio=meta.Any(m=>m.Audio.Count>0);
        int width=plan.Width>0?plan.Width:meta[0].Videos[0].Width-plan.Left-plan.Right;
        int height=plan.Height>0?plan.Height:meta[0].Videos[0].Height-plan.Top-plan.Bottom;
        if(plan.Rotation%180!=0 && plan.Width==0){int n=width;width=height;height=n;}
        width-=width%2;height-=height%2;
        if(width<2||height<2||width>8192||height>8192)throw new Exception("Invalid canvas size after cropping.");
        Directory.CreateDirectory(Work(j));
        int index=0;
        foreach(var cut in plan.Clips){
            if(cut.Start<0||cut.End<=cut.Start||cut.End>meta[0].Duration+0.05)throw new Exception("Clip is outside the video.");
            var args=new List<string>{"-nostdin","-hide_banner","-loglevel","error","-progress","pipe:1","-y"};
            var graph=new List<string>();var join=new StringBuilder();double total=0;
            for(int k=0;k<files.Length;k++){
                double length=k==0?cut.End-cut.Start:meta[k].Duration;
                total+=length;
                if(k==0)args.AddRange(new[]{"-ss",F(cut.Start),"-t",F(length)});
                args.AddRange(new[]{"-protocol_whitelist","file,pipe","-i",files[k]});
                string chain="["+k+":V:0]setpts=PTS-STARTPTS,";
                if(k==0){
                    if(plan.Left+plan.Right+plan.Top+plan.Bottom>0)
                        chain+="crop=iw-"+(plan.Left+plan.Right)+":ih-"+(plan.Top+plan.Bottom)+":"+plan.Left+":"+plan.Top+",";
                    chain+=plan.Rotation==90?"transpose=1,":plan.Rotation==180?"hflip,vflip,":plan.Rotation==270?"transpose=2,":"";
                }
                if(plan.Flip)chain+="hflip,";
                if(plan.Vertical)chain+="scale="+width+":"+height+":force_original_aspect_ratio=increase,crop="+width+":"+height+",";
                graph.Add(chain+"scale="+width+":"+height+":force_original_aspect_ratio=decrease:force_divisible_by=2,pad="+width+":"+height+":(ow-iw)/2:(oh-ih)/2,setsar=1,format=yuv420p[v"+k+"]");
                join.Append("[v"+k+"]");
                if(audio){
                    string input=meta[k].Audio.Count==0?"anullsrc=r=48000:cl=stereo":"["+k+":a:0]aresample=48000,aformat=channel_layouts=stereo,apad";
                    graph.Add(input+",atrim=duration="+F(length)+",asetpts=PTS-STARTPTS[a"+k+"]");join.Append("[a"+k+"]");
                }
            }
            graph.Add(join.ToString()+"concat=n="+files.Length+":v=1:a="+(audio?"1[vout][aout]":"0[vout]"));
            if(plan.Speed<0.5||plan.Speed>2)throw new Exception("Choose a speed between 0.5 and 2.");
            total/=plan.Speed;
            graph.Add("[vout]setpts=PTS/"+F(plan.Speed)+(plan.Watermark!=""?",drawtext=textfile=mark.txt:expansion=none:fontsize=h/20:fontcolor=white:box=1:boxcolor=black@0.42:boxborderw=5:x=w-tw-12:y=h-th-12":"")+"[final]");
            if(plan.Watermark!="")File.WriteAllText(Path.Combine(Work(j),"mark.txt"),plan.Watermark,new UTF8Encoding(false));
            if(audio)graph.Add("[aout]atempo="+F(plan.Speed)+"[sound]");
            bool embed=false;
            if(plan.Subtitle!=""){
                var captions=new StringBuilder();int cueId=0;
                Func<double,string> stamp=t=>TimeSpan.FromSeconds(t).ToString(@"hh\:mm\:ss\,fff");
                foreach(var cue in App.ReadCues(File.ReadAllText(plan.Subtitle))){
                    double from=Math.Max(cut.Start,cue.Item1),to=Math.Min(cut.End,cue.Item2);
                    if(to<=from)continue;
                    captions.AppendLine((++cueId).ToString()).AppendLine(stamp((from-cut.Start)/plan.Speed)+" --> "+stamp((to-cut.Start)/plan.Speed)).AppendLine(cue.Item3).AppendLine();
                }
                if(cueId>0){
                    embed=true;
                    string sub=Path.Combine(Work(j),"clip.srt");
                    File.WriteAllText(sub,captions.ToString(),new UTF8Encoding(false));
                    args.AddRange(new[]{"-protocol_whitelist","file,pipe","-i",sub});
                }
            }
            args.AddRange(new[]{"-filter_complex",String.Join(";",graph),"-map","[final]","-c:v","libx264","-preset","veryfast"});
            if(audio)args.AddRange(new[]{"-map","[sound]","-c:a","aac","-b:a","128k"});
            if(embed)args.AddRange(new[]{"-map",files.Length+":s:0","-c:s","mov_text","-disposition:s:0","default"});
            if(plan.Target>0){
                int rate=(int)(plan.Target*8192*0.97/total)-(audio?128:0);
                if(rate<60)throw new Exception("Target size is too small for this duration.");
                args.AddRange(new[]{"-b:v",Math.Min(rate,100000)+"k"});
            }else args.AddRange(new[]{"-crf","19"});
            var temp=Path.Combine(Work(j),"render.mp4");
            args.AddRange(new[]{"-movflags","+faststart","-t",F(total),temp});
            Capture(Engine.FF,args,w,line=>{
                if(line.StartsWith("out_time_us="))report("ENC|"+F(100*(index+Math.Min(1,Number(line.Substring(12))/1000000/total))/plan.Clips.Count));
            },-1,null,Work(j));
            Release.Verify(temp,w);
            var target=NewName(j.Settings.Folder,Path.GetFileNameWithoutExtension(j.Url)+(plan.Append.Count>0?" - merged":" - clip "+(index+1).ToString("00")),"mp4");
            File.Move(temp,target);report("FILE|"+new JavaScriptSerializer().Serialize(target));index++;
        }
        Clean(j);return null;
    }
}
partial class App {
    EditPlan edit=new EditPlan();
    string sourceVideo;
    Media sourceInfo;
    MediaElement player;
    Image waves,still;
    Canvas timeline;
    TextBlock trimLabel,clipLabel,subtitleLine,editStatus;
    Button exportButton,openStage;
    TextBox resize,crop,size;
    ComboBox rotation;
    int editorGeneration;
    Worker editorWorker;
    double first,last;
    int dragging;
    List<Tuple<double,double,string>> subtitles=new List<Tuple<double,double,string>>();
    DispatcherTimer editorClock=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(100)};
    bool playing;
    void CloseEditor(){
        editorGeneration++;editorClock.Stop();if(editorWorker!=null)editorWorker.Stop();
        if(player!=null)player.Close();playing=false;sourceVideo=null;sourceInfo=null;subtitles.Clear();
    }
    string[] ChooseVideo(bool multiple){
        var pick=new OpenFileDialog{Title="Choose local video",Multiselect=multiple,Filter="Video|*.mp4;*.mov;*.avi;*.mkv;*.webm;*.wmv;*.m4v;*.ts|All files|*.*"};
        return pick.ShowDialog(window)==true?pick.FileNames:new string[0];
    }
    void EditorScreen(){
        CloseEditor();
        var host=Get<Grid>("EditorPage");host.Children.Clear();host.ColumnDefinitions.Clear();
        host.ColumnDefinitions.Add(new ColumnDefinition());host.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(306)});
        var left=new DockPanel();
        var main=new Border{Child=left,Style=(Style)Application.Current.FindResource("Card"),Padding=new Thickness(16),Margin=new Thickness(0,0,16,0)};host.Children.Add(main);
        var bar=LinePanel();
        bar.Children.Add(ActionButton("Open video",()=>{var chosen=ChooseVideo(false);if(chosen.Length>0)LoadEditor(chosen[0]);}));
        bar.Children.Add(ActionButton("Play / pause",()=>{
            if(sourceInfo==null)return;
            if(playing)player.Pause();
            else{if(player.Position.TotalSeconds>=last||player.Position.TotalSeconds<first)player.Position=TimeSpan.FromSeconds(first);still.Visibility=Visibility.Collapsed;player.Play();}
            playing=!playing;
        }));
        bar.Children.Add(ActionButton("Add clip",()=>{
            if(sourceInfo==null)return;edit.Clips.Add(new Cut{Start=first,End=last});UpdateClips();
        }));
        bar.Children.Add(ActionButton("Undo clip",()=>{if(edit.Clips.Any())edit.Clips.RemoveAt(edit.Clips.Count-1);UpdateClips();}));
        AddDock(left,bar,Dock.Top);
        editStatus=Note("Choose a video to start editing.");editStatus.Margin=new Thickness(0,8,0,8);AddDock(left,editStatus,Dock.Top);
        clipLabel=Note("Drag either edge to trim. Click the waveform to seek.");clipLabel.Margin=new Thickness(0,8,0,0);AddDock(left,clipLabel,Dock.Bottom);
        var lane=new Grid{Height=83,Background=Brush("Base"),ClipToBounds=true};
        waves=new Image{Stretch=Stretch.Fill};lane.Children.Add(waves);
        timeline=new Canvas{Background=Brushes.Transparent,Cursor=Cursors.SizeWE};lane.Children.Add(timeline);
        AddDock(left,lane,Dock.Bottom);
        trimLabel=Note("In    00:00             Out    00:00",true);trimLabel.Margin=new Thickness(0,10,0,10);AddDock(left,trimLabel,Dock.Bottom);
        var stage=new Grid{Background=Brushes.Black};
        player=new MediaElement{LoadedBehavior=MediaState.Manual,UnloadedBehavior=MediaState.Close,ScrubbingEnabled=true,Stretch=Stretch.Uniform};
        still=new Image{Stretch=Stretch.Uniform};
        stage.Background=Brush("Field");
        stage.Children.Add(player);stage.Children.Add(still);
        openStage=ActionButton("Select a video to edit",()=>{var chosen=ChooseVideo(false);if(chosen.Length>0)LoadEditor(chosen[0]);},"Primary");
        openStage.HorizontalAlignment=HorizontalAlignment.Center;openStage.VerticalAlignment=VerticalAlignment.Center;openStage.Padding=new Thickness(20,0,20,0);
        stage.Children.Add(openStage);
        subtitleLine=new TextBlock{Foreground=Brushes.White,Background=Color("#9A000000"),TextWrapping=TextWrapping.Wrap,FontSize=17,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Bottom,Margin=new Thickness(18)};
        stage.Children.Add(subtitleLine);left.Children.Add(stage);
        player.MediaFailed+=(s,e)=>{playing=false;still.Visibility=Visibility.Visible;editStatus.Text="Windows cannot play this codec. Timeline and export remain available.";};
        player.MediaEnded+=(s,e)=>playing=false;
        editorClock.Tick-=PreviewTick;editorClock.Tick+=PreviewTick;
        timeline.SizeChanged+=(s,e)=>DrawTrim();
        timeline.MouseLeftButtonDown+=(s,e)=>{
            if(sourceInfo==null)return;
            double x=e.GetPosition(timeline).X,k=timeline.ActualWidth/sourceInfo.Duration;
            dragging=Math.Abs(x-first*k)<15?1:Math.Abs(x-last*k)<15?2:3;
            playing=false;player.Pause();timeline.CaptureMouse();MoveTrim(x);
        };
        timeline.MouseMove+=(s,e)=>{if(dragging!=0&&timeline.IsMouseCaptured)MoveTrim(e.GetPosition(timeline).X);};
        timeline.MouseLeftButtonUp+=(s,e)=>{timeline.ReleaseMouseCapture();dragging=0;};
        var right=new DockPanel();var box=new Border{Child=right,Style=(Style)Application.Current.FindResource("Card"),Padding=new Thickness(18)};
        Grid.SetColumn(box,1);host.Children.Add(box);
        exportButton=ActionButton("Export MP4",ExportVideo,"Primary");exportButton.IsEnabled=false;exportButton.Margin=new Thickness(0,12,0,0);AddDock(right,exportButton,Dock.Bottom);
        var d=new Dialog();
        right.Children.Add(new ScrollViewer{Content=d.content,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        d.Label("Video adjustments");
        rotation=d.List("Rotate clockwise",new[]{"0°","90°","180°","270°"},"0°");
        crop=d.Field("Crop pixels · left, top, right, bottom","0,0,0,0");
        resize=d.Field("Output size · width × height","");
        d.Note("Blank uses the cropped size. Example 1280x720");
        size=d.Field("Target size in MB (approximate)","");
        EditorTools(d);
        d.Button("Add videos to merge",()=>{if(sourceInfo==null)return;edit.Append.AddRange(ChooseVideo(true));UpdateClips();});
        d.Button("Clear merge list",()=>{edit.Append.Clear();UpdateClips();});
        d.Button("Preview and embed subtitles",()=>AddSubtitles());
        d.Button("Remove subtitles",()=>{edit.Subtitle="";subtitles.Clear();subtitleLine.Text="";UpdateClips();});
        d.Button("Choose output folder",()=>ChooseFolder());
        d.Note("Playback shows the source. Adjustments apply at export. A merge joins the selected clip and appended videos in selection order.");
    }
    void UpdateClips(){
        var list=edit.Clips.Select(x=>Studio.Time(x.Start)+"–"+Studio.Time(x.End)).Concat(edit.Append.Select(Path.GetFileName)).ToList();
        if(edit.Subtitle!="")list.Add(Path.GetFileName(edit.Subtitle));
        clipLabel.Text=list.Count==0?"Drag either edge to trim. Click the waveform to seek.":String.Join("  ·  ",list);
        clipLabel.ToolTip=clipLabel.Text;
    }
    void AddSubtitles(){
        if(sourceInfo==null)return;
        var p=new OpenFileDialog{Filter="SubRip or WebVTT|*.srt;*.vtt"};
        if(p.ShowDialog(window)!=true)return;
        try{
            var cues=ReadCues(File.ReadAllText(p.FileName));
            if(cues.Count==0)throw new Exception("No timed subtitle cues found.");
            edit.Subtitle=p.FileName;subtitles=cues;UpdateClips();
        }catch(Exception e){editStatus.Text=e.Message;}
    }
    internal static List<Tuple<double,double,string>> ReadCues(string input){
        var list=new List<Tuple<double,double,string>>();
        foreach(string block in Regex.Split(input.Trim(),@"\r?\n\s*\r?\n")){
            var m=Regex.Match(block,@"(?m)^([\d:,.]+)\s+-->\s+([\d:,.]+)[^\n]*\n([\s\S]+)");
            if(m.Success)list.Add(Tuple.Create(Studio.Seconds(m.Groups[1].Value.Replace(',','.')),Studio.Seconds(m.Groups[2].Value.Replace(',','.')),m.Groups[3].Value.Trim()));
        }
        return list;
    }
    async void LoadEditor(string source){
        CloseEditor();openStage.Visibility=Visibility.Visible;edit=new EditPlan();UpdateClips();exportButton.IsEnabled=false;
        var w=editorWorker=new Worker();int gen=editorGeneration;
        editStatus.Text="Reading video…";waves.Source=still.Source=null;
        try{
            var m=await Task.Run(()=>Media.Fetch(source,true,false,w));
            if(gen!=editorGeneration)return;
            if(m.Videos.Count==0||m.Duration<=0)throw new Exception("Choose a local video with a known duration.");
            openStage.Visibility=Visibility.Collapsed;sourceVideo=source;sourceInfo=m;first=0;last=m.Duration;DrawTrim();
            editStatus.Text=Path.GetFileName(source)+"   ·   "+m.Videos[0].Width+" × "+m.Videos[0].Height;
            player.Source=new Uri(source);player.Pause();still.Visibility=Visibility.Visible;
            editorClock.Start();exportButton.IsEnabled=true;
            var art=await Task.Run(()=>Studio.PreviewImage(source,false));if(gen!=editorGeneration)return;
            still.Source=art;
            if(m.Audio.Count>0){var wave=await Task.Run(()=>Studio.PreviewImage(source,true));if(gen==editorGeneration)waves.Source=wave;}
        }catch(Exception e){if(gen==editorGeneration)editStatus.Text=e.Message;}
    }
    void PreviewTick(object s,EventArgs e){
        if(sourceInfo==null)return;
        double pos=player.Position.TotalSeconds;
        if(playing&&pos>=last){player.Pause();playing=false;}
        var cue=subtitles.FirstOrDefault(x=>x.Item1<=pos&&x.Item2>pos);
        subtitleLine.Text=cue==null?"":cue.Item3;
        if(playing)DrawTrim();
    }
    void MoveTrim(double x){
        if(sourceInfo==null)return;
        double t=Math.Max(0,Math.Min(sourceInfo.Duration,x*sourceInfo.Duration/Math.Max(1,timeline.ActualWidth)));
        if(dragging==1)t=first=Math.Max(0,Math.Min(t,last-0.05));
        if(dragging==2)t=last=Math.Min(sourceInfo.Duration,Math.Max(t,first+0.05));
        player.Position=TimeSpan.FromSeconds(t);still.Visibility=Visibility.Collapsed;DrawTrim();
    }
    void DrawTrim(){
        if(sourceInfo==null)return;
        double k=timeline.ActualWidth/sourceInfo.Duration;
        timeline.Children.Clear();
        Action<double,double,Brush> rect=(x,width,fill)=>{
            var r=new System.Windows.Shapes.Rectangle{Width=Math.Max(0,width),Height=83,Fill=fill};
            Canvas.SetLeft(r,x);timeline.Children.Add(r);
        };
        rect(0,first*k,Color("#AD10111A"));rect(last*k,timeline.ActualWidth-last*k,Color("#AD10111A"));
        rect(first*k,(last-first)*k,Brush("Chip"));rect(first*k,7,Brush("Violet"));rect(last*k-7,7,Brush("Violet"));
        rect(player.Position.TotalSeconds*k,2,Brushes.Orange);
        trimLabel.Text=String.Format("In  {0:0.00} s       Out  {1:0.00} s       Length  {2:0.00} s       /  {3:0.00} s",first,last,last-first,sourceInfo.Duration);
    }
    void ExportVideo(){
        if(sourceInfo==null)return;
        try{
            int[] values=crop.Text.Split(',').Select(int.Parse).ToArray();
            if(values.Length!=4||values.Any(x=>x<0||x>8192)||values[0]+values[2]>=sourceInfo.Videos[0].Width||values[1]+values[3]>=sourceInfo.Videos[0].Height)throw new Exception("Enter four valid crop margins.");
            edit.Left=values[0];edit.Top=values[1];edit.Right=values[2];edit.Bottom=values[3];
            edit.Rotation=90*rotation.SelectedIndex;edit.Width=edit.Height=0;
            if(resize.Text.Trim()!=""){
                var dims=Regex.Split(resize.Text.Trim(),@"\s*[xX×]\s*").Select(int.Parse).ToArray();
                if(dims.Length!=2||dims.Any(n=>n<2||n>8192||n%2!=0))throw new Exception("Use even dimensions up to 8192.");
                edit.Width=dims[0];edit.Height=dims[1];
            }
            edit.Target=Studio.Number(size.Text);
            edit.Speed=new[]{.5,.75,1,1.25,1.5,2}[tempo.SelectedIndex];edit.Flip=mirror.IsChecked==true;
            edit.Vertical=portrait.IsChecked==true;if(edit.Vertical){edit.Width=1080;edit.Height=1920;}
            edit.Watermark=mark.Text.Trim();
            if(size.Text!="" && (edit.Target<=0||edit.Target>100000))throw new Exception("Enter a positive target size.");
            if(edit.Append.Count>0&&edit.Clips.Count>1)throw new Exception("A merge accepts one starting clip. Undo extra clips first.");
            if(!edit.Clips.Any())edit.Clips.Add(new Cut{Start=first,End=last});
            lib.Queue.Add(new Entry{Title=Path.GetFileName(sourceVideo)+"  ·  Edit",Local=true,Url=sourceVideo,Edit=edit,Duration=last-first,State="Waiting",
                Settings=new Options{Folder=opt.Folder,Private=Get<CheckBox>("Private").IsChecked==true}});
            Page("Converter");Save();Pump();
        }catch(Exception ex){editStatus.Text=ex.Message;editStatus.ToolTip=ex.Message;}
    }
}
}
