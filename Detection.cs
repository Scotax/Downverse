using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using HtmlAgilityPack;

namespace Drift {
static class DetectorRuntime {
    public static void Initialize(){
        var allowed=new[]{"HtmlAgilityPack","Microsoft.Web.WebView2.Wpf","Microsoft.Web.WebView2.Core"};
        AppDomain.CurrentDomain.AssemblyResolve+=(sender,e)=>{
            string name=new AssemblyName(e.Name).Name;
            if(!allowed.Contains(name))return null;
            return Assembly.Load(Embedded(name+".dll"));
        };
    }
    static byte[] Embedded(string name){
        using(var source=typeof(DetectorRuntime).Assembly.GetManifestResourceStream(name))
        using(var data=new MemoryStream()){source.CopyTo(data);return data.ToArray();}
    }
    public static string Loader(string root){
        var folder=Path.Combine(root,"browser","1.0.4443.33");
        Directory.CreateDirectory(folder);
        const string name="WebView2Loader.dll";
        string file=Path.Combine(folder,name);
        byte[] bytes=Embedded(name);
        if(!File.Exists(file)||!File.ReadAllBytes(file).SequenceEqual(bytes)){
            string tmp=file+"."+Guid.NewGuid().ToString("N");
            File.WriteAllBytes(tmp,bytes);
            if(File.Exists(file))File.Replace(tmp,file,null);else File.Move(tmp,file);
        }
        return folder;
    }
}
class Candidate {
    public string Url,Label,Kind,From,Key,EmbeddingPage="",CustomTitle="";
    public bool Selected;
    public string SuggestedTitle="";
    public readonly HashSet<string> Variants=new HashSet<string>(StringComparer.Ordinal);
    // Prefer a human-readable page title for a stream. Its URL often names
    // the manifest file, not the programme that is playing.
    public static string PageName(string title,string page){
        string text=Regex.Replace(title??"",@"\s+"," ").Trim();
        if(text.Length>512)text=text.Substring(0,512);
        Uri uri;
        if(Uri.TryCreate(page,UriKind.Absolute,out uri)){
            string site=Regex.Replace(uri.Host,@"^www\.","",RegexOptions.IgnoreCase).Split('.')[0];
            var suffix=Regex.Match(text,@"\s+[-–—|·]\s+([^|–—]{2,55})$");
            if(suffix.Success&&site.Length>=3&&Regex.Replace(suffix.Groups[1].Value,@"[^\p{L}\d]","").Equals(site.Replace("-",""),StringComparison.OrdinalIgnoreCase))
                text=text.Substring(0,suffix.Index);
        }
        var episode=Regex.Match(text,@"(?i)^(?:watch\s+)?(.+?)\s+(?:[-–—]\s*)?(?:episode|ep\.?)\s*#?(\d{1,5})(?=\s|$|[:.\-])");
        if(episode.Success){
            var tail=text.Substring(episode.Length);
            tail=Regex.Replace(tail,@"(?i)\s+(?:english\s+)?(?:sub(?:bed)?|dub(?:bed)?)(?:\s*[/&]\s*(?:sub|dub)(?:bed)?)?(?:\s+(?:online|hd))?(?:\s+[-–—|].*)?$","").Trim(' ',':','-','–','—');
            text=episode.Groups[1].Value+" - Episode "+episode.Groups[2].Value.PadLeft(2,'0')+(tail==""?"":" - "+tail);
        }
        if(Regex.IsMatch(text,@"(?i)^(?:https?://.*|home|watch|player|video(?: player)?|loading[. …]*|just a moment[. …]*|sign in|log ?in|access denied|untitled|error)$"))return "";
        return Engine.CleanTitle(text);
    }
    public void SetPageName(string title){
        if(EmbeddingPage==""||!Regex.IsMatch(Kind,@"^(HLS|DASH|Media|Video|MP4|M4V|WEBM|MOV|MKV|AVI|OGV|FLV|WMV)$"))return;
        string name=PageName(title,EmbeddingPage);
        if(name!=""&&!name.Equals(new Uri(Url).Host,StringComparison.OrdinalIgnoreCase))SuggestedTitle=name;
    }
    public Candidate Copy(){
        var copy=new Candidate{Url=Url,Label=Label,Kind=Kind,From=From,Key=Key,EmbeddingPage=EmbeddingPage,
            CustomTitle=CustomTitle,SuggestedTitle=SuggestedTitle,Selected=Selected};
        copy.Variants.UnionWith(Variants);
        return copy;
    }
    public int Score {get{
        if(Regex.IsMatch(new Uri(Url).AbsolutePath,@"(?i)/(ads?|preroll|trailer|preview|teaser|promo)[./_-]"))return 0;
        if(Kind=="Vimeo"||Kind=="YouTube"||Kind=="Wistia"||Kind=="Brightcove"||Kind=="Dailymotion")return 4;
        if(From=="Player"||From=="Browser player")return 3;
        if(Kind=="DASH"||Kind=="HLS")return 2;
        return 1;
    }}
}
class Discovery {
    public readonly string Source;
    public string Title="",Message="",DocumentUrl;
    public readonly List<Candidate> Items=new List<Candidate>();
    public bool Protected,Incomplete,Scripted;
    public Discovery Copy(){
        var copy=new Discovery(Source){Title=Title,Message=Message,DocumentUrl=DocumentUrl,Protected=Protected,
            Incomplete=Incomplete,Scripted=Scripted};
        foreach(var hit in Items)copy.Items.Add(hit.Copy());
        return copy;
    }
    public void UpdateTitle(string title){
        if(String.IsNullOrWhiteSpace(title))return;
        Title=title;
        foreach(var item in Items)item.SetPageName(title);
    }
    // Add a subtitle only when a unique heading matches the current episode number.
    public void RefineEpisodeTitle(IEnumerable<string> headings){
        string title=Candidate.PageName(Title,DocumentUrl);
        var episode=Regex.Match(title,@" - Episode (\d+)$");
        if(!episode.Success)return;
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(string heading in headings){
            var m=Regex.Match(heading??"", @"(?i)^\s*(?:episode|ep\.?)\s*#?(\d{1,5})\s*[:–—-]\s*(.{1,100})$");
            if(!m.Success||m.Groups[1].Value.TrimStart('0')!=episode.Groups[1].Value.TrimStart('0'))continue;
            var name=Engine.CleanTitle(m.Groups[2].Value);
            if(name!="")names.Add(name);
        }
        if(names.Count==1)UpdateTitle(title+" - "+names.Single());
    }
    // Only group renditions explicitly listed by a master, never by CDN or filename.
    // No media, keys, request headers or cookies are retrieved by this parser.
    public void ReadManifest(Candidate hit,string text){
        if(Protected||hit.Kind!="HLS"||!Items.Contains(hit)||String.IsNullOrWhiteSpace(text))return;
        text=text.TrimStart('\uFEFF',' ','\r','\n');
        if(!text.StartsWith("#EXTM3U",StringComparison.Ordinal))return;
        bool next=false;
        foreach(var raw in text.Split('\n')){
            string line=raw.Trim();
            if(line=="")continue;
            if(line.StartsWith("#EXT-X-KEY:")||line.StartsWith("#EXT-X-SESSION-KEY:")){
                if(!line.Contains("METHOD=NONE")){Block();return;}
            }
            if(line.StartsWith("#EXT-X-STREAM-INF:")){next=true;continue;}
            string value=null;
            if(line.StartsWith("#EXT-X-MEDIA:")||line.StartsWith("#EXT-X-I-FRAME-STREAM-INF:")){
                var match=Regex.Match(line,@"(?:[:,])\s*URI=""([^""]+)""");
                if(match.Success)value=match.Groups[1].Value;
            }else if(!line.StartsWith("#")&&next){value=line;next=false;}
            Uri child;
            if(value!=null&&hit.Variants.Count<256&&Uri.TryCreate(new Uri(hit.Url),value,out child)&&Detect.Allowed(child,new Uri(Source))&&child.AbsoluteUri!=hit.Url)
                hit.Variants.Add(child.AbsoluteUri);
        }
    }
    // Only resolve a single unambiguous item. Ranking still helps the user in Review.
    public Candidate SingleVideo(){
        if(Protected||Incomplete||Items.Count>=150)return null;
        var viable=Items.Where(c=>c.Score>0).ToList();
        if(viable.Count>1){
            var masters=viable.Where(c=>c.Variants.Count>0&&viable.All(v=>v==c||c.Variants.Contains(v.Url))).ToList();
            if(masters.Count==1)viable=masters;
        }
        if(viable.Count!=1)return null;
        var hit=viable[0];
        var media=new Uri(hit.Url);
        if(hit.Url==Source||Engine.IsPlaylistLink(hit.Url)||!Detect.Allowed(media,new Uri(Source)))return null;
        if(new Uri(Source).Scheme=="https"&&media.Scheme!="https")return null;
        if(hit.Kind=="Media"&&hit.From=="Player data")return null;
        if(Regex.IsMatch(hit.Kind,@"(?i)^(audio|mp3|m4a|ogg|opus|wav|flac|aac)$"))return null;
        // Do not turn an arbitrary script string or page element into command input.
        if(LinkSpec.Address(hit.Url)!=hit.Url||hit.Url.IndexOfAny(new[]{'\r','\n'})>=0)return null;
        int bad,dup;
        var parsed=Engine.Parse(hit.Url,out bad,out dup);
        return bad==0&&parsed.Count==1&&parsed[0]==hit.Url?hit:null;
    }
    public Discovery(string source){Source=source;DocumentUrl=source;}
    public void Block(){
        Protected=true;Items.Clear();Message="This page uses protected playback. No links were imported.";
    }
    public void Add(string raw,string from,string label="",bool media=false,string mime="",Uri basis=null){
        if(Items.Count>=150||Protected||String.IsNullOrWhiteSpace(raw)||raw.Length>16000)return;
        Uri uri;
        if(!Uri.TryCreate(basis??new Uri(Source),raw.Trim(),out uri)||!Detect.Web(uri)||!Detect.Allowed(uri,new Uri(Source)))return;
        string kind=Detect.Kind(uri,media,mime);
        if(kind=="")return;
        string url=uri.AbsoluteUri;
        if(url==Source&&from!="Direct link")return;
        string key=Detect.Key(uri,kind);
        if(Items.Any(c=>c.Key==key))return;
        if(String.IsNullOrWhiteSpace(label))label=String.IsNullOrWhiteSpace(Title)?uri.Host:Title;
        label=Regex.Replace(label.Trim(),@"\s+"," ");
        if(label.Length>140)label=label.Substring(0,140);
        var candidate=new Candidate{Url=url,EmbeddingPage=from=="Direct link"?"":Engine.ParentPage(DocumentUrl,url),Key=key,From=from,Label=label,Kind=kind,Selected=Items.Count==0};
        candidate.SetPageName(Title);
        Items.Add(candidate);
    }
}
static class Detect {
    public static bool Web(Uri u){
        return u!=null&&u.IsAbsoluteUri&&(u.Scheme=="http"||u.Scheme=="https")&&u.UserInfo==""&&u.Host.Length>0&&u.AbsoluteUri.Length<=16000;
    }
    static bool Domain(string host,string suffix){return host==suffix||host.EndsWith("."+suffix,StringComparison.Ordinal);}
    static bool Internal(Uri uri){
        string host=uri.IdnHost.TrimEnd('.').ToLowerInvariant();
        if(uri.IsLoopback||Domain(host,"localhost")||Domain(host,"local")||Domain(host,"internal"))return true;
        IPAddress address;
        if(!IPAddress.TryParse(host,out address))return !host.Contains(".");
        if(address.IsIPv4MappedToIPv6)address=address.MapToIPv4();
        var b=address.GetAddressBytes();
        if(b.Length==16)return address.IsIPv6LinkLocal||address.IsIPv6Multicast||address.IsIPv6SiteLocal||(b[0]&254)==252||address.Equals(IPAddress.IPv6None);
        return b[0]==0||b[0]==10||b[0]==127||b[0]>=224||b[0]==169&&b[1]==254||b[0]==172&&b[1]>=16&&b[1]<=31||b[0]==192&&b[1]==168||b[0]==100&&b[1]>=64&&b[1]<=127;
    }
    public static bool Allowed(Uri uri,Uri source){
        if(!Web(uri)||Internal(uri)&&uri.Authority!=source.Authority)return false;
        return !Regex.IsMatch(Uri.UnescapeDataString(uri.Query+"&"+uri.Fragment.TrimStart('#')),@"(?i)(?:[?&])(?:auth|access_token|id_token|refresh_token|code|token|key|signature|sig|jwt|password|session(?:id)?|policy|hdnts|hdnea|x-amz-[^=]+|x-goog-[^=]+)=");
    }
    internal static string Kind(Uri u,bool media=false,string mime=""){
        var host=u.IdnHost.TrimEnd('.').ToLowerInvariant();
        string path=u.AbsolutePath.ToLowerInvariant();
        if(Domain(host,"vimeo.com")&&Regex.IsMatch(path,@"^/(?:video/)?[0-9]+(?:/[\w-]+)?/?$"))return "Vimeo";
        if((Domain(host,"youtube.com")||Domain(host,"youtube-nocookie.com"))&&
          (Regex.IsMatch(path,@"^/(?:embed|shorts|live)/[^/]+")||path=="/watch"&&Regex.IsMatch(u.Query,@"[?&]v=[\w-]+")||Engine.IsPlaylistLink(u.AbsoluteUri))
          ||host=="youtu.be"&&path.Length>1)return "YouTube";
        if(Domain(host,"dailymotion.com")&&path.Contains("/video/")||host=="dai.ly")return "Dailymotion";
        if((Domain(host,"wistia.net")||Domain(host,"wistia.com"))&&(path.Contains("/embed/")||path.Contains("/medias/")))return "Wistia";
        if(host=="players.brightcove.net"&&u.Query.Contains("videoId="))return "Brightcove";
        if(Domain(host,"googlevideo.com")||path.Contains("/videoplayback")||Regex.IsMatch(path,@"(?:\.(m4s|m4f|ts|cmfv|cmfa|vtt|srt|key|jpg|jpeg|png|gif|svg|webp|js|css|woff2?)$|/(?:init|seg(?:ment)?|chunk|frag(?:ment)?)[-_.]?\d*\.(?:mp4|aac|webm)$)"))return "";
        mime=(mime??"").Split(';')[0].Trim().ToLowerInvariant();
        if(path.EndsWith(".m3u8")||mime.Contains("mpegurl"))return "HLS";
        if(path.EndsWith(".mpd")||mime=="application/dash+xml")return "DASH";
        if(mime=="video/mp2t"||mime=="video/iso.segment"||mime=="audio/iso.segment"||mime=="text/html"||mime.StartsWith("image/"))return "";
        var match=Regex.Match(path,@"\.(mp4|m4v|webm|mov|mkv|avi|ogv|flv|wmv|mp3|m4a|ogg|opus|wav|flac|aac)$");
        if(match.Success)return match.Groups[1].Value.ToUpperInvariant();
        if(mime.StartsWith("video/"))return "Video";
        if(mime.StartsWith("audio/"))return "Audio";
        return media?"Media":"";
    }
    internal static string Key(Uri uri,string kind){
        if(kind=="Vimeo")return "vimeo/"+Regex.Match(uri.AbsolutePath,@"\d+").Value;
        if(kind=="YouTube"&&uri.Host.EndsWith("youtube-nocookie.com"))return "video/"+uri.AbsolutePath.Split('/').Last();
        return Engine.Key(uri.AbsoluteUri,Engine.IsPlaylistLink(uri.AbsoluteUri));
    }
    public static bool IsPage(string url){
        Uri u;
        if(!Uri.TryCreate(url,UriKind.Absolute,out u)||!Web(u)||Engine.IsPlaylistLink(url)||Kind(u)!="")return false;
        string h=u.IdnHost.ToLowerInvariant();
        return !new[]{"youtube.com","youtu.be","vimeo.com","instagram.com","tiktok.com","twitch.tv","facebook.com","x.com","twitter.com","soundcloud.com","reddit.com","dailymotion.com"}.Any(host=>Domain(h,host));
    }
    static string Attr(HtmlNode n,string key){return WebUtility.HtmlDecode(n.GetAttributeValue(key,"")).Trim();}
    internal static string InlineTitle(string html,string source){
        try{
            var doc=new HtmlDocument{OptionMaxNestedChildNodes=64};
            doc.LoadHtml(html);
            foreach(var n in doc.DocumentNode.Descendants()){
                if(n.Name!="iframe"&&n.Name!="video"&&n.Name!="audio"&&n.Name!="embed"&&n.Name!="source")continue;
                if(LinkSpec.Address(Attr(n,"src"))==source||LinkSpec.Address(Attr(n,"data-src"))==source)return Attr(n,"title");
            }
        }catch(Exception){/* Malformed pasted markup is still usable as a URL. */}
        return "";
    }
    internal static Discovery Html(string source,string html,Uri location=null){
        var result=new Discovery(source);
        var doc=new HtmlDocument{OptionAutoCloseOnEnd=true,OptionMaxNestedChildNodes=240};
        doc.LoadHtml(html);
        var basis=location??new Uri(source);
        result.DocumentUrl=basis.AbsoluteUri;
        var nodes=doc.DocumentNode.Descendants().Where(x=>x.NodeType==HtmlNodeType.Element).Take(40000).ToArray();
        result.Incomplete=nodes.Length>=40000;
        result.Scripted=nodes.Any(n=>n.Name=="script"||n.Name=="iframe"||n.Name=="video");
        var title=nodes.FirstOrDefault(n=>n.Name=="title");
        var social=nodes.FirstOrDefault(n=>n.Name=="meta"&&
            (Attr(n,"property").Equals("og:title",StringComparison.OrdinalIgnoreCase)||Attr(n,"name").Equals("twitter:title",StringComparison.OrdinalIgnoreCase))&&Attr(n,"content")!="");
        if(social!=null)result.Title=Attr(social,"content");
        else if(title!=null)result.Title=WebUtility.HtmlDecode(title.InnerText).Trim();
        var b=nodes.FirstOrDefault(n=>n.Name=="base"&&n.Attributes["href"]!=null);
        Uri alt;
        if(b!=null&&Uri.TryCreate(basis,Attr(b,"href"),out alt)&&Web(alt))basis=alt;
        foreach(var n in nodes){
            if(result.Items.Count>=150)break;
            string label=Attr(n,"title");
            if(n.Name=="video"||n.Name=="audio"||n.Name=="source"&&n.ParentNode!=null&&(n.ParentNode.Name=="video"||n.ParentNode.Name=="audio")){
                foreach(var a in new[]{"src","data-src","data-lazy-src"})result.Add(Attr(n,a),"Player",label,true,Attr(n,"type"),basis);
            }else if(n.Name=="iframe"||n.Name=="embed"||n.Name=="object"){
                foreach(var a in new[]{"src","data-src","data-lazy-src","data-original","data","data-embed-src","data-player-src"})result.Add(Attr(n,a),"Embed",label,false,"",basis);
            }else if(n.Name=="meta"){
                string key=(Attr(n,"property")+" "+Attr(n,"name")+" "+Attr(n,"itemprop")).Trim().ToLowerInvariant();
                if(Regex.IsMatch(key,@"^(og:video(:url|:secure_url)?|twitter:player(:stream)?|contenturl|embedurl)$"))
                    result.Add(Attr(n,"content"),"Page metadata",label,key=="contenturl"||key=="twitter:player:stream","",basis);
            }else if(n.Name=="script"){
                string body=n.InnerText;
                if(body.Length>500000)continue;
                foreach(Match idMatch in Regex.Matches(body,@"(?i)[""'](?:vimeoId|vimeo_id)[""']\s*:\s*[""']?(\d{1,14})\b",RegexOptions.None,TimeSpan.FromMilliseconds(200))){
                    result.Add("https://player.vimeo.com/video/"+idMatch.Groups[1].Value,"Vimeo player",label);
                }
                foreach(Match m in Regex.Matches(body,@"(?i)[""']?(contentUrl|embedUrl|file|src|videoUrl|streamUrl|hls|dash|manifestUrl|vimeoUrl|vimeo_url|playerUrl|player_url|embed_url)[""']?\s*:\s*[""']([^""'<>\r\n]{1,8192})[""']",RegexOptions.None,TimeSpan.FromMilliseconds(300))){
                    string value=WebUtility.HtmlDecode(m.Groups[2].Value.Replace(@"\/","/").Replace(@"\u0026","&").Replace(@"\u003d","="));
                    result.Add(value,"Player data",label,m.Groups[1].Value.Equals("contentUrl",StringComparison.OrdinalIgnoreCase),"",basis);
                }
            }else if(n.Name=="a"&&Regex.IsMatch(Attr(n,"href"),@"(?i)\.(?:mp4|webm|m3u8|mpd|m4v|mov|mkv)(?:[?#]|$)")){
                result.Add(Attr(n,"href"),"Linked media",label,false,"",basis);
            }else if(n.Name=="link"&&Attr(n,"as")=="video"){
                result.Add(Attr(n,"href"),"Preloaded video",label,true,Attr(n,"type"),basis);
            }
            foreach(var attr in new[]{"data-video-url","data-video-src","data-embed-url","data-hls","data-file","data-mp4","data-dash","data-stream-url","data-player-url","data-lazy-video"})
                if(n.Attributes[attr]!=null)result.Add(Attr(n,attr),"Player data",label,false,"",basis);
            var vimeo=Attr(n,"data-vimeo-url");
            if(vimeo!="")result.Add(vimeo,"Vimeo player",label,false,"",basis);
            var id=Attr(n,"data-vimeo-id");
            if(Regex.IsMatch(id,@"^\d{1,14}$"))result.Add("https://player.vimeo.com/video/"+id,"Vimeo player",label);
        }
        // Plain video links are a fallback. Related links must not compete with an actual player.
        if(result.Items.Count==0){
            foreach(var anchor in nodes.Where(n=>n.Name=="a"&&n.Attributes["href"]!=null)){
                if(result.Items.Count>=150)break;
                result.Add(Attr(anchor,"href"),"Linked media",Attr(anchor,"title"),false,"",basis);
            }
        }
        if(result.Items.Count>0){
            var best=result.Items.OrderByDescending(x=>x.Score).First();
            foreach(var hit in result.Items)hit.Selected=hit==best&&hit.Score>0;
        }
        if(result.Items.Count==0)result.Message="No video in the page source. Open the browser scan and press Play.";
        return result;
    }
    internal static Task<Discovery> Read(string url,CancellationToken cancel){
        return Task.Run(()=>{
            var result=new Discovery(url);
            string kind=Kind(new Uri(url));
            if(kind!=""||Engine.IsPlaylistLink(url)){
                result.Add(url,"Direct link");
                result.Message="This link can go straight to Downverse.";
                return result;
            }
            try{
                using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancel)){
                    timeout.CancelAfter(12500);
                    Uri original=new Uri(url),current=original;
                    for(int redirects=0;redirects<=5;redirects++){
                        timeout.Token.ThrowIfCancellationRequested();
                        var request=(HttpWebRequest)WebRequest.Create(current);
                        request.UserAgent="Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/132.0 Safari/537.36 Downverse/10.0";
                        request.Accept="text/html,application/xhtml+xml,*/*;q=0.7";
                        request.Timeout=8500;request.ReadWriteTimeout=6500;
                        request.AllowAutoRedirect=false;request.AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate;
                        using(timeout.Token.Register(request.Abort))
                        using(var response=(HttpWebResponse)request.GetResponse()){
                            if((int)response.StatusCode>=300&&(int)response.StatusCode<400){
                                Uri redirect;
                                if(!Uri.TryCreate(current,response.Headers["Location"],out redirect)||!Allowed(redirect,original))break;
                                current=redirect;continue;
                            }
                            string type=response.ContentType.ToLowerInvariant();
                            if(Kind(current,false,type)!=""){
                                result.Add(current.AbsoluteUri,"Direct link","",false,type);return result;
                            }
                            if(!type.Contains("html")&&!type.StartsWith("text/plain")&&type!="")break;
                            const int MaxBytes=2*1024*1024;
                            using(var stream=response.GetResponseStream())
                            using(var data=new MemoryStream()){
                                var buffer=new byte[16384];int n;
                                while(data.Length<MaxBytes&&(n=stream.Read(buffer,0,buffer.Length))>0){
                                    timeout.Token.ThrowIfCancellationRequested();data.Write(buffer,0,n);
                                }
                                Encoding encoding=Encoding.UTF8;
                                if(type.Contains("charset="))try{encoding=Encoding.GetEncoding(response.CharacterSet);}catch{}
                                var page=Html(url,encoding.GetString(data.ToArray()),current);
                                if(data.Length>=MaxBytes){page.Incomplete=true;page.Message="Large page. Browser scan can find additional players.";}
                                return page;
                            }
                        }
                    }
                }
            }catch(Exception){cancel.ThrowIfCancellationRequested();}
            result.Message="Page scan unavailable. Try the browser scan or let yt-dlp handle the original link.";
            return result;
        },cancel);
    }
}
}
