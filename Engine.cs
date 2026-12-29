using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Diagnostics;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace Drift {
public class Options {
    public string Start="", End="", Track="", VideoId="", AudioIds="", Organize="Flat", Naming="Title first", Encoder="Auto";
    public string Codec="H.264",TagTitle="",Artist="",Extras="";
    public bool ToneMap,Denoise,TrimSilence;
    public bool Split, Normalize, ThumbnailOnly, Private;
    public bool Audio, Playlist, Subs, AutoSubs, Cover, Metadata = true;
    public string VideoType = "MP4", AudioType = "MP3", Resolution = "Best available", Rate = "Best available";
    public string Folder = DefaultFolder(), Languages = "en", Range = "", Limit = "";
    public string Format { get { return Audio ? AudioType : VideoType; } }
    public string Quality { get { return Audio ? Rate : Resolution; } }
    public Options Copy() { return (Options)MemberwiseClone(); }
    static string DefaultFolder() {
        string dir = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders",
            "{374DE290-123F-4565-9164-39C4925E467B}", null) as string;
        if (String.IsNullOrEmpty(dir)) dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        return Path.Combine(dir, Directory.Exists(Path.Combine(dir,"Drift"))?"Drift":Directory.Exists(Path.Combine(dir,"DownDock"))?"DownDock":"Downverse");
    }
}
public partial class Entry {
    public bool Local;
    [ScriptIgnore] public string Limit;
    public int Priority, Retry;
    public long Due, Bytes;
    public string WorkId=Guid.NewGuid().ToString("N");
    public string Url, Title, File, Error, State;
    public string EmbeddingPage="",CustomTitle="";
    public int Count;
    public Options Settings;
}
public partial class Library {
    public Options Defaults = new Options();
    public int Workers = 3;
    public bool Fast=true,Lean,CheckApp;
    public string Theme="System", Accent="Iris";
    public bool Adaptive=true, Notify=true, AutoUpdate=false;
    // A new preference also gives profiles with the old Tray=true default a taskbar button.
    public bool KeepOnTaskbar=true;
    public Dictionary<string,Options> Presets=new Dictionary<string,Options>();
    public string Serialize() {
        var copy=(Library)MemberwiseClone();
        copy.Queue=Queue.Where(j=>!j.Settings.Private).ToList();
        copy.History=History.Where(j=>!j.Settings.Private).ToList();
        return Json().Serialize(copy);
    }
    public List<Entry> Queue = new List<Entry>(), History = new List<Entry>();
    static readonly string Location = Path.Combine(Release.Data,"downverse-library.json");
    static JavaScriptSerializer Json() { return new JavaScriptSerializer { MaxJsonLength = 33554432 }; }
    public static Library Load() {
        if (!File.Exists(Location)) {
            string prior=Path.Combine(Release.Data,"library.json");
            if(!File.Exists(prior))return new Library();
            // Snapshot preferences and history once. Never replay old work on upgrade.
            Library migrated;
            try{migrated=Restore(File.ReadAllText(prior));}
            catch{migrated=Restore(File.ReadAllText(prior+".bak"));}
            migrated.Queue.Clear();
            foreach(var rule in migrated.Rules)rule.Enabled=false;
            return migrated;
        }
        try{return Restore(File.ReadAllText(Location));}catch{var previous=Restore(File.ReadAllText(Location+".bak"));previous.Recovered=true;return previous;}
    }
    internal static Library Restore(string json) {
        var lib = Json().Deserialize<Library>(json);
        if (lib == null || lib.Defaults == null || lib.History == null || lib.Queue == null) throw new InvalidDataException();
        foreach(var item in lib.Queue.Concat(lib.History)){
            if(item.Settings==null||String.IsNullOrWhiteSpace(item.Url))throw new InvalidDataException();
            if(item.Outputs==null)item.Outputs=new List<string>();
            if(item.Outputs.Count==0 && !String.IsNullOrEmpty(item.File))item.Outputs.Add(item.File);
            if(item.State=="Running" || item.State=="Waiting" && item.Due<=DateTime.UtcNow.Ticks){
                item.Recovery="Interrupted · "+item.Outputs.Count+" saved · resume when ready";item.State=lib.AutoResume?"Waiting":"Paused";
            }
        }
        return lib;
    }
    public void Save() {
        Directory.CreateDirectory(Path.GetDirectoryName(Location));
        File.WriteAllText(Location + ".tmp", Serialize());
        if (File.Exists(Location)) File.Replace(Location + ".tmp", Location, Recovered?null:Location+".bak");
        else File.Move(Location + ".tmp", Location);
    }
}

