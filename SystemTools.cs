using System;
using System.IO;
using System.Net;
using System.Linq;
using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Reflection;
using System.Web.Script.Serialization;
using System.Collections.Generic;

namespace Drift {
static class SystemTools {
    static readonly string root=Path.Combine(Release.Data,"runtime2");
    static string current;
    public static readonly string[] Names={"yt-dlp.exe","ffmpeg.exe","ffprobe.exe","node.exe"};
    public static string DirectoryFor(string name){
#if LITE
        if(current==null)Ready();
#endif
        return current;
    }
    static bool Complete(string dir){return Names.All(n=>File.Exists(Path.Combine(dir,n)));}
    public static bool Ready() {
        current=Path.Combine(root,"bundled");
        string pointer=Path.Combine(root,"current.txt");
        if(File.Exists(pointer)){
            string id=File.ReadAllText(pointer);
            if(Regex.IsMatch(id,"^[a-f0-9]{32}$") && Complete(Path.Combine(root,id)))current=Path.Combine(root,id);
        }
        return Complete(current);
    }
    public static void Install(string target=null) {
        if(target==null)target=current;
        else current=target;
        Directory.CreateDirectory(target);
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("tools.zip")) {
            if(stream==null) throw new IOException("The embedded tool archive is missing.");
            using(var zip=new ZipArchive(stream,ZipArchiveMode.Read)) {
                foreach(var name in Names) {
                    string file=Path.Combine(target,name);
                    zip.GetEntry(name).ExtractToFile(file+".install",true);
                    if(File.Exists(file)) File.Replace(file+".install",file,null);
                    else File.Move(file+".install",file);
                }
            }
        }
    }
    public static void Repair(){
        lock(updateLock){
            string saved=current;
#if LITE
            try{Bootstrap(t=>{});}finally{current=saved;}
#else
            try{Install(Path.Combine(root,"bundled"));}finally{current=saved;}
            var pointer=Path.Combine(root,"current.txt");
            if(File.Exists(pointer))File.Delete(pointer);
#endif
        }
    }
    public static string Hash(string path) {
        using(var sha=SHA256.Create()) using(var s=File.OpenRead(path)) return BitConverter.ToString(sha.ComputeHash(s)).Replace("-","").ToLowerInvariant();
    }
    class Client : WebClient {
        protected override WebRequest GetWebRequest(Uri address) {
            var request=base.GetWebRequest(address);request.Timeout=45000;return request;
        }
    }
    static bool UpdateAsset(Client client,string repo,string stage,string[] names,bool ff) {
        var json=new JavaScriptSerializer {MaxJsonLength=16000000};
        string url="https://api.github.com/repos/yt-dlp/"+repo+"/releases/"+(ff?"tags/latest":"latest");
        var release=json.Deserialize<Dictionary<string,object>>(client.DownloadString(url));
        var assets=(System.Collections.IEnumerable)release["assets"];
        foreach(Dictionary<string,object> asset in assets) {
            string name=(string)asset["name"];
            if(ff?!Regex.IsMatch(name,@"^ffmpeg-.*win64-gpl\.zip$"):name!="yt-dlp.exe") continue;
            string digest=Convert.ToString(asset.ContainsKey("digest")?asset["digest"]:null);
            string download=(string)asset["browser_download_url"];
            if(!download.StartsWith("https://github.com/yt-dlp/"+repo+"/releases/download/",StringComparison.OrdinalIgnoreCase) ||
                !Regex.IsMatch(digest,@"^sha256:[a-f0-9]{64}$")) throw new Exception("Missing verified release information.");
            string marker=repo+".sha256";
            if(File.Exists(Path.Combine(current,marker)) && File.ReadAllText(Path.Combine(current,marker))==digest) return false;
            if(!ff&&File.Exists(Path.Combine(current,names[0]))) {
                Version installed,remote;
                if(Version.TryParse(FileVersionInfo.GetVersionInfo(Path.Combine(current,names[0])).FileVersion,out installed)
                   && Version.TryParse((string)release["tag_name"],out remote) && remote<=installed) return false;
                if(Hash(Path.Combine(current,names[0]))==digest.Substring(7))return false;
            }
            string tmp=Path.Combine(stage,"download.tmp");
            client.DownloadFile(download,tmp);
            if("sha256:"+Hash(tmp)!=digest)throw new IOException("Release checksum did not match.");
            if(ff) {
                using(var zip=ZipFile.OpenRead(tmp)) foreach(string exe in names) {
                    var entry=zip.Entries.Single(a=>a.FullName.EndsWith("/bin/"+exe));
                    if(entry.Length>650000000)throw new IOException("Unexpected tool size.");
                    entry.ExtractToFile(Path.Combine(stage,exe));
                }
                File.Delete(tmp);
            } else File.Move(tmp,Path.Combine(stage,names[0]));
            File.WriteAllText(Path.Combine(stage,marker),digest);
            return true;
        }
        throw new IOException("Compatible release unavailable.");
    }
    static bool UpdateNode(Client client,string stage) {
        string localFile=Path.Combine(current,"node.exe");
        string ver=File.Exists(localFile)?FileVersionInfo.GetVersionInfo(localFile).FileVersion:"24.0.0";
        var versions=new JavaScriptSerializer().Deserialize<Dictionary<string,object>[]>(client.DownloadString("https://nodejs.org/dist/index.json"));
        Version local;
        if(!Version.TryParse(ver,out local))return false;
        string tag=versions.Select(v=>(string)v["version"]).First(t=>Regex.IsMatch(t,"^v"+local.Major+@"\.\d+\.\d+$"));
        if(new Version(tag.Substring(1))<=local)return false;
        string url="https://nodejs.org/dist/"+tag+"/";
        var sum=Regex.Match(client.DownloadString(url+"SHASUMS256.txt"),@"(?m)^([a-f0-9]{64})\s+win-x64/node\.exe\s*$");
        if(!sum.Success)throw new IOException("Missing Node release checksum.");
        string tmp=Path.Combine(stage,"node.tmp");
        client.DownloadFile(url+"win-x64/node.exe",tmp);
        if(Hash(tmp)!=sum.Groups[1].Value)throw new IOException("Node checksum did not match.");
        File.Move(tmp,Path.Combine(stage,"node.exe"));return true;
    }
    internal static void Bootstrap(Action<string> status){
        var id=Guid.NewGuid().ToString("N");
        var stage=Path.Combine(root,id);
        Directory.CreateDirectory(stage);
        string saved=current;
        try{
            current=stage;
            using(var client=new Client()){
                client.Headers["User-Agent"]="Downverse-Setup/10.0";client.Encoding=Encoding.UTF8;
                status("Downloading and verifying yt-dlp…");
                UpdateAsset(client,"yt-dlp",stage,new[]{"yt-dlp.exe"},false);
                status("Downloading and verifying FFmpeg…");
                UpdateAsset(client,"FFmpeg-Builds",stage,new[]{"ffmpeg.exe","ffprobe.exe"},true);
                status("Downloading and verifying Node.js…");
                UpdateNode(client,stage);
            }
            if(!Complete(stage))throw new IOException("Some components are unavailable.");
            string pointer=Path.Combine(root,"current.txt"),temp=pointer+"."+id;
            File.WriteAllText(temp,id);
            if(File.Exists(pointer))File.Replace(temp,pointer,null);else File.Move(temp,pointer);
        }catch{
            current=saved;
            try{foreach(var f in Directory.GetFiles(stage))File.Delete(f);Directory.Delete(stage);}catch{}
            throw;
        }
    }
    static readonly object updateLock=new object();
    public static string Update() {
        lock(updateLock) {
            if(current==null || !Complete(current))return "Open the packaged app to check for updates.";
            var pointer=Path.Combine(root,"current.txt");
            if(File.Exists(pointer) && File.ReadAllText(pointer)!=Path.GetFileName(current) && ReadyStaged(pointer))return "Restart Downverse to use the staged updates.";
            var id=Guid.NewGuid().ToString("N"); var stage=Path.Combine(root,id);
            Directory.CreateDirectory(stage);
            var result=new List<string>(); bool changed=false;
            using(var c=new Client()) {
                c.Headers["User-Agent"]="Downverse-Desktop/10.0";c.Encoding=Encoding.UTF8;
                foreach(string tool in new[]{"yt-dlp","FFmpeg-Builds","Node"}) {
                    bool ff=tool=="FFmpeg-Builds";
                    try {
                        bool ok=tool=="Node"?UpdateNode(c,stage):UpdateAsset(c,tool,stage,ff?new[]{"ffmpeg.exe","ffprobe.exe"}:new[]{"yt-dlp.exe"},ff);
                        result.Add(tool+(ok?" updated":" current"));changed|=ok;
                    } catch(Exception e) {result.Add(tool+" skipped. "+e.Message);}
                }
            }
            if(changed) {
                foreach(string name in Names.Concat(new[]{"yt-dlp.sha256","FFmpeg-Builds.sha256"})) {
                    string file=Path.Combine(stage,name);
                    if(!File.Exists(file) && File.Exists(Path.Combine(current,name)))File.Copy(Path.Combine(current,name),file);
                }
                File.WriteAllText(pointer+".tmp",id);
                if(File.Exists(pointer))File.Replace(pointer+".tmp",pointer,null);else File.Move(pointer+".tmp",pointer);
                result.Add("Restart Downverse to use updated tools.");
            } else {
                foreach(string file in Directory.GetFiles(stage))File.Delete(file);
                Directory.Delete(stage);
            }
            return String.Join("\n",result);
        }
    }
    static bool ReadyStaged(string pointer) {
        string id=File.ReadAllText(pointer);
        return Regex.IsMatch(id,"^[a-f0-9]{32}$") && Complete(Path.Combine(root,id));
    }
}
}
