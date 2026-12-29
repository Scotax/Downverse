using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows.Threading;
using System.Threading;
using System.Diagnostics;
using System.Windows.Interop;
using System.Web.Script.Serialization;
using Microsoft.Web.WebView2.Wpf;
using Microsoft.Web.WebView2.Core;

namespace Drift {
// Observe media only inside Downverse. Automatic scans have their own muted, private profile.
sealed class Playback : IDisposable {
    public readonly WebView2 View;
    readonly string root;
    readonly Discovery page;
    readonly Action<string> status;
    readonly bool remember;
    public bool FollowNavigation;
    bool automatic,ready;
    int pending,inspected;
    readonly Stopwatch quiet=Stopwatch.StartNew();
    // A single public page can create its player after the initial HTML loads.
    // Give related requests time to arrive and only return a settled result.
    public static async Task<Discovery> Resolve(string root,Discovery original,CancellationToken cancel){
        cancel.ThrowIfCancellationRequested();
        var live=new Discovery(original.Source){Title=original.Title,DocumentUrl=original.DocumentUrl};
        try{
            using(var surface=new HwndSource(new HwndSourceParameters("Downverse player preview"){WindowStyle=0,Width=960,Height=540}))
            using(var watcher=new Playback(root,live,text=>{})){
                watcher.automatic=true;
                surface.RootVisual=watcher.View;
                try{
                    var timer=Stopwatch.StartNew();
                    var start=watcher.Start();
                    while(!start.IsCompleted){
                        if(timer.ElapsedMilliseconds>10000)return original;
                        await Task.Delay(100,cancel);
                    }
                    await start;
                    while(timer.ElapsedMilliseconds<15500){
                        await Task.Delay(200,cancel);
                        if(live.Protected)return live;
                        if(!watcher.ready||watcher.pending!=0||live.Items.Count==0||watcher.quiet.ElapsedMilliseconds<2300)continue;
                        await watcher.ReadPlayers();
                        cancel.ThrowIfCancellationRequested();
                        if(watcher.ready&&!watcher.reading&&watcher.pending==0&&watcher.quiet.ElapsedMilliseconds>=2300){
                            return live;
                        }
                    }
                    if(live.Items.Count>0){live.Incomplete=true;return live;}
                }finally{surface.RootVisual=null;}
            }
        }catch(OperationCanceledException){throw;}
        catch(Exception){cancel.ThrowIfCancellationRequested();} // The normal preview remains available without WebView2.
        return original;
    }
    async Task InspectIndex(CoreWebView2WebResourceResponseView response,Candidate hit,int generation){
        pending++;
        try{
            long length;
            if(response.Headers.Contains("Content-Length")&&long.TryParse(response.Headers.GetHeader("Content-Length"),out length)&&length>262144)return;
            using(var stream=await response.GetContentAsync()){
                if(stream==null||closed||generation!=navigation)return;
                // WebView2's COM stream accepts reads only at buffer offset zero.
                var chunk=new byte[8192];
                using(var index=new MemoryStream()){
                    int n;
                    while((n=stream.Read(chunk,0,chunk.Length))>0){
                        if(index.Length+n>262144)return;
                        index.Write(chunk,0,n);
                    }
                    page.ReadManifest(hit,System.Text.Encoding.UTF8.GetString(index.GetBuffer(),0,(int)index.Length));
                }
                if(page.Protected){poll.Stop();status(page.Message);}
                else if(hit.Variants.Count>0)status("Found a video with multiple quality options.");
            }
        }catch(Exception){/* Unconfirmed relationships stay available in Review. */}
        finally{pending--;}
    }
    public event Action<Uri> LocationChanged;
    public static readonly string ProfileRoot=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Drift");
    readonly DispatcherTimer poll=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1.3)};
    bool closed,reading;
    static bool initialized;
    int navigation;
    static readonly JavaScriptSerializer json=new JavaScriptSerializer{MaxJsonLength=1500000};
    public Playback(string root,Discovery page,Action<string> status,bool remember=false){
        this.remember=remember;
        if(!initialized){
            CoreWebView2Environment.SetLoaderDllFolderPath(DetectorRuntime.Loader(root));
            initialized=true;
        }
        this.root=root;this.page=page;this.status=status;
        View=new WebView2{AllowExternalDrop=false};
        poll.Tick+=async(s,e)=>await ReadPlayers();
    }
    public static async Task ClearSites(string root){
        // Clear the normal WebView2 profile through the browser's own API.
        using(var surface=new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("Clear Downverse site data"){WindowStyle=0,Width=1,Height=1}))
        using(var cleaner=new Playback(root,null,text=>{},true)){
            surface.RootVisual=cleaner.View;
            try{
                await cleaner.Start();
                await cleaner.View.CoreWebView2.Profile.ClearBrowsingDataAsync();
            }finally{surface.RootVisual=null;}
        }
    }
    internal bool BlockerActive {get;private set;}
    public event Action<string> BlockerStatus;
    static readonly SemaphoreSlim installLock=new SemaphoreSlim(1);
    static readonly HashSet<string> unpacked=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    const string blockerVersion="2026.1228.1533";
    // Only load the bundled, pinned Edge extension. No user-supplied extension paths.
    static string UnpackBlocker(string root){
        string folder=Path.Combine(root,"browser","uBOL-"+blockerVersion);
        if(unpacked.Contains(folder))return folder;
        using(var stream=typeof(Playback).Assembly.GetManifestResourceStream("ubol.zip"))
        using(var zip=new System.IO.Compression.ZipArchive(stream)){
            foreach(var entry in zip.Entries){
                if(entry.Name=="")continue;
                var path=Path.GetFullPath(Path.Combine(folder,entry.FullName));
                if(!path.StartsWith(folder+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException();
                using(var data=new MemoryStream()){
                    using(var part=entry.Open())part.CopyTo(data);
                    byte[] bytes=data.ToArray();
                    if(File.Exists(path)&&File.ReadAllBytes(path).SequenceEqual(bytes))continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    File.WriteAllBytes(path,bytes);
                }
            }
        }
        unpacked.Add(folder);
        return folder;
    }
    async Task InstallBlocker(CoreWebView2 web){
        await installLock.WaitAsync();
        try{
            if(closed)return;
            var folder=await Task.Run(()=>UnpackBlocker(root));
            if(closed)return;
            var profile=web.Profile;
            var idFile=folder+"-saved.id";
            string id=File.Exists(idFile)?File.ReadAllText(idFile):"";
            var installed=await profile.GetBrowserExtensionsAsync();
            var existing=installed.FirstOrDefault(x=>x.Id==id&&x.Name=="uBlock Origin Lite");
            if(existing==null){
                existing=await profile.AddBrowserExtensionAsync(folder);
                File.WriteAllText(idFile,existing.Id);
            }
            BlockerActive=existing.IsEnabled;
        }catch(Exception e){Debug.WriteLine(e.Message);}
        finally{installLock.Release();}
    }
    public async Task Start(){
        var path=Path.Combine(root,"browser",automatic?"PlayerPreview":remember?"SavedSites":"Profile");
        CoreWebView2Environment env=null;
        bool extensions=remember&&!automatic;
        try{
            var config=new CoreWebView2EnvironmentOptions{AreBrowserExtensionsEnabled=extensions};
            env=await CoreWebView2Environment.CreateAsync(null,path,config);
        }catch(Exception){extensions=false;}
        if(env==null)env=await CoreWebView2Environment.CreateAsync(null,path);
        if(closed)return;
        var opts=env.CreateCoreWebView2ControllerOptions();
        opts.IsInPrivateModeEnabled=!remember;
        await View.EnsureCoreWebView2Async(env,opts);
        if(closed)return;
        var web=View.CoreWebView2;
        if(web.Profile.IsInPrivateModeEnabled==remember)throw new Exception("Could not set the requested browser privacy mode.");
        if(automatic)web.IsMuted=true;
        web.Settings.IsPasswordAutosaveEnabled=false;
        web.Settings.IsGeneralAutofillEnabled=false;
        web.Settings.IsWebMessageEnabled=false;
        web.Settings.AreHostObjectsAllowed=false;
        web.Settings.AreDefaultScriptDialogsEnabled=false;
        web.Settings.AreDevToolsEnabled=false;
        web.Settings.AreDefaultContextMenusEnabled=false;
        web.NewWindowRequested+=(s,e)=>e.Handled=true;
        web.LaunchingExternalUriScheme+=(s,e)=>e.Cancel=true;
        web.DownloadStarting+=(s,e)=>e.Cancel=true;
        web.PermissionRequested+=(s,e)=>e.State=CoreWebView2PermissionState.Deny;
        web.BasicAuthenticationRequested+=(s,e)=>e.Cancel=true;
        if(page==null)return;
        if(!automatic){
            if(extensions)await InstallBlocker(web);
            if(closed)return;
            if(BlockerStatus!=null)BlockerStatus(!remember?"uBlock Lite · Off in Private":BlockerActive?"uBlock Origin Lite · On":"uBlock Lite · Unavailable");
        }
        string lastPage="";
        web.SourceChanged+=(s,e)=>{
            Uri uri;
            if(closed||!Uri.TryCreate(web.Source,UriKind.Absolute,out uri)||!Detect.Web(uri))return;
            string next=uri.GetLeftPart(UriPartial.Query);
            if(FollowNavigation&&!e.IsNewDocument&&lastPage!=""&&lastPage!=next&&!page.Protected){
                navigation++;inspected=0;page.Items.Clear();page.Incomplete=false;page.Message="";page.Title="";
                status("Checking the current page…");
            }
            lastPage=next;
            page.DocumentUrl=uri.GetLeftPart(UriPartial.Path);
            if(LocationChanged!=null)LocationChanged(uri);
        };
        web.NavigationStarting+=(s,e)=>{
            Uri uri;
            if(!Uri.TryCreate(e.Uri,UriKind.Absolute,out uri)||!Detect.Web(uri)){e.Cancel=true;return;}
            if(automatic){
                var original=new Uri(page.Source);
                if(!Detect.Allowed(uri,original)||uri.GetLeftPart(UriPartial.Authority)!=original.GetLeftPart(UriPartial.Authority)){
                    e.Cancel=true;return;
                }
                ready=false;page.Items.Clear();quiet.Restart();
            }
            if(FollowNavigation){ready=false;page.Items.Clear();page.Protected=false;page.Incomplete=false;page.Message="";page.Title="";}
            navigation++;inspected=0;poll.Stop();status("Opening "+uri.Host+"…");
        };
        web.DocumentTitleChanged+=(s,e)=>{
            if(!closed&&FollowNavigation&&ready&&!page.Protected)page.UpdateTitle(web.DocumentTitle);
        };
        web.NavigationCompleted+=async(s,e)=>{
            if(closed)return;
            if(FollowNavigation||String.IsNullOrWhiteSpace(page.Title))page.UpdateTitle(web.DocumentTitle);
            if(!e.IsSuccess){status("Page could not load. Check the link and connection.");return;}
            status("Press Play to find media loaded by the player.");
            int version=navigation;
            poll.Start();await ReadPlayers();
            if(version==navigation){ready=true;quiet.Restart();}
        };
        web.WebResourceResponseReceived+=async(s,e)=>{
            if(closed||page.Protected||page.Items.Count>=150)return;
            try{
                var response=e.Response;
                if(response.StatusCode<200||response.StatusCode>=300||e.Request.Method!="GET")return;
                Uri uri;
                if(!Uri.TryCreate(e.Request.Uri,UriKind.Absolute,out uri)||!Detect.Web(uri))return;
                string type=response.Headers.Contains("Content-Type")?response.Headers.GetHeader("Content-Type"):"";
                string kind=Detect.Kind(uri,false,type);
                if(kind=="")return;
                int before=page.Items.Count;
                page.Add(uri.AbsoluteUri,"Playback request","",false,type);
                if(before!=page.Items.Count){quiet.Restart();status("Playback media found. Review the links when ready.");}
                if(kind=="HLS"&&inspected<16){
                    var hit=page.Items.FirstOrDefault(i=>i.Url==uri.AbsoluteUri);
                    if(hit!=null){
                        hit.Kind="HLS";hit.SetPageName(page.Title);
                        inspected++;
                        await InspectIndex(response,hit,navigation);
                    }
                }
            }catch(System.Runtime.InteropServices.COMException){}
            catch(InvalidOperationException){/* The view can close during a response. */}
        };
        web.Navigate(page.Source);
    }
    // Read player elements and visible episode headings, never credentials or request headers.
    const string Players=@"(() => {
        const out = [];
        const scopes = [document];
        for (let index = 0; index < scopes.length && index < 24 && out.length < 120; index++) {
          const root = scopes[index];
          for (const el of Array.from(root.querySelectorAll('*')).slice(0, 4000)) {
            if (scopes.length >= 24) break;
            if (el.shadowRoot) scopes.push(el.shadowRoot);
            if (el.tagName === 'IFRAME') {
              try { if (el.contentDocument) scopes.push(el.contentDocument); } catch {}
            }
          }
          for (const el of root.querySelectorAll('video,audio,video source,audio source,iframe,embed,object,[data-vimeo-id],[data-vimeo-url],[data-video-src],[data-player-url],[data-embed-url],[data-stream-url]')) {
            if (el.mediaKeys) return null;
            const media = /^(VIDEO|AUDIO|SOURCE)$/.test(el.tagName);
            const data=el.dataset;
            const values=[el.currentSrc,el.src,el.data,data.src,data.lazySrc,data.videoSrc,data.playerUrl,data.embedUrl,data.streamUrl,data.vimeoUrl];
            if (/^\d{1,14}$/.test(data.vimeoId)) values.push('https://player.vimeo.com/video/'+data.vimeoId);
            for (const src of values) {
              if (!src || typeof src !== 'string' || src.length > 8192) continue;
              try {
                const u = new URL(src, el.baseURI);
                if (/^https?:$/.test(u.protocol)) out.push([u.href,media?'media':'frame',(el.title || '').slice(0,100)]);
              } catch {}
              if (out.length >= 120) break;
            }
            if (out.length >= 120) break;
          }
        }
        for (const h of Array.from(document.querySelectorAll('h1,h2,h3,[role=heading]')).slice(0,40)) {
          if (h.closest('a,nav,aside,form') || !h.getClientRects().length) continue;
          const text=(h.innerText || '').trim().replace(/\s+/g,' ');
          if (/^(episode|ep\.?)\s*#?\d{1,5}\s*[:–—-]/i.test(text) && text.length <= 120)
            out.push(['','heading',text]);
        }
        return out;
    })()";
    internal async Task ReadPlayers(){
        if(closed||reading||page.Protected||View.CoreWebView2==null)return;
        int start=navigation;
        reading=true;
        try{
            string raw=await View.CoreWebView2.ExecuteScriptAsync(Players);
            if(closed||navigation!=start)return;
            if(raw=="null"){
                page.Block();poll.Stop();status(page.Message);return;
            }
            int before=page.Items.Count;
            var results=json.Deserialize<string[][]>(raw);
            if(results==null)return;
            if(Candidate.PageName(page.Title,page.DocumentUrl)=="")page.UpdateTitle(View.CoreWebView2.DocumentTitle);
            page.RefineEpisodeTitle(results.Where(i=>i!=null&&i.Length==3&&i[1]=="heading").Select(i=>i[2]));
            int links=0;
            foreach(var item in results)if(item!=null&&item.Length==3&&item[1]!="heading"){
                links++;
                page.Add(item[0],"Browser player",item[2],item[1]=="media");
            }
            if(links>=120)page.Incomplete=true;
            if(before!=page.Items.Count){quiet.Restart();status("Players found. Press Play for additional media.");}
        }catch(Exception){if(!closed)status("Watching for playback requests…");}
        finally{reading=false;}
    }
    // A short-lived chooser. Do not expose host objects or listen for page messages.
    const string ShowPick=@"(() => {
        const name='__downversePick';
        const state={buttons:[],choice:null};
        window[name]=state;
        for(const el of document.querySelectorAll('video,audio,iframe,embed,object,a[href]')){
            if (el.mediaKeys) return -1;
            const tag=el.tagName;
            const media=tag==='VIDEO'||tag==='AUDIO';
            const link=tag==='A';
            const src=link?el.href:(el.currentSrc||el.src||el.data||el.dataset.src||el.querySelector('source[src]')?.src||'');
            if(link&&!/\.(mp4|webm|mov|m3u8|mpd|m4v|mkv|mp3|m4a)([?#]|$)|youtu\.be\/|youtube\.com\/(watch|embed)|vimeo\.com\/(video\/)?\d/i.test(src))continue;
            const r=el.getBoundingClientRect();
            if(r.width<24||r.height<10||getComputedStyle(el).visibility!=='visible')continue;
            if(!link&&!media&&(r.width<140||r.height<75))continue;
            const b=document.createElement('button');
            b.type='button';b.dataset.downversePick='1';
            b.textContent='Select '+(media?tag.toLowerCase():link?'link':'player')+' '+(state.buttons.length+1);
            b.style.cssText='all:initial;position:absolute;z-index:2147483647;cursor:pointer;background:#473ac9;color:white;border:2px solid white;border-radius:8px;box-shadow:0 2px 10px #0006;padding:9px 14px;font:600 14px system-ui;left:'+(scrollX+r.left+4)+'px;top:'+(scrollY+r.top+4)+'px';
            b.onclick=e=>{e.preventDefault();e.stopPropagation();
                state.choice=[el.mediaKeys?'protected':media?'media':link?'link':'frame',String(src).slice(0,16000),(el.title||'').slice(0,96)];
                for(const x of state.buttons)x.remove();
            };
            document.documentElement.appendChild(b);
            state.buttons.push(b);
            if(state.buttons.length>=80)break;
        }
        return state.buttons.length;
    })()";
    const string ClearPick=@"(() => {
        document.querySelectorAll('button[data-downverse-pick]').forEach(b=>b.remove());
        delete window.__downversePick;
    })()";
    public bool Picking {get;private set;}
    public bool Choose(string raw,string label,bool media){
        if(page==null||closed||page.Protected)return false;
        string url=LinkSpec.Address(raw??"");
        Uri uri;
        if(!Uri.TryCreate(url,UriKind.Absolute,out uri)||!Detect.Allowed(uri,new Uri(page.Source)))return false;
        string kind=Detect.Kind(uri,media);
        var key=Detect.Key(uri,kind);
        var hit=page.Items.FirstOrDefault(x=>x.Key==key||x.Url==uri.AbsoluteUri);
        if(hit==null){
            if(kind=="")return false;
            page.Add(uri.AbsoluteUri,uri.AbsoluteUri==page.Source?"Direct link":"Manual pick",label,media);
            hit=page.Items.FirstOrDefault(x=>x.Key==key);
        }
        if(hit==null)return false;
        foreach(var h in page.Items)h.Selected=h==hit;
        return true;
    }
    public async Task<bool> PickPlayer(){
        if(closed||page.Protected||View.CoreWebView2==null)return false;
        if(Picking){Picking=false;return false;}
        int version=navigation;
        Picking=true;
        try{
            string n=await View.CoreWebView2.ExecuteScriptAsync(ShowPick);
            if(closed||version!=navigation)return false;
            if(n=="-1"){page.Block();status(page.Message);return false;}
            if(n=="0"){status("No visible player. Press Play or add a media URL.");return false;}
            status("Click a purple Select button on the page.");
            for(int i=0;i<180&&Picking;i++){
                await Task.Delay(250);
                if(closed||!Picking||version!=navigation||page.Protected)return false;
                var result=await View.CoreWebView2.ExecuteScriptAsync("window.__downversePick?.choice || null");
                if(closed||!Picking||version!=navigation||page.Protected)return false;
                if(result=="null")continue;
                var data=json.Deserialize<string[]>(result);
                if(data==null||data.Length!=3)break;
                if(data[0]=="protected"){page.Block();status(page.Message);return false;}
                if(Choose(data[1],data[2],data[0]=="media"))return true;
                status("No direct link on this player. Press Play, then select a stream in the list.");
                return false;
            }
            status("Selection ended. Choose Pick on page to try again.");
        }catch(Exception){if(!closed)status("Could not select a player here. Try the list or add a media URL.");}
        finally{
            Picking=false;
            if(!closed&&version==navigation)RemovePicker();
        }
        return false;
    }
    async void RemovePicker(){
        try{await View.CoreWebView2.ExecuteScriptAsync(ClearPick);}catch(Exception){}
    }
    public void Dispose(){
        if(closed)return;
        closed=true;poll.Stop();View.Dispose();
    }
}
}