static partial class Engine {
    static Engine() {}
    public static readonly string[] Video = {"MP4","MKV","WebM","Original"};
    public static readonly string[] Audio = {"MP3","M4A","Opus","FLAC","WAV","AAC","Vorbis","ALAC","Original"};
    public static readonly string[] Resolutions = {"Best available","2160p (4K)","1440p","1080p","720p","480p","360p","240p","144p"};
    public static readonly string[] Rates = {"Best available","320 kbps","256 kbps","192 kbps","160 kbps","128 kbps","96 kbps","64 kbps"};
    public static readonly string Yt = Find("yt-dlp.exe"), FF = Find("ffmpeg.exe"), Probe = Find("ffprobe.exe");
    public static readonly string Deno = Find("deno.exe"), Node = Find("node.exe");
    public static string Missing { get {
        return String.Join(", ", new [] { Yt==null?"yt-dlp.exe":null, FF==null?"ffmpeg.exe":null, Probe==null?"ffprobe.exe":null }.Where(x=>x!=null));
    } }
    static string Find(string name) {
        var dirs = new List<string>{SystemTools.DirectoryFor(name), AppDomain.CurrentDomain.BaseDirectory, @"C:\ytdlp"};
        dirs.AddRange((Environment.GetEnvironmentVariable("PATH")??"").Split(';'));
        dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".deno", "bin"));
        if(name=="node.exe") {
            // Also recognize the local desktop runtime when launched from Explorer.
            try { dirs.AddRange(Directory.GetDirectories(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"WindowsApps"), "OpenAI.CodexPrimaryRuntime.*").OrderByDescending(s=>s).Select(s=>Path.Combine(s,"dependencies","node","bin"))); } catch {}
        }
        foreach(string d in dirs) {
            try {
                if(String.IsNullOrEmpty(d)) continue; string dir = d.Trim().Trim('"');
                if (!Path.IsPathRooted(dir)) continue;
                string p = Path.Combine(dir,name);
                if(File.Exists(p)) return p;
            } catch(ArgumentException) {}
        }
        return null;
    }

    // Recognize playlist links without waiting for a network preview. Ordinary
    // videos and channel pages retain their single-item behavior in mixed batches.
    static string YouTubeList(Uri uri) {
        string host=uri.Host.TrimEnd('.').ToLowerInvariant();
        if(host!="youtu.be" && host!="youtube.com" && !host.EndsWith(".youtube.com")
            && host!="youtube-nocookie.com" && !host.EndsWith(".youtube-nocookie.com"))return "";
        var match=Regex.Match(uri.Query,@"(?:^\?|&)list=([a-zA-Z0-9_-]+)(?:&|$)");
        return match.Groups[1].Value;
    }
    public static bool IsPlaylistLink(string source) {
        Uri uri;
        if(!Uri.TryCreate(source,UriKind.Absolute,out uri) || (uri.Scheme!="http" && uri.Scheme!="https"))return false;
        return YouTubeList(uri)!="" || Regex.IsMatch(uri.AbsolutePath,@"(?i)/(?:playlist(?:\.[a-z0-9]+)?(?:/|$)|(?:playlists|sets)/[^/]+)")
            || Regex.IsMatch(uri.Query,@"(?i)[?&]playlist(?:_id)?=[^&]+");
    }
    public static string SourceUrl(string source,bool playlist) {
        if(!playlist)return source;
        string list=YouTubeList(new Uri(source));
        // Always start at the beginning, even if a shared watch link points into the middle.
        return list==""?source:"https://www.youtube.com/playlist?list="+list;
    }
    public static List<string> Parse(string input, out int bad, out int repeats,bool playlist=false,bool detect=false) {
        var list = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        bad = repeats = 0;
        foreach (string line in Regex.Split(input.Trim(), @"\r?\n")) {
            if(line.TrimStart().StartsWith("#")) continue;
            string candidate=line.Trim();
            if(LinkSpec.LooksLike(candidate)){
                var command=LinkSpec.Read(candidate);
                if(command==null){bad++;continue;}
                candidate=command.Url;
            }
            if(Regex.IsMatch(candidate,@"(?i)^<(?:iframe|video|audio|source|embed)\b")){
                candidate=Regex.Replace(candidate,@"(?i)\b(?:data-)?src\s*=\s*'([^']+)'","src=\"$1\"");
                candidate=Regex.Replace(candidate,@"(?i)\b(?:data-)?src\s*=\s*""//","src=\"https://");
            }
            if(candidate.StartsWith("//"))candidate="https:"+candidate;
            else if(Regex.IsMatch(candidate,@"(?i)^(?:[\p{L}\d-]+\.)+[\p{L}]{2,63}(?::\d{1,5})?(?:[/?#][^\s]*)?$"))candidate="https://"+candidate;
            var found=Regex.Matches(candidate,@"https?://[^\s<>""\u201c\u201d]+",RegexOptions.IgnoreCase);
            if(found.Count==0 && line.Trim().Length>0) bad++;
            foreach(Match match in found) {
                string token=match.Value.Replace("&amp;","&").TrimEnd(',',';');
                if(token.EndsWith(")") && !token.Contains("(")) token=token.TrimEnd(')');
                if(token.Length==0) continue;
                Uri url;
                if(token.Length>16000 || token.Contains("\"") || !Uri.TryCreate(token,UriKind.Absolute,out url)
                    || (url.Scheme!="http" && url.Scheme!="https") || url.Host.Length==0 || url.UserInfo.Length>0) bad++;
                else if(!seen.Add(Key(token,playlist || (detect && IsPlaylistLink(token))))) repeats++;
                else list.Add(token);
            }
        }
        return list;
    }

    // Windows argv quoting. Do not route links or paths through a command interpreter.
    public static string Quote(string s) {
        var b = new StringBuilder("\"");
        int n = 0;
        foreach(char c in s) {
            if(c=='\\') { n++; continue; }
            b.Append('\\', c=='"' ? n*2+1 : n);
            b.Append(c); n=0;
        }
        return b.Append('\\', n*2).Append('"').ToString();
    }
    // Carry the actual containing page through both extraction passes. Never include
    // login queries or fragments, or expose a different site's path to a media host.
    internal static string ParentPage(string page,string url){
        Uri parent,media;
        if(String.IsNullOrWhiteSpace(page)||page.Any(Char.IsControl)||!Uri.TryCreate(page,UriKind.Absolute,out parent)||
           !Detect.Web(parent)||!Uri.TryCreate(url,UriKind.Absolute,out media)||!Detect.Web(media))return "";
        if(parent.GetLeftPart(UriPartial.Path)==media.GetLeftPart(UriPartial.Path)||
           (parent.Scheme=="https"&&media.Scheme=="http"))return "";
        return parent.GetLeftPart(UriPartial.Path);
    }
    internal static void AddParent(List<string> args,string page,string url){
        var clean=ParentPage(page,url);
        if(clean=="")return;
        var parent=new Uri(clean);
        if(parent.GetLeftPart(UriPartial.Authority)!=new Uri(url).GetLeftPart(UriPartial.Authority))
            clean=parent.GetLeftPart(UriPartial.Authority)+"/";
        args.AddRange(new[]{"--referer",clean});
    }
    internal static string CleanTitle(string text){
        var title=Regex.Replace((text??"").Trim(),@"[\x00-\x1F<>:""/\\|?*\u202A-\u202E\u2066-\u2069]+"," - ");
        title=Regex.Replace(title,@"\s+"," ").Trim(' ','.','-');
        if(title.Length>96)title=title.Substring(0,96).TrimEnd(' ','.');
        if(title.Length>0&&Char.IsHighSurrogate(title[title.Length-1]))title=title.Substring(0,title.Length-1);
        if(Regex.IsMatch(title,@"(?i)^(?:CON|AUX|PRN|NUL|COM[1-9]|LPT[1-9])(?:\.|$)"))title="_"+title;
        return title;
    }
    internal static bool EmbedError(string message){
        return Regex.IsMatch(message??"","(?i)embed.only|embedding URL|page that embeds");
    }
    public static string Arguments(Entry job) {
        var o = job.Settings;
        // Keep intermediate files separate when the source is saved in several formats.
        string suffix = o.Audio ? "Audio " + o.Format : o.Format;
        if (o.Quality!="Best available" && (!o.Audio || Lossy(o.Format))) suffix += " "+o.Quality.Split(' ')[0]+(o.Audio?"k":"");
        if(o.Normalize) suffix+=" level";
        if(o.Start!="" || o.End!="") suffix+=" "+o.Start.Replace(":","-")+"_"+o.End.Replace(":","-");
        if(o.Track!="") suffix+=" "+o.Track;
        if(o.VideoId!="" || o.AudioIds!="") suffix+=" "+o.VideoId+"-"+o.AudioIds;
        string path=FolderPattern(o);
        string prefix=o.Naming=="Channel first"?"%(uploader,channel|Unknown).36B - ":o.Naming=="Date first"?"%(upload_date|No date)s - ":"";
        string custom=CleanTitle(job.CustomTitle);
        string filename=custom==""?prefix+"%(title).105B [%(id).40B] ("+suffix+")":"%(title).150B";
        var args = new List<string> {
            "--ignore-config","--no-plugin-dirs","--encoding","utf-8","--no-color","--newline","--no-simulate",
            "--progress","--progress-delta","0.4","--windows-filenames","--continue","--no-overwrites",
            "--socket-timeout","20","--retries","4","--fragment-retries","4","-N",job.Fragments.ToString(),"--no-cache-dir",
            "--ffmpeg-location",Path.GetDirectoryName(FF),
            "--print","before_dl:DURATION|%(duration)s","--print","before_dl:CHANNEL|%(channel,uploader|)j","--print","before_dl:TITLE|%(title)j","--print","before_dl:THUMB|%(thumbnail)j",
            "--print","after_move:FILE|%(filepath)j",
            "--progress-template","download:PROG|%(progress._percent_str)s|%(progress._speed_str)s|%(progress._eta_str)s|%(progress.total_bytes,progress.total_bytes_estimate)s|%(progress.speed)s|%(progress.eta)s|%(progress.downloaded_bytes)s",
            "--progress-template","postprocess:POST|%(progress.status)s",
            o.Playlist?"--yes-playlist":"--no-playlist",
            "-P", Path.Combine(Studio.Work(job),"ready").Replace("%","%%"),
            "-P","temp:"+Studio.Work(job).Replace("%","%%"),
            "-o", path+(o.Playlist ? "%(playlist_index&{} - |)s" : "") + filename+".%(ext)s"
        };
        AddParent(args,job.EmbeddingPage,job.Url);
        if(custom!="")args.AddRange(new[]{"--replace-in-metadata","title",@"(?s)\A.*\Z",custom+(o.Playlist?@" - \g<0>":"")});
        if(Deno!=null) args.AddRange(new[]{"--js-runtimes","deno:"+Deno});
        else if(Node!=null) args.AddRange(new[]{"--js-runtimes","node:"+Node});
        if(!o.Playlist) args.AddRange(new[]{"-I","1"});
        else if(!String.IsNullOrEmpty(o.Range)) args.AddRange(new[]{"-I",o.Range});
        if(!String.IsNullOrEmpty(job.Limit??o.Limit)) args.AddRange(new[]{"--limit-rate",(job.Limit??o.Limit)+"M"});
        if(o.Playlist)args.AddRange(new[]{"--no-abort-on-error","--download-archive",Path.Combine(Studio.Work(job),"succeeded.txt"),
            "--print","before_dl:ITEM|%(playlist_index)s|%(playlist_count,n_entries)s"});
        if(o.Cover || o.ThumbnailOnly) args.Add("--write-thumbnail");
        if(o.ThumbnailOnly) {
            args.AddRange(new[]{"--skip-download","--convert-thumbnails","jpg","--",SourceUrl(job.Url,o.Playlist)});
            return String.Join(" ",args.Select(Quote));
        }
        if(o.Split) args.AddRange(new[]{"--split-chapters","-o","chapter:"+path+"%(title).60B [%(id).30B] ("+suffix+") - %(section_number)03d %(section_title).40B.%(ext)s"});
        if(o.Start!="" || o.End!="") args.AddRange(new[]{"--download-sections","*"+(o.Start==""?"0":o.Start)+"-"+(o.End==""?"inf":o.End),"--force-keyframes-at-cuts"});
        if(o.Metadata) args.Add("--embed-metadata");
        if(o.Subs) {
            args.AddRange(new[]{"--write-subs","--sub-langs",o.Languages,"--convert-subs","srt"});
            if(o.AutoSubs) args.Add("--write-auto-subs");
        }
        string type = o.Format.ToLowerInvariant();
        string ba=o.Track==""?"ba":"ba[language^="+o.Track+"]";
        string aud=o.AudioIds!=""?o.AudioIds:ba;
        if(o.Audio) {
            args.AddRange(new[]{"-f",o.AudioIds!=""?o.AudioIds:(o.Track!=""?ba+"/b[language^="+o.Track+"]":"ba/b"),"-x","--audio-format",type=="original"?"best":type});
            if(Lossy(type)) args.AddRange(new[]{"--audio-quality",o.Rate=="Best available"?"0":o.Rate.Split(' ')[0]+"K"});
        } else {
            string cap = o.Resolution=="Best available" ? "" : "[height<=?"+o.Resolution.Split('p')[0]+"]";
            string selector = "bv"+cap+"+"+aud+"/b"+cap+"/bv"+cap;
            if(o.Track!="" || o.AudioIds!="") selector="bv"+cap+"+"+aud+(o.Track!=""?"/b"+cap+"[language^="+o.Track+"]":"");
            if(o.VideoId!="") selector=o.VideoId+(job.Combined && o.AudioIds==""?"":"+"+aud+(o.AudioIds==""?"/"+o.VideoId:""));
            if(o.AudioIds.Contains("+") || (job.Combined && o.AudioIds!="")) args.Add("--audio-multistreams");
            args.AddRange(new[]{"-f",selector});
            if(type=="mp4") args.AddRange(new[]{"-S","res,fps,vcodec:h264,acodec:aac"});
            if(type=="webm") args.AddRange(new[]{"-S","res,vcodec:vp9,acodec:opus"});
            if(type!="original") args.AddRange(new[]{"--merge-output-format",type=="webm"?"webm/mkv":type,
                type=="webm"?"--recode-video":"--remux-video",type});
        }
        args.Add("--"); args.Add(SourceUrl(job.Url,o.Playlist));
        return String.Join(" ",args.Select(Quote));
    }
    public static bool Lossy(string type) { return new[]{"mp3","m4a","opus","aac","vorbis"}.Contains(type.ToLowerInvariant()); }

    internal static bool FileBusy(string message){
        return !String.IsNullOrEmpty(message)&&Regex.IsMatch(message,@"(?i)\bwinerror (?:32|33)\b|sharing violation|being used by another process|cannot access the file because");
    }
    public static string Run(Entry job, Worker worker, Action<string> report) {
        bool published=false;
        var error=RunOnce(job,worker,line=>{if(line.StartsWith("FILE|"))published=true;report(line);});
        if(!published&&!job.Local&&!worker.Stopped&&FileBusy(error)){
            report("LOG|File temporarily in use. Retrying in the same workspace.");
            for(int i=0;i<15&&!worker.Stopped;i++)System.Threading.Thread.Sleep(100);
            if(!worker.Stopped)error=RunOnce(job,worker,report);
        }
        return error;
    }
    static string RunOnce(Entry job, Worker worker, Action<string> report) {
        try {
            Directory.CreateDirectory(job.Settings.Folder);
            Studio.Space(job);
            if(job.Local) return Studio.Convert(job,worker,report);
            var files=new List<string>();
            Directory.CreateDirectory(Studio.Work(job));
            var info = new ProcessStartInfo(Yt,Arguments(job)) {
                UseShellExecute=false, CreateNoWindow=true, RedirectStandardOutput=true, RedirectStandardError=true,
                StandardOutputEncoding=Encoding.UTF8, StandardErrorEncoding=Encoding.UTF8,
                WorkingDirectory=AppDomain.CurrentDomain.BaseDirectory
            };
            info.EnvironmentVariables["PATH"] = Path.GetDirectoryName(Probe)+";"+info.EnvironmentVariables["PATH"];
            string failure=null;
            using(var p = new Process {StartInfo=info}) {
                string lastError = null;
                p.OutputDataReceived += (s,e)=>{ if(e.Data!=null) {
                    if(e.Data.StartsWith("FILE|")) {
                        try {files.Add(new JavaScriptSerializer().Deserialize<string>(e.Data.Substring(5)));} catch {}
                    } else report(e.Data);
                }};
                p.ErrorDataReceived += (s,e)=>{ if(e.Data!=null) {
                    if(e.Data.StartsWith("ERROR:")) lastError = e.Data.Substring(6).Trim();
                    report(e.Data.StartsWith("POST|") || e.Data.StartsWith("PROG|")?e.Data:"LOG|"+e.Data);
                }};
                if(!worker.Start(p)) return "Stopped";
                p.BeginOutputReadLine(); p.BeginErrorReadLine();
                p.WaitForExit();
                if(p.ExitCode!=0) failure=lastError ?? "yt-dlp exited with code "+p.ExitCode+". See details.";
            }
            worker.Release();
            var ready=Path.Combine(Studio.Work(job),"ready");
            if(Directory.Exists(ready)){
                var staged=Directory.GetFiles(ready,"*",SearchOption.AllDirectories);
                foreach(var path in staged.OrderBy(x=>files.Contains(x)?0:1)) {
                    if(worker.Stopped)return "Stopped";
                    var ext=Path.GetExtension(path).ToLowerInvariant();
                    if(ext==".part"||ext==".ytdl"||ext==".temp")continue;
                    if(job.Settings.Normalize && files.Contains(path) && !job.Settings.ThumbnailOnly)
                        Studio.Normalized(path,job,worker,report);
                    Release.Verify(path,worker);
                    string saved=Studio.Publish(path,job);
                    report("FILE|"+new JavaScriptSerializer().Serialize(saved));
                }
            }
            if(failure!=null)return failure;
            if(job.Settings.ThumbnailOnly && files.Count==0 && !Directory.Exists(ready))return "No thumbnail available for this link.";
            Studio.Clean(job);
            return null;
        } catch(Exception e) { return e.Message; }
        finally { worker.Release(); }
    }
}

