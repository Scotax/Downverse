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

static partial class Studio {
    internal static string[] Encoders(Options o){
        string prefix=o.Codec=="HEVC"?"hevc":o.Codec=="AV1"?"av1":"h264";
        string soft=prefix=="hevc"?"libx265":prefix=="av1"?"libsvtav1":"libx264";
        if(o.Encoder=="CPU")return new[]{soft};
        string[] hw={"nvenc","qsv","amf"};
        return hw.Where(s=>o.Encoder=="Auto"||o.Encoder=="h264_"+s).Select(s=>prefix+"_"+s).Concat(new[]{soft}).ToArray();
    }
    internal static List<Tuple<double,string>> Markers(string path,Worker w){
        var list=new List<Tuple<double,string>>();
        Capture(Engine.FF,new[]{"-nostdin","-hide_banner","-protocol_whitelist","file,pipe","-i",path,"-vf","scale=320:-2,scdet=threshold=12","-af","silencedetect=noise=-40dB:d=0.6","-f","null","-"},w,null,-1,line=>{
            var match=Regex.Match(line,@"(silence_start: |silence_end: |lavfi.scd.time: )([\d.]+)");
            if(match.Success&&list.Count<5000)list.Add(Tuple.Create(Number(match.Groups[2].Value),line.Contains("scd.")?"Scene":line.Contains("silence_end")?"Speech resumes":"Silence"));
        });
        return list.OrderBy(t=>t.Item1).ToList();
    }
    internal static string Still(string path,string folder,double pos,double end,string kind,Worker w,double rate=0){
        string ext=kind=="GIF"?"gif":"png";
        Directory.CreateDirectory(folder);
        var dest=NewName(folder,Path.GetFileNameWithoutExtension(path)+" - "+kind+" "+F(pos),ext);
        var args=new List<string>{"-v","error","-nostdin","-n","-ss",F(pos),"-protocol_whitelist","file,pipe","-i",path,"-an"};
        if(kind=="GIF")args.AddRange(new[]{"-t",F(end-pos),"-vf","fps=12,scale=min(640\\,iw):-2:flags=lanczos,split[x][y];[x]palettegen[p];[y][p]paletteuse"});
        else{
            if(kind=="Thumbnail")args.AddRange(new[]{"-vf","thumbnail=60"});
            args.AddRange(new[]{"-frames:v","1"});
        }
        args.Add(dest);Capture(Engine.FF,args,w,null,-1);
        Release.Verify(dest,w);return dest;
    }
    internal static string Sample(string path,string dir,double pos,double length,double target,Worker w){
        Directory.CreateDirectory(dir);
        var temp=Path.Combine(dir,"comparison.mp4");
        var args=new List<string>{"-v","error","-nostdin","-n","-ss",F(pos),"-protocol_whitelist","file,pipe","-i",path,"-t",F(Math.Min(length,4)),"-c:v","libx264","-preset","veryfast","-c:a","aac","-b:a","128k"};
        if(target>0)args.AddRange(new[]{"-b:v",Math.Max(60,(int)(target*8192*.97/length)-128)+"k"});else args.AddRange(new[]{"-crf","19"});
        args.Add(temp);Capture(Engine.FF,args,w,null,-1);return temp;
    }
}
partial class App {
    ComboBox tempo;
    TextBox mark;
    CheckBox mirror,portrait;
    void EditorTools(Dialog d){
        tempo=d.List("Playback speed on export",new[]{"0.5×","0.75×","1×","1.25×","1.5×","2×"},"1×");
        mirror=d.Check("Flip horizontally",false);
        portrait=d.Check("Vertical crop · 1080 × 1920",false);
        mark=d.Field("Text watermark","");mark.MaxLength=80;
        d.Button("Previous frame",()=>StepFrame(-1));d.Button("Next frame",()=>StepFrame(1));
        d.Button("Split at playhead",()=>{
            if(sourceInfo==null)return;
            var pos=player.Position.TotalSeconds;
            if(pos<=first||pos>=last){editStatus.Text="Seek inside the selected range first.";return;}
            edit.Clips.Add(new Cut{Start=first,End=pos});edit.Clips.Add(new Cut{Start=pos,End=last});UpdateClips();
        });
        d.Button("Save current frame",()=>SaveStill("Frame"));
        d.Button("Suggest thumbnail",()=>SaveStill("Thumbnail"));
        d.Button("Export selection as GIF",()=>SaveStill("GIF"));
        d.Button("Compare compression",Compare);
        d.Button("Find chapters and silence",FindChapters);
        d.Note("Frame, GIF and comparison use the source selection before visual edits. Comparison encodes up to four seconds using your target size.");
    }
    void StepFrame(int direction){
        if(sourceInfo==null)return;
        player.Pause();playing=false;
        var fps=sourceInfo.Videos[0].Fps;
        var time=Math.Min(sourceInfo.Duration-.001,Math.Max(0,player.Position.TotalSeconds+direction/(fps>0?fps:30)));
        player.Position=TimeSpan.FromSeconds(Math.Max(time,0));still.Visibility=Visibility.Collapsed;
        editStatus.Text="Playhead   "+time.ToString("0.000")+" s";DrawTrim();
    }
    async void SaveStill(string kind){
        if(sourceInfo==null)return;
        var from=kind=="Frame"?player.Position.TotalSeconds:first;var to=last;
        string path=sourceVideo,folder=opt.Folder;
        int gen=editorGeneration;
        editStatus.Text="Saving "+kind+"…";
        try{
            var file=await Task.Run(()=>Studio.Still(path,folder,from,to,kind,new Worker()));
            if(gen==editorGeneration){editStatus.Text="Saved "+Path.GetFileName(file);OpenFolder(folder,file);}
        }catch(Exception ex){if(gen==editorGeneration)editStatus.Text=ex.Message;}
    }
    async void Compare(){
        if(sourceInfo==null)return;
        string path=sourceVideo,dir=Path.Combine(Path.GetTempPath(),"Downverse-"+Guid.NewGuid().ToString("N"));
        int gen=editorGeneration;double target=Studio.Number(size.Text),from=first,length=last-first;
        editStatus.Text="Encoding a short sample…";
        try{
            var f=await Task.Run(()=>Studio.Sample(path,dir,from,length,target,new Worker()));
            if(gen!=editorGeneration)return;
            var sample=await Task.Run(()=>Studio.Still(path,dir,from,0,"Source",new Worker()));
            var before=Studio.PreviewImage(sample,false);var after=Studio.PreviewImage(f,false);
            var d=new Dialog(window,"Compression preview","Close");
            d.box.Width=Math.Min(980,SystemParameters.WorkArea.Width);
            var pair=new System.Windows.Controls.Primitives.UniformGrid{Rows=1};d.content.Children.Add(pair);
            foreach(var image in new[]{before,after})pair.Children.Add(new Image{Source=image,MaxHeight=340,Margin=new Thickness(4)});
            d.Note("Original on the left    ·    Encoded on the right    ·    Sample "+Studio.Size(new FileInfo(f).Length));
            editStatus.Text=Path.GetFileName(path);d.box.ShowDialog();
        }catch(Exception ex){editStatus.Text=ex.Message;}
        finally{try{foreach(var file in Directory.GetFiles(dir))File.Delete(file);Directory.Delete(dir);}catch{}}
    }
    async void FindChapters(){
        if(sourceInfo==null)return;
        int gen=editorGeneration;string path=sourceVideo;var w=new Worker();
        editStatus.Text="Looking for scene changes and pauses…";
        try{
            var markers=await Task.Run(()=>Studio.Markers(path,w));
            if(gen!=editorGeneration)return;
            foreach(var cue in subtitles){
                int idx=markers.FindIndex(x=>x.Item2!="Silence"&&Math.Abs(x.Item1-cue.Item1)<1.0);
                if(idx>=0)markers[idx]=Tuple.Create(markers[idx].Item1,markers[idx].Item2+" · "+cue.Item3.Replace("\n"," "));
            }
            editStatus.Text=markers.Count+" markers";
            var d=new Dialog(window,"Suggested chapters","Close");
            d.Note("Select a marker to seek. Suggestions use scene cuts and changes in audio level.");
            d.Button("Save markers as text",()=>{
                var pick=new SaveFileDialog{FileName="chapters.txt",Filter="Chapter list|*.txt"};
                if(pick.ShowDialog(d.box)==true)try{File.WriteAllLines(pick.FileName,markers.Select(t=>TimeSpan.FromSeconds(t.Item1).ToString(@"hh\:mm\:ss")+" "+t.Item2));}catch(Exception ex){d.warning.Text=ex.Message;}
            });
            foreach(var m in markers.Take(200))d.Button(m.Item1.ToString("0.00")+" s     "+m.Item2,()=>{
                player.Pause();playing=false;player.Position=TimeSpan.FromSeconds(m.Item1);still.Visibility=Visibility.Collapsed;DrawTrim();d.box.Close();
            });
            if(!markers.Any())d.Note("No clear cuts or pauses detected.");
            d.box.ShowDialog();
        }catch(Exception ex){if(gen==editorGeneration)editStatus.Text=ex.Message;}
    }
    void ProOptions(){
        var d=new Dialog(window,"Encoding & metadata","Apply");
        var video=d.List("Video codec for MP4 and MKV",new[]{"H.264","HEVC","AV1"},opt.Codec);
        d.Note("Auto tries GPU encoders before CPU. WebM always uses VP9. Original keeps the video stream.");
        var hdr=d.Check("Tone map HDR to SDR on encode",opt.ToneMap);
        var noise=d.Check("Reduce background noise",opt.Denoise);
        var silence=d.Check("Trim silence from audio exports",opt.TrimSilence);
        var title=d.Field("Title tag",opt.TagTitle);var artist=d.Field("Artist tag",opt.Artist);
        d.Note("Tags apply to the whole batch. Use Preview to choose audio streams. Save your settings as a preset to reuse them.");
        var label=Note("");d.content.Children.Add(label);
        var bench=d.Button("Benchmark available encoders",()=>{});
        bench.Click+=async(s,e)=>{
            bench.IsEnabled=false;string best="";long elapsed=long.MaxValue;
            var settings=opt.Copy();settings.Encoder="Auto";settings.Codec=(string)video.SelectedItem;
            foreach(string codec in Studio.Encoders(settings)){
                if(!d.box.IsVisible)break;
                label.Text="Testing "+codec;
                var sw=Stopwatch.StartNew();
                try{
                    await Task.Run(()=>Studio.Capture(Engine.FF,new[]{"-v","error","-nostdin","-f","lavfi","-i","testsrc2=size=1280x720:rate=30","-frames:v","45","-c:v",codec,"-f","null","-"},new Worker(),null,30000));
                    var t=sw.ElapsedMilliseconds;d.Note(codec+"   ·   "+t+" ms");
                    if(t<elapsed){elapsed=t;best=codec;}
                }catch{d.Note(codec+"   ·   Unavailable");}
            }
            label.Text=best==""?"No encoder available":"Fastest sample   ·   "+best;bench.IsEnabled=true;
        };
        d.apply.Click+=(s,e)=>{
            opt.Codec=(string)video.SelectedItem;opt.ToneMap=hdr.IsChecked==true;opt.Denoise=noise.IsChecked==true;opt.TrimSilence=silence.IsChecked==true;
            opt.TagTitle=title.Text.Trim();opt.Artist=artist.Text.Trim();Save();d.box.Close();
        };d.box.ShowDialog();
    }
}

}
