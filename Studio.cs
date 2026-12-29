using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Diagnostics;
using System.Collections.Generic;
using System.Globalization;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Media;
using System.ComponentModel;

namespace Drift {
public partial class Entry : INotifyPropertyChanged {
    public bool Combined;
    [ScriptIgnore] public int Fragments=3;
    [ScriptIgnore] public double Speed,Progress=-1,Remaining=-1;
    [ScriptIgnore] public string Detail,PlaylistPosition;
    [ScriptIgnore] public ImageSource Picture {get;set;}
    [ScriptIgnore] public string Heading {get {return !String.IsNullOrEmpty(CustomTitle)?CustomTitle:String.IsNullOrEmpty(Title)?Url:Title;}}
    [ScriptIgnore] public string Icon {get {return Settings.ThumbnailOnly?"\uEB9F":Settings.Audio?"\uE8D6":"\uE714";}}
    [ScriptIgnore] public string Status {get {
        var state=State=="Running"?(Detail??"Preparing…"):State=="Done"?(Count>1?Count+" files saved":"Completed"):
            State=="Paused" && !String.IsNullOrEmpty(Recovery)?Recovery:State=="Failed"?"Failed · "+Error:State=="Waiting" && Due>DateTime.UtcNow.Ticks?
            (Retry>0?"Retry ":"Scheduled ")+new DateTime(Due,DateTimeKind.Utc).ToLocalTime().ToString("g"):State;
        return (Settings.Private?"Private  ·  ":"")+(Priority>0?"High  ·  ":Priority<0?"Low  ·  ":"")+
            (Settings.ThumbnailOnly?"JPG":Settings.Format)+"  ·  "+(State=="Running" && !String.IsNullOrEmpty(PlaylistPosition)?PlaylistPosition+"  ·  ":"")+state;
    }}
    [ScriptIgnore] public string ActionIcon {get {return State=="Done"?"\uE838":State=="Failed"?"\uE72C":State=="Paused"?"\uE768":"\uE769";}}
    [ScriptIgnore] public string Hint {get {return State=="Done"?"Show in folder":State=="Failed"?"Retry":State=="Paused"?"Resume":"Pause";}}
    [ScriptIgnore] public bool Indeterminate {get {return Progress<0 && State=="Running";}}
    [ScriptIgnore] public double Percent {get {return Math.Max(0,Math.Min(100,Progress));}}
    [ScriptIgnore] public Visibility Running {get {return State=="Running"?Visibility.Visible:Visibility.Collapsed;}}
    public event PropertyChangedEventHandler PropertyChanged;
    public void Refresh() { if(PropertyChanged!=null) PropertyChanged(this,new PropertyChangedEventArgs("")); }
}
static partial class Engine {
    public static string Key(string url,bool playlist) {
        Uri u;
        if(!Uri.TryCreate(url,UriKind.Absolute,out u)||!url.StartsWith("http",StringComparison.OrdinalIgnoreCase)) return url;
        var host=u.Host.ToLowerInvariant();
        if(host=="youtu.be" || host=="youtube.com" || host.EndsWith(".youtube.com")) {
            if(playlist && YouTubeList(u)!="")return "list/"+YouTubeList(u);
            var id=Regex.Match(u.Query,@"[?&]v=([\w-]+)");
            if(!id.Success) id=Regex.Match(u.AbsolutePath,host=="youtu.be"?@"^/([\w-]+)":@"^/(?:shorts|embed|live)/([\w-]+)");
            if(id.Success) return "video/"+id.Groups[1].Value;
        }
        return u.GetLeftPart(UriPartial.Path)+"?"+String.Join("&",u.Query.TrimStart('?').Split('&').Where(q=>!Regex.IsMatch(q,@"^(utm_\w+|fbclid|gclid)=")));
    }
    public static string FolderPattern(Options o) {
        switch(o.Organize) {
            case "Category":return "%(categories.0|Other).42B/";
            case "Upload date":return "%(upload_date>%Y-%m-%d|Unknown)s/";
            case "Channel":return "%(uploader,channel|Unknown).50B/";
            case "Playlist":return "%(playlist_title,playlist|Singles).50B/";
            case "Format":return (o.ThumbnailOnly?"Thumbnails":o.Format)+"/";
            case "Year":return "%(upload_date>%Y|Unknown)s/";
            default:return "";
        }
    }
    public static string Advice(string message) {
        string m=(message??"").ToLowerInvariant();
        if(EmbedError(m))return "Vimeo needs the original page containing this player. Open that page in Downverse, then select the video from the results.";
        if(m.Contains("403")||m.Contains("sign in")||m.Contains("private")) return "Access was denied. Check that the source is publicly accessible.";
        if(m.Contains("unsupported url"))return "Paste the page in Downloads and choose Find videos. For a player that loads later, choose Scan in browser and press Play.";
        if(m.Contains("404")) return "Check the link and whether the item is still available.";
        if(m.Contains("format")||m.Contains("codec")||m.Contains("stream")) return "Try Best available or MKV. Clear specific tracks in Preview and check the source formats.";
        if(m.Contains("space")||m.Contains("permission")||m.Contains("denied")) return "Choose a writable destination with more free space.";
        if(m.Contains("network")||m.Contains("timeout")||m.Contains("connection")) return "Check your connection, then resume this job.";
        return "Review the source and output settings. Check for tool updates in Settings.";
    }
}
static partial class Studio {
    public static string Size(double bytes) {
        if(bytes<=0) return "—";
        string[] units={"B","KB","MB","GB","TB"};int i=0;
        while(bytes>=1024 && i<4) {bytes/=1024;i++;}
        return bytes.ToString("0.#")+" "+units[i];
    }
    public static double Number(object n) {double v;return double.TryParse(System.Convert.ToString(n,CultureInfo.InvariantCulture),NumberStyles.Float,CultureInfo.InvariantCulture,out v)&&!Double.IsNaN(v)&&!Double.IsInfinity(v)?v:0;}
    public static string Time(double sec) {return sec<=0?"—":TimeSpan.FromSeconds(Math.Min(8640000,sec)).ToString(sec>=86400?@"d\.hh\:mm\:ss":sec>=3600?@"hh\:mm\:ss":@"mm\:ss");}
    public static double Seconds(string time) {
        if(String.IsNullOrWhiteSpace(time)) return 0;
        if(!Regex.IsMatch(time,@"^\d{1,6}(:[0-5]?\d){0,2}(\.\d{1,3})?$")) throw new Exception("Use seconds or hh:mm:ss for clip times.");
        return time.Split(':').Aggregate(0.0,(n,v)=>n*60+Number(v));
    }
    public static string Work(Entry j) {
        if(!Regex.IsMatch(j.WorkId??"",@"^[0-9a-f]{32}$")) throw new Exception("Invalid task identifier");
        return Path.Combine(j.Settings.Folder,".drift-work",j.WorkId);
    }
    public static void Clean(Entry j) {
        try {
            var work=Work(j);
            if(!Directory.Exists(work)) return;
            if((File.GetAttributes(work)&FileAttributes.ReparsePoint)!=0 || (File.GetAttributes(Path.GetDirectoryName(work))&FileAttributes.ReparsePoint)!=0) return;
            Clear(work);
            try { Directory.Delete(Path.GetDirectoryName(work)); } catch(IOException){}
        } catch {}
    }
    static void Clear(string path) {
        foreach(var file in Directory.GetFiles(path)) File.Delete(file);
        foreach(var dir in Directory.GetDirectories(path)) if((File.GetAttributes(dir)&FileAttributes.ReparsePoint)==0) Clear(dir);
        Directory.Delete(path);
    }
    public static void Space(Entry j) {
        string root=Path.GetPathRoot(j.Settings.Folder);
        if(root.StartsWith(@"\\")) return;
        long free=new DriveInfo(root).AvailableFreeSpace;
        if(free<Math.Max(64L*1024*1024,j.Bytes)) throw new IOException("Low disk space. Only "+Size(free)+" available.");
    }
    public static string Capture(string exe,IEnumerable<string> args,Worker w,Action<string> line=null,int timeout=90000,Action<string> diagnostics=null,string directory=null) {
        using(var p=new Process()) {
            var output=new StringBuilder();var error=new StringBuilder();
            p.StartInfo=new ProcessStartInfo(exe,String.Join(" ",args.Select(Engine.Quote))){
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,
                StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
            if(directory!=null)p.StartInfo.WorkingDirectory=directory;
            p.OutputDataReceived+=(s,e)=>{ if(e.Data==null)return;if(line!=null)line(e.Data);else if(output.Length<32000000)output.AppendLine(e.Data); };
            p.ErrorDataReceived+=(s,e)=>{ if(diagnostics!=null&&e.Data!=null)diagnostics(e.Data);if(e.Data!=null && error.Length<10000)error.AppendLine(e.Data); };
            try {
                if(!w.Start(p)) throw new OperationCanceledException();
                p.BeginOutputReadLine();p.BeginErrorReadLine();
                if(!p.WaitForExit(timeout)){w.Stop();throw new Exception("Connection timeout. Please retry.");}
                p.WaitForExit();
                if(w.Stopped)throw new OperationCanceledException();
                if(p.ExitCode!=0)throw new Exception(error.Length==0?"Tool exited with code "+p.ExitCode:error.ToString().Trim());
                return output.ToString().Trim();
            } finally {w.Release();}
        }
    }
    public static string Probe(string source,Worker w) {
        return Capture(Engine.Probe,new[]{"-v","error","-protocol_whitelist","file,pipe","-show_format","-show_streams","-show_chapters","-of","json",source},w);
    }
    static string Extension(Options o,string input) {
        switch(o.Format) {
            case "Original":return o.Audio?"mka":Path.GetExtension(input).TrimStart('.');
            case "ALAC":return "m4a";
            case "Vorbis":return "ogg";
            default:return o.Format.ToLowerInvariant();
        }
    }
    static string NewName(string dir,string title,string ext) {
        Directory.CreateDirectory(dir);
        string file=Path.Combine(dir,title+"."+ext);
        for(int n=2;File.Exists(file);n++) file=Path.Combine(dir,title+" ("+n+")."+ext);
        return file;
    }
    static readonly object publishLock=new object();
    public static string Publish(string staged,Entry job) {
        string ready=Path.GetFullPath(Path.Combine(Work(job),"ready"))+"\\";
        string source=Path.GetFullPath(staged);
        if(!source.StartsWith(ready,StringComparison.OrdinalIgnoreCase))throw new IOException("Unexpected file location.");
        var destination=Path.Combine(job.Settings.Folder,source.Substring(ready.Length));
        Directory.CreateDirectory(Path.GetDirectoryName(destination));
        lock(publishLock){
            if(File.Exists(destination))destination=NewName(Path.GetDirectoryName(destination),Path.GetFileNameWithoutExtension(destination),Path.GetExtension(destination).TrimStart('.'));
            File.Move(source,destination);
        }
        return destination;
    }
    public static string Normalized(string source,Entry j,Worker w,Action<string> report) {
        string ext=Path.GetExtension(source).TrimStart('.');
        string temp=Path.Combine(Work(j),"volume."+ext);
        Directory.CreateDirectory(Work(j));
        Transcode(j,source,temp,w,report,true,0);
        File.Replace(temp,source,null);
        return source;
    }
    public static string Convert(Entry j,Worker w,Action<string> report) {
        var o=j.Settings;
        if(j.Edit!=null)return ExportEdit(j,w,report);
        if(!File.Exists(j.Url)) return "Source file missing. Add the file again.";
        string dir=o.Folder;
        if(o.Organize=="Format")dir=Path.Combine(dir,o.Format);
        if(o.Organize=="Year")dir=Path.Combine(dir,File.GetLastWriteTime(j.Url).Year.ToString());
        string title=Path.GetFileNameWithoutExtension(j.Url);
        string ext=Extension(o,j.Url);
        var meta=Media.Parse(Probe(j.Url,w),true);
        var segments=o.Split?meta.Chapters:new List<Chapter>{new Chapter{Start=Seconds(o.Start),End=Seconds(o.End)}};
        if(segments.Count==0) return "No chapters in this file. Turn off chapter splitting.";
        Directory.CreateDirectory(Work(j));
        int num=0;
        foreach(var seg in segments) {
            if(w.Stopped)throw new OperationCanceledException();
            if(meta.Duration>0 && seg.Start>=meta.Duration)return "The clip begins after the end of the file.";
            string name=title+" ("+o.Format+")"+(o.Split?" - "+(++num).ToString("000"):"");
            string temp=Path.Combine(Work(j),"convert."+ext);
            Transcode(j,j.Url,temp,w,report,false,meta.Duration,seg.Start,seg.End);
            Release.Verify(temp,w);
            string path=NewName(dir,name,ext);
            File.Move(temp,path);
            report("FILE|"+new JavaScriptSerializer().Serialize(path));
        }
        Clean(j);
        return null;
    }
    static void Transcode(Entry j,string source,string output,Worker w,Action<string> report,bool levelOnly,double duration,double start=0,double end=0) {
        var o=j.Settings;
        bool web=Path.GetExtension(output).Equals(".webm",StringComparison.OrdinalIgnoreCase);
        var args=new List<string>{"-hide_banner","-nostdin","-loglevel","error","-progress","pipe:1","-y","-protocol_whitelist","file,pipe"};
        if(start>0) args.AddRange(new[]{"-ss",start.ToString(CultureInfo.InvariantCulture)});
        args.AddRange(new[]{"-i",source});
        if(end>0) args.AddRange(new[]{"-t",(end-start).ToString(CultureInfo.InvariantCulture)});
        if(o.Metadata) args.AddRange(new[]{"-map_metadata","0"});else args.AddRange(new[]{"-map_metadata","-1","-map_chapters","-1"});
        if(o.Split)args.AddRange(new[]{"-map_chapters","-1"});
        if(j.Local&&o.TagTitle!="")args.AddRange(new[]{"-metadata","title="+o.TagTitle});
        if(j.Local&&o.Artist!="")args.AddRange(new[]{"-metadata","artist="+o.Artist});
        bool copyVideo=levelOnly || o.VideoType=="Original";
        if(!o.Audio) {
            args.AddRange(new[]{"-map","0:V:0"});
            var filters=new List<string>();
            if(!copyVideo && o.ToneMap)filters.Add("zscale=t=linear:npl=100,format=gbrpf32le,zscale=p=bt709,tonemap=hable:desat=0,zscale=t=bt709:m=bt709:r=tv,format=yuv420p");
            if(!copyVideo && o.Resolution!="Best available")filters.Add("scale=-2:trunc(min(ih\\,"+o.Resolution.Split('p')[0]+")/2)*2");
            if(filters.Count>0)args.AddRange(new[]{"-vf",String.Join(",",filters)});
        }
        if(o.AudioIds!="" && j.Local) foreach(var n in o.AudioIds.Split('+'))args.AddRange(new[]{"-map","0:"+n});
        else args.AddRange(new[]{"-map",levelOnly?"0:a":o.Audio?"0:a:0":"0:a:0?"});
        string codec=web?"libopus":"aac";
        if(o.Audio) {
            switch(o.Format) {
                case "MP3":codec="libmp3lame";break;case "ALAC":codec="alac";break;case "WAV":codec="pcm_s16le";break;
                case "FLAC":codec="flac";break;case "Opus":codec="libopus";break;case "Vorbis":codec="libvorbis";break;
                case "Original":codec=o.Normalize||o.Denoise||o.TrimSilence?"flac":"copy";break;
            }
        } else if(o.VideoType=="Original" && !o.Normalize&&!o.Denoise)codec="copy";
        args.AddRange(new[]{"-c:a",codec});
        var af=new List<string>();
        if(j.Local&&o.Denoise)af.Add("afftdn=nf=-25");
        if(j.Local&&o.Audio&&o.TrimSilence)af.Add("silenceremove=start_periods=1:start_threshold=-45dB:stop_periods=-1:stop_duration=0.5:stop_threshold=-45dB:stop_silence=0.15");
        if(o.Normalize)af.Add("loudnorm=I=-16:TP=-1.5:LRA=11,aeval=exprs='if(isnan(val(ch))+isinf(val(ch)),0,val(ch))':channel_layout=same");
        if(af.Count>0)args.AddRange(new[]{"-af",String.Join(",",af),"-ar","48000"});
        if(codec!="copy" && (!o.Audio || Engine.Lossy(o.Format))) args.AddRange(new[]{"-b:a",o.Audio && o.Rate!="Best available"?o.Rate.Split(' ')[0]+"k":codec=="libmp3lame"?"320k":"192k"});
        string[] encoders=o.Audio?new[]{""}:copyVideo?new[]{"copy"}:web?new[]{"libvpx-vp9"}:
            Encoders(o);
        foreach(string enc in encoders) {
            if(w.Stopped) throw new OperationCanceledException();
            var run=new List<string>(args);
            if(enc!="") run.AddRange(new[]{"-c:v",enc});
            if(enc=="libx264") run.AddRange(new[]{"-preset","veryfast","-crf","20"});
            if(enc=="libx265")run.AddRange(new[]{"-preset","fast","-crf","24","-tag:v","hvc1"});
            if(enc=="libsvtav1")run.AddRange(new[]{"-preset","9","-crf","30"});
            if(enc=="libvpx-vp9")run.AddRange(new[]{"-row-mt","1","-cpu-used","4"});
            run.Add(output);
            report("LOG|Encoding "+(enc==""?codec:enc));
            try {
                double total=(end>0?end:duration)-start;
                Capture(Engine.FF,run,w,line=>{
                    if(line.StartsWith("out_time_us=") && total>0)
                        report("ENC|"+Math.Min(100,Number(line.Substring(12))/10000/total).ToString("0.0",CultureInfo.InvariantCulture));
                },-1);
                return;
            } catch(Exception ex) {
                if(w.Stopped || enc==encoders.Last())throw;
                report("LOG|"+enc+" unavailable. "+ex.Message);
            }
        }
    }
}
}