// A Windows job keeps FFmpeg and the downloader together when a row is stopped.
sealed class Worker {
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr attr,string name);
    [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr job,IntPtr proc);
    [DllImport("kernel32.dll")] static extern bool TerminateJobObject(IntPtr job,uint exit);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr job);
    IntPtr handle;
    Process process;
    public volatile bool Stopped;
    public bool Start(Process p) {
        lock(this) {
            if(Stopped) return false;
            p.Start(); process = p;
            handle = CreateJobObject(IntPtr.Zero,null);
            if(handle!=IntPtr.Zero && !AssignProcessToJobObject(handle,p.Handle)) { CloseHandle(handle); handle=IntPtr.Zero; }
            return true;
        }
    }
    public void Stop() {
        lock(this) {
            Stopped=true;
            if(handle!=IntPtr.Zero && TerminateJobObject(handle,1)) return;
            try {
                if(process!=null && !process.HasExited) {
                    using (var kill=Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"taskkill.exe"),"/PID "+process.Id+" /T /F"){UseShellExecute=false,CreateNoWindow=true})) kill.WaitForExit(1200);
                }
            } catch { try {process.Kill();} catch {} }
        }
    }
    public void Release() {
        lock(this) { process=null; if(handle!=IntPtr.Zero) CloseHandle(handle); handle=IntPtr.Zero; }
    }
}
}
