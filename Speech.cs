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
    public const string TinyHash="be07e048e1e599ad46341c8d2a135645097a538221678b7acdd1b1919c6e1b21";
    internal static bool Embedded {get{return typeof(Studio).Assembly.GetManifestResourceNames().Contains("ggml-tiny.bin");}}
    public static string Model(){
        string name="ggml-tiny.bin",near=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,name);
        return !Embedded&&File.Exists(near)?near:Path.Combine(Release.Data,name);
    }
    public static void InstallModel(){
        Directory.CreateDirectory(Release.Data);
        string temp=Path.Combine(Release.Data,Guid.NewGuid().ToString("N")+".partial");
        try{
            if(Embedded){
                using(var input=typeof(Studio).Assembly.GetManifestResourceStream("ggml-tiny.bin"))
                using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write))input.CopyTo(output);
            }else using(var c=new System.Net.WebClient())c.DownloadFile("https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-tiny.bin",temp);
            if(SystemTools.Hash(temp)!=TinyHash)throw new IOException("Model checksum failed.");
            var dest=Path.Combine(Release.Data,"ggml-tiny.bin");
            if(File.Exists(dest))File.Replace(temp,dest,null);else File.Move(temp,dest);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    public static string Transcribe(string path,string folder,Worker worker,string language){
        if(Embedded&&!File.Exists(Model()))InstallModel();
        string model=Model(),dir=Path.GetDirectoryName(model);
        if(!File.Exists(model)||SystemTools.Hash(model)!=TinyHash)throw new Exception("Install a verified Whisper Tiny model first.");
        if(!Regex.IsMatch(language,@"^(auto|[a-z]{2,3})$"))throw new Exception("Enter a language code such as en or hi.");
        Directory.CreateDirectory(folder);
        var temp=Guid.NewGuid().ToString("N")+".srt";
        string result=Path.Combine(dir,temp);
        try{
            Capture(Engine.FF,new[]{"-v","error","-nostdin","-protocol_whitelist","file,pipe","-i",path,"-vn","-af",
                "whisper=model=ggml-tiny.bin:language="+language+":queue=10:use_gpu=0:destination="+temp+":format=srt:max_len=74","-f","null","-"},worker,null,-1,null,dir);
            if(!File.Exists(result)||App.ReadCues(File.ReadAllText(result)).Count==0)throw new Exception("No speech detected. Check the language and audio track.");
            var target=NewName(folder,Path.GetFileNameWithoutExtension(path),"srt");
            File.Copy(result,target);return target;
        }finally{if(File.Exists(result))File.Delete(result);}
    }
    internal static string Shift(string input,double delta,Func<string,string> translate=null){
        var cues=App.ReadCues(input);var output=new System.Text.StringBuilder();
        int n=0;
        Func<double,string> ts=t=>TimeSpan.FromSeconds(Math.Max(0,t)).ToString(@"hh\:mm\:ss\,fff");
        foreach(var cue in cues){
            if(cue.Item2+delta<=0)continue;
            output.AppendLine((++n).ToString()).AppendLine(ts(cue.Item1+delta)+" --> "+ts(cue.Item2+delta))
                .AppendLine(translate==null?cue.Item3:translate(cue.Item3)).AppendLine();
        }
        if(n==0)throw new Exception("No timed captions remain. Check the file and offset.");
        return output.ToString();
    }
    internal static string Translate(string text,string src,string lang){
        var serializer=new JavaScriptSerializer();
        var request=(System.Net.HttpWebRequest)System.Net.WebRequest.Create("http://127.0.0.1:5000/translate");
        request.Proxy=null;request.AllowAutoRedirect=false;request.Method="POST";request.ContentType="application/json";request.Timeout=45000;
        var body=System.Text.Encoding.UTF8.GetBytes(serializer.Serialize(new{q=text,source=src,target=lang,format="text"}));
        using(var stream=request.GetRequestStream())stream.Write(body,0,body.Length);
        using(var response=request.GetResponse())using(var reader=new StreamReader(response.GetResponseStream())){
            var values=serializer.Deserialize<Dictionary<string,object>>(reader.ReadToEnd());
            return (string)values["translatedText"];
        }
    }
}
partial class App {
    Worker speechWorker;
    string speechStatus="";
    TextBlock speechLabel;
    void UpdateSpeech(string text){
        speechStatus=text;
        if(speechLabel!=null)speechLabel.Text=text;
    }
    void Speech(Dialog a,Dialog b){
        a.Note("Generate an SRT subtitle file from local audio or video. Speech stays on this PC. Check the result for errors.");
        var path=a.Field("Media file","");
        a.Button("Choose audio or video",()=>{var file=new OpenFileDialog();if(file.ShowDialog(window)==true)path.Text=file.FileName;});
        var lang=a.Field("Spoken language · auto, en, hi…","auto");
        var destination=Note("Output folder   ·   "+opt.Folder);a.content.Children.Add(destination);
        a.Button("Choose output folder",()=>{ChooseFolder();destination.Text="Output folder   ·   "+opt.Folder;});
        speechLabel=new TextBlock{Text=speechStatus,TextWrapping=TextWrapping.Wrap,Foreground=Brush("Violet"),Margin=new Thickness(0,6,0,10)};a.content.Children.Add(speechLabel);
        if(!Studio.Embedded&&!File.Exists(Studio.Model())){
            a.Note("Whisper Tiny is optional. The download comes from Hugging Face and is verified with SHA-256.");
            var install=a.Button("Download model · 78 MB",()=>{});
            install.Click+=async(s,e)=>{
                try{
                    install.IsEnabled=false;UpdateSpeech("Downloading model…");await Task.Run(()=>Studio.InstallModel());UpdateSpeech("Model ready.");if(page=="Subtitles")Hub();
                }catch(Exception ex){UpdateSpeech(ex.Message);install.IsEnabled=true;}
            };
        }else a.Note("Whisper Tiny   ·   Local model available");
        a.Button("Transcribe to SRT",async()=>{
            if(speechWorker!=null){UpdateSpeech("A transcription is already running.");return;}
            string file=path.Text.Trim('"',' '),language=lang.Text.Trim(),folder=opt.Folder;
            if(!File.Exists(file)){UpdateSpeech("Choose an existing media file.");return;}
            var w=speechWorker=new Worker();UpdateSpeech("Transcribing on CPU…");
            try{var saved=await Task.Run(()=>Studio.Transcribe(file,folder,w,language));UpdateSpeech("Saved "+saved);}
            catch(Exception ex){UpdateSpeech(w.Stopped?"Canceled":ex.Message);}finally{speechWorker=null;}
        });
        a.Button("Stop transcription",()=>{if(speechWorker!=null)speechWorker.Stop();});
        var sub=b.Field("SRT or WebVTT file","");
        b.Button("Browse subtitles",()=>{var f=new OpenFileDialog{Filter="Captions|*.srt;*.vtt"};if(f.ShowDialog(window)==true)sub.Text=f.FileName;});
        var offset=b.Field("Shift seconds · negative moves earlier","0");
        var dest=b.Field("Target language · blank for timing only","");
        b.Note("Translation uses an optional local LibreTranslate service on 127.0.0.1 port 5000. Only translated jobs send caption text to that service.");
        var info=new TextBlock{TextWrapping=TextWrapping.Wrap};b.content.Children.Add(info);
        var write=b.Button("Save a new SRT",()=>{});
        write.Click+=async(s,e)=>{
            double seconds;string code=dest.Text.Trim(),file=sub.Text,src=lang.Text.Trim();
            if(!File.Exists(file)||!double.TryParse(offset.Text,NumberStyles.Float,CultureInfo.InvariantCulture,out seconds)||Math.Abs(seconds)>86400||double.IsNaN(seconds)){info.Text="Choose a subtitle file and a valid offset.";return;}
            var pick=new SaveFileDialog{Filter="SubRip|*.srt",FileName=Path.GetFileNameWithoutExtension(file)+" - "+(code==""?"shifted":Regex.Replace(code,"[^a-zA-Z-]",""))+".srt"};
            if(pick.ShowDialog(window)!=true)return;
            if(pick.FileName.Equals(file,StringComparison.OrdinalIgnoreCase)){info.Text="Choose a different output name.";return;}
            try{
                write.IsEnabled=false;info.Text="Processing…";
                Func<string,string> fn=null;if(code!="")fn=t=>Studio.Translate(t,src,code);
                var data=await Task.Run(()=>Studio.Shift(File.ReadAllText(file),seconds,fn));File.WriteAllText(pick.FileName,data);info.Text="Saved "+pick.FileName;
            }catch(Exception ex){info.Text=ex.Message;}finally{write.IsEnabled=true;}
        };
        var query=b.Field("Search captions in the library and output folder","");
        var hits=new StackPanel();
        b.Button("Find spoken words",async()=>{
            string term=query.Text.Trim();if(term.Length==0)return;
            hits.Children.Clear();string folder=opt.Folder;
            var files=lib.History.SelectMany(j=>j.Files()).ToArray();
            var results=await Task.Run(()=>{
                var list=new List<Tuple<string,string>>();
                var paths=files.Where(x=>Regex.IsMatch(x,@"(?i)\.(srt|vtt)$")).ToList();
                try{paths.AddRange(Directory.GetFiles(folder,"*.srt"));paths.AddRange(Directory.GetFiles(folder,"*.vtt"));}catch{}
                foreach(var p in paths.Distinct(StringComparer.OrdinalIgnoreCase))try{
                    if(new FileInfo(p).Length>16000000)continue;
                    foreach(var cue in ReadCues(File.ReadAllText(p)))if(cue.Item3.IndexOf(term,StringComparison.OrdinalIgnoreCase)>=0){
                        list.Add(Tuple.Create(p,cue.Item1.ToString("0.00")+" s   "+cue.Item3));if(list.Count==100)return list;
                    }
                }catch{}
                return list;
            });
            hits.Children.Add(Note(results.Count+" matches   ·   Up to 100"));
            foreach(var hit in results){hits.Children.Add(Note(Path.GetFileName(hit.Item1)));hits.Children.Add(ActionButton(hit.Item2,()=>OpenFolder(folder,hit.Item1)));}
        });b.content.Children.Add(hits);
    }
}

}
