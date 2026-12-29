using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Globalization;
using Obj=System.Collections.Generic.Dictionary<string,object>;

namespace Drift {
class Chapter {
    public string Name;
    public double Start,End;
    public override string ToString(){return Studio.Time(Start)+"   "+Name;}
}
class StreamChoice {
    public string Id,Label;
    public int Height,Width;
    public double Fps;
    public bool Combined;
    public long Size;
    public override string ToString(){return Label;}
}
class Media {
    public string Title,Channel,Thumb,Subtitles;
    public double Duration;
    public DateTime Fetched=DateTime.UtcNow;
    public List<Chapter> Chapters=new List<Chapter>();
    public List<StreamChoice> Videos=new List<StreamChoice>(),Audio=new List<StreamChoice>();
    public Dictionary<int,string> Playlist=new Dictionary<int,string>();
    static string S(Obj item,string key) {return item!=null&&item.ContainsKey(key)?Convert.ToString(item[key],CultureInfo.InvariantCulture):"";}
    static double N(Obj item,string key){return Studio.Number(S(item,key));}
    static IEnumerable<Obj> Items(Obj obj,string name){
        if(obj.ContainsKey(name) && obj[name] is System.Collections.IEnumerable)
            foreach(object item in (System.Collections.IEnumerable)obj[name]) if(item is Obj)yield return (Obj)item;
    }
    static Obj Dict(Obj item,string field){return item.ContainsKey(field)?item[field] as Obj:null;}
    public static Media Parse(string json,bool local) {
        var root=new JavaScriptSerializer{MaxJsonLength=32000000}.Deserialize<Obj>(json);
        if(root==null)throw new Exception("No media information received.");
        if(!local && N(root,"playlist_count")==1 && Items(root,"entries").Count()==1)root=Items(root,"entries").First();
        var m=new Media{Title=S(root,"title"),Channel=S(root,"channel"),Thumb=S(root,"thumbnail"),Duration=N(root,"duration")};
        if(m.Channel=="")m.Channel=S(root,"uploader");
        if(local){
            var format=Dict(root,"format");m.Title=Path.GetFileName(S(format,"filename"));m.Duration=N(format,"duration");m.Channel=S(format,"format_name");
        }
        var subs=Dict(root,"subtitles");
        if(subs!=null)m.Subtitles=String.Join(", ",subs.Keys.Take(30));
        int index=0;
        foreach(var e in Items(root,"entries")){
            index++;int n=(int)N(e,"playlist_index");if(n<=0)n=index;
            m.Playlist[n]=S(e,"title")+"    "+Studio.Time(N(e,"duration"));
        }
        foreach(var c in Items(root,"chapters"))m.Chapters.Add(new Chapter{Name=local?S(Dict(c,"tags"),"title"):S(c,"title"),Start=N(c,"start_time"),End=N(c,"end_time")});
        foreach(var f in Items(root,local?"streams":"formats").Reverse()) {
            string id=S(f,local?"index":"format_id");
            if(!Regex.IsMatch(id,@"^[a-zA-Z0-9_.-]{1,90}$")||S(f,"has_drm")=="True")continue;
            bool video=local?S(f,"codec_type")=="video":S(f,"vcodec")!="none";
            bool audio=local?S(f,"codec_type")=="audio":S(f,"acodec")!="none";
            if(!video&&!audio)continue;
            string codec=S(f,local?"codec_name":video?"vcodec":"acodec");
            string language=local?S(Dict(f,"tags"),"language"):S(f,"language");
            string res=N(f,"height")>0?S(f,"width")+"×"+S(f,"height"):S(f,"resolution");
            double fps=N(f,"fps");
            if(local && video){var ratio=S(f,"avg_frame_rate").Split('/');if(ratio.Length==2&&Studio.Number(ratio[1])>0)fps=Studio.Number(ratio[0])/Studio.Number(ratio[1]);}
            long size=(long)N(f,"filesize");
            bool approx=size==0;if(approx)size=(long)N(f,"filesize_approx");
            if(size==0 && m.Duration>0)size=(long)(m.Duration*N(f,"tbr")*125);
            string info=video?res+(fps>0?"  "+fps.ToString("0.#")+" fps":""):(N(f,"abr")>0?S(f,"abr")+" kbps":"");
            string label=String.Join("  ·  ",new[]{id,language,info,S(f,"ext"),codec,video&&audio?"with audio":"",size>0?(approx?"~":"")+Studio.Size(size):""}.Where(x=>x!=""));
            var item=new StreamChoice{Fps=fps,Height=(int)N(f,"height"),Width=(int)N(f,"width"),Id=id,Label=label,Size=size,Combined=video&&audio};
            if(video)m.Videos.Add(item);else m.Audio.Add(item);
        }
        return m;
    }
    public static Media Fetch(string source,bool local,bool playlist,Worker w,string parent="") {
        if(local)return Parse(Studio.Probe(source,w),true);
        var args=new List<string>{"--ignore-config","--no-plugin-dirs","--no-cache-dir","--no-warnings","--encoding","utf-8","--skip-download","--ignore-no-formats-error","--socket-timeout","15","-J"};
        Engine.AddParent(args,parent,source);
        if(playlist)args.AddRange(new[]{"--yes-playlist","--flat-playlist"});
        else args.AddRange(new[]{"--no-playlist","-I","1"});
        if(Engine.Deno!=null)args.AddRange(new[]{"--js-runtimes","deno:"+Engine.Deno});
        else if(Engine.Node!=null)args.AddRange(new[]{"--js-runtimes","node:"+Engine.Node});
        args.Add("--");args.Add(Engine.SourceUrl(source,playlist));
        return Parse(Studio.Capture(Engine.Yt,args,w),false);
    }
}
class Pick {
    public string Video="",Audio="",Parent="",Range,Start,End,Title,Output;
    public bool Combined,Playlist;
    public long Bytes;
    public ImageSource Image;
}
partial class App {
    readonly Dictionary<string,Media> cache=new Dictionary<string,Media>();
    readonly Dictionary<string,Pick> picks=new Dictionary<string,Pick>();
    readonly Dictionary<string,ImageSource> images=new Dictionary<string,ImageSource>();
    async Task<ImageSource> Photo(string url) {
        Uri uri; if(!Uri.TryCreate(url,UriKind.Absolute,out uri) || (uri.Scheme!="https"&&uri.Scheme!="http"))return null;
        ImageSource cached;
        if(images.TryGetValue(url,out cached))return cached;
        try {
            var bitmap=await Task.Run(()=>{
                var req=(HttpWebRequest)WebRequest.Create(uri);req.Timeout=7000;req.ReadWriteTimeout=7000;req.UserAgent="Downverse/2";
                using(var response=req.GetResponse()) using(var stream=response.GetResponseStream()) using(var buf=new MemoryStream()){
                    if(!response.ContentType.StartsWith("image/"))return null;
                    byte[] block=new byte[8192];int n;
                    while((n=stream.Read(block,0,block.Length))>0){buf.Write(block,0,n);if(buf.Length>6000000)return null;}
                    buf.Position=0;
                    var b=new BitmapImage();b.BeginInit();b.CacheOption=BitmapCacheOption.OnLoad;b.DecodePixelWidth=320;b.StreamSource=buf;b.EndInit();b.Freeze();return b;
                }
            });
            if(images.Count>=80)images.Clear();
            if(bitmap!=null) images[url]=bitmap;
            return bitmap;
        }catch{return null;}
    }
    async void Picture(Entry j,string url) {
        var image=await Photo(url);if(image==null)return;
        j.Picture=image;j.Refresh();
    }
    void Inspect() {
        int bad,dup;var urls=Inputs(out bad,out dup);if(urls.Count==0)return;
        StopAnalysis();
        var d=new Dialog(window,"Preview & select","Done");
        var pending=new Dictionary<string,Pick>(picks);
        d.box.Width=Math.Min(SystemParameters.WorkArea.Width,720);
        bool privateJob=Get<CheckBox>("Private").IsChecked==true;
        var choose=d.List("Source",urls.ToArray(),urls[0]);
        d.box.MinHeight=320;
        var section=new StackPanel();d.content.Children.Add(section);
        Worker loading=null;string selected=null;
        Func<bool> commit=()=>true;
        bool changing=false;
        Action load=async ()=>{
            if(changing||choose.SelectedItem==null)return;
            if(selected!=null && !commit()){changing=true;choose.SelectedItem=selected;changing=false;return;}
            if(loading!=null)loading.Stop();
            var worker=loading=new Worker();
            string url=selected=(string)choose.SelectedItem;
            d.apply.IsEnabled=false;
            d.warning.Text="";section.Children.Clear();commit=()=>true;
            section.Children.Add(new TextBlock{Text="Reading source information…",Margin=new Thickness(0,20,0,20)});
            bool playlist=PlaylistFor(url);
            string parent=ParentFor(url),key=MediaKey(url,playlist,parent);
            try {
                Media m;
                if(privateJob||!cache.TryGetValue(key,out m)||m.Fetched<DateTime.UtcNow.AddMinutes(-15)) {
                    m=await Task.Run(()=>Media.Fetch(url,local,playlist,worker,parent));
                    if(worker.Stopped)return;
                    if(!privateJob){if(cache.Count>=60)cache.Clear();cache[key]=m;}
                }
                if(worker.Stopped)return;
                section.Children.Clear();var panel=d.content;d.content=section;
                var art=new Image{Height=94,MaxWidth=168,HorizontalAlignment=HorizontalAlignment.Left,Visibility=Visibility.Collapsed};
                section.Children.Add(art);
                string heading=SuggestedName(url,parent,playlist);
                d.Label(heading!=""?heading:m.Title==""?url:m.Title);d.Note(String.Join("   ·   ",new[]{m.Channel,m.Duration>0?Studio.Time(m.Duration):"",m.Playlist.Count>0?m.Playlist.Count+" playlist items":""}.Where(x=>x!="")));
                Pick old;if(!pending.TryGetValue(url,out old)||old.Playlist!=playlist)old=new Pick();
                var format=d.List("Output for this source",new[]{"Use batch settings"}.Concat(Engine.Video.Where(x=>x!="Original")).Concat(Engine.Audio.Where(x=>x!="Original")).ToArray(),old.Output);
                var entries=new Dictionary<int,CheckBox>();var tracks=new List<CheckBox>();ComboBox videos=null,chapter=null;
                if(playlist&&m.Playlist.Count>0){
                    var search=d.Field("Filter playlist by number or title","");
                    var selectedOnly=d.Check("Only show selected items",false);
                    Action filter=()=>{
                        foreach(var cb in entries.Values)cb.Visibility=Show((selectedOnly.IsChecked!=true||cb.IsChecked==true) && cb.Content.ToString().IndexOf(search.Text,StringComparison.OrdinalIgnoreCase)>=0);
                    };
                    search.TextChanged+=(s,e)=>filter();selectedOnly.Click+=(s,e)=>filter();
                    d.Button("Select or clear visible items",()=>{
                        var shown=entries.Values.Where(c=>c.Visibility==Visibility.Visible).ToList();
                        bool on=shown.Any(c=>c.IsChecked!=true);foreach(var c in shown)c.IsChecked=on;
                        filter();
                    });
                    var box=new StackPanel();section.Children.Add(new ScrollViewer{Content=box,MaxHeight=310,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
                    foreach(var kv in m.Playlist){
                        var cb=new CheckBox{Content=kv.Key+"   "+kv.Value,Margin=new Thickness(0,6,0,6),IsChecked=InRange(kv.Key,old.Range??PlaylistRange)};
                        entries[kv.Key]=cb;box.Children.Add(cb);cb.Click+=(s,e)=>filter();
                    }
                } else {
                    if(m.Videos.Count>0) {
                        if(local)d.Note("Video   ·   "+m.Videos[0].Label);
                        else {
                            videos=d.List("Video stream",new[]{"Automatic · use output quality"}.Concat(m.Videos.Select(v=>v.Label)).ToArray(),null);
                            videos.SelectedIndex=m.Videos.FindIndex(v=>v.Id==old.Video)+1;
                        }
                    }
                    if(m.Audio.Count>0) {
                        d.Label(opt.Audio?"Audio stream · choose one":"Audio tracks · leave empty for automatic");
                        var box=new StackPanel();section.Children.Add(new ScrollViewer {Content=box,MaxHeight=148,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
                        foreach(var track in m.Audio){
                            var cb=new CheckBox{Content=track.Label,Tag=track,IsChecked=old.Audio.Split('+').Contains(track.Id),Margin=new Thickness(0,5,0,5)};
                            if(opt.Audio)cb.Click+=(s,e)=>{if(cb.IsChecked==true)foreach(var b in tracks)if(b!=cb)b.IsChecked=false;};
                            tracks.Add(cb);box.Children.Add(cb);
                        }
                    }
                    if(m.Chapters.Count>0){
                        chapter=d.List("Chapter",new[]{"Entire source / custom trim"}.Concat(m.Chapters.Select(c=>c.ToString())).ToArray(),null);
                        chapter.SelectedIndex=m.Chapters.FindIndex(c=>c.Start.ToString("0.###",CultureInfo.InvariantCulture)==old.Start)+1;
                    }
                    if(!String.IsNullOrEmpty(m.Subtitles))d.Note("Available subtitles   ·   "+m.Subtitles);
                    if(m.Playlist.Count>0)d.Note("Turn on Download playlist to see all items.");
                }
                d.Note("Selections apply to this source in the next batch. Exact streams override quality presets. A tilde marks an estimate.");
                d.content=panel;d.apply.IsEnabled=true;
                commit=()=>{
                    var pick=new Pick{Title=m.Title,Parent=parent,Playlist=playlist,Image=art.Source,Output=format.SelectedIndex==0?null:(string)format.SelectedItem};
                    if(entries.Count>0){
                        pick.Range=String.Join(",",entries.Where(x=>x.Value.IsChecked==true).Select(x=>x.Key));
                        if(pick.Range==""){d.warning.Text="Select one or more playlist items.";return false;}
                        if(entries.Values.All(x=>x.IsChecked==true))pick.Range="";
                    }
                    if(videos!=null && videos.SelectedIndex>0) {
                        var v=m.Videos[videos.SelectedIndex-1];pick.Video=v.Id;pick.Bytes=v.Size;pick.Combined=v.Combined;
                    }
                    var audio=tracks.Where(x=>x.IsChecked==true).Select(x=>(StreamChoice)x.Tag).ToArray();
                    pick.Audio=String.Join("+",audio.Select(x=>x.Id));pick.Bytes+=audio.Sum(x=>x.Size);
                    if(chapter!=null && chapter.SelectedIndex>0) {
                        var c=m.Chapters[chapter.SelectedIndex-1];pick.Start=c.Start.ToString("0.###",CultureInfo.InvariantCulture);pick.End=c.End.ToString("0.###",CultureInfo.InvariantCulture);
                    }
                    pending[url]=pick;return true;
                };
                if(!privateJob && !local) {art.Source=await Photo(m.Thumb);art.Visibility=Show(art.Source!=null);}
            }catch(Exception ex){if(!worker.Stopped){d.apply.IsEnabled=true;section.Children.Clear();d.warning.Text=ex.Message+"\n"+Engine.Advice(ex.Message);}}
        };
        choose.SelectionChanged+=(s,e)=>load();
        d.box.Loaded+=(s,e)=>load();
        d.box.Closed+=(s,e)=>{if(loading!=null)loading.Stop();};
        d.apply.Click+=(s,e)=>{if(commit()){foreach(var kv in pending)picks[kv.Key]=kv.Value;Count();d.box.Close();}};
        d.box.ShowDialog();
    }
    static bool InRange(int index,string text){
        if(String.IsNullOrEmpty(text))return true;
        return text.Split(',').Any(t=>{var v=t.Split('-');return Studio.Number(v[0])<=index && index<=Studio.Number(v.Last());});
    }
}
}
