using System;
using System.Linq;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Controls;
using System.Collections.Generic;
namespace Drift {
partial class Tests {
    static void DetectorChecks(){
        Check(Engine.FileBusy("[WinError 32]")&&!Engine.FileBusy("HTTP Error 403"),"only retry transient local file locks");
        int bad,dup;
        var parsed=Engine.Parse("www.example.org/music/video\n//vimeo.com/12345678\nhttps://example.org/view?a=1&amp;b=2\nfile:///C:/abc",out bad,out dup);
        Check(parsed.Count==3&&bad==1&&parsed.First().StartsWith("https://")&&parsed.Last().Contains("&b=2"),"scheme-less public links and HTML escapes");
        Check(Engine.Parse("<iframe src='//player.vimeo.com/video/300?title=1&amp;byline=1'></iframe>",out bad,out dup).Single()=="https://player.vimeo.com/video/300?title=1&byline=1","pasted HTML player embed code");
        var doc=Detect.Html("https://site.example/watch",@"
            <title>Lecture &amp; slides</title><base href='/course/'/>
            <iframe data-src='//player.vimeo.com/video/12345678?title=0&amp;byline=0'></iframe>
            <div data-vimeo-id='12345678'></div>
            <video><source src='lesson.mp4' type='video/mp4'></video>
            <meta property='og:video:secure_url' content='https://media.example/demo.webm'>
            <script type='application/ld+json'>{""embedUrl"":""https:\/\/www.youtube.com\/embed\/abc123""}</script>
            <script>const x={file: 'https://cdn.example/main.m3u8',dash:'https://cdn.example/main.mpd'};</script>
            <img data-src='bad.png'><iframe src='https://ads.example/'></iframe>");
        Check(doc.Title=="Lecture & slides"&&doc.Items.Count==6,"HTML, lazy iframe, metadata, structured data, HLS and DASH");
        Check(doc.Items.Count(x=>x.Kind=="Vimeo")==1&&doc.Items[0].Url.EndsWith("?title=0&byline=0"),"Vimeo IDs deduplicate across player types");
        Check(doc.Items.Any(x=>x.Url=="https://site.example/course/lesson.mp4"),"base path and relative source resolution");
        var iframe=doc.Items[0];
        var example=Detect.Html("https://courses.example/lesson/5","<iframe src='https://player.vimeo.com/video/54'></iframe><iframe src='https://player.vimeo.com/video/1000000061?controls=0'></iframe>");
        Check(App.MatchingPlayer("https://player.vimeo.com/video/1000000061?autoplay=0&muted=0&controls=0&playsinline=1",example)==example.Items[1]&&
            App.MatchingPlayer("https://player.vimeo.com/video/42",example)==null,"retry matches only the original Vimeo ID despite different player flags");
        var embed=new Entry{Settings=new Options(),Url=iframe.Url,EmbeddingPage="https://site.example/watch?token=private#fragment",CustomTitle="Chapter 7",State="Paused"};
        string command=Engine.Arguments(embed);
        Check(iframe.EmbeddingPage==doc.Source&&command.Contains("--referer")&&command.Contains("https://site.example/")&&!command.Contains("watch")&&!command.Contains("private"),"Vimeo receives the containing site without query, path or fragment");
        Check(Engine.EmbedError("Cannot download embed-only video without embedding URL.")&&
            Engine.ParentPage("https://x:y@example.org/secret",iframe.Url)==""&&Engine.ParentPage("https://site.example/","http://example.org/movie.mp4")==""&&
            Engine.ParentPage("https://site.example/watch?token=private#fragment",iframe.Url)==doc.Source,"embed failure detection and page privacy");
        Check(Engine.CleanTitle("..\\bad: title?")=="bad - title"&&Engine.CleanTitle("CON")=="_CON"&&Engine.CleanTitle(new string('x',200)).Length==96,"custom title safety on Windows");
        a.lib.Queue.Add(embed);var exported=a.Export();a.lib.Queue.Clear();a.ImportQueue(exported);
        Check(a.lib.Queue.Single().EmbeddingPage==doc.Source&&a.lib.Queue.Single().CustomTitle=="Chapter 7","queue import keeps title and clean page");
        a.lib.Queue.Clear();
        var commandLink="https://player.vimeo.com/video/101?autoplay=0&muted=1";
        Click("Home");
        string pasted="[yt-dlp --referer \"https\\://lessons.example/\" --merge-output-format mp4 -o \"Course_01.%(ext)s\" \""+commandLink+"\"]";
        Check(Engine.Parse(pasted,out bad,out dup).Single()==commandLink&&bad==0&&dup==0,"pasted command counts only the media URL");
        var spec=LinkSpec.Read(pasted);
        Check(spec.Page=="https://lessons.example/"&&spec.Title=="Course_01"&&spec.Format=="MP4","parse the page, filename template and MP4 format");
        Check(Engine.Parse(pasted.Replace(commandLink,"Link"),out bad,out dup).Count==0&&bad==1,"placeholder cannot cause the embedding site to be downloaded");
        Check(LinkSpec.Read("yt-dlp --exec anything "+commandLink)==null&&LinkSpec.Read("yt-dlp -o ../name "+commandLink)==null&&
            LinkSpec.Read("yt-dlp --referer https://user:pass@example.org/ "+commandLink)==null,"reject arbitrary options, path templates and credentials");
        string second="yt-dlp.exe --referer='https://two.example/' -o 'Other class.%(ext)s' --merge-output-format=mkv https://media.example/other.mp4";
        var input=(TextBox)a.window.FindName("Links");
        var pageField=(TextBox)a.window.FindName("EmbedPage");
        var nameField=(TextBox)a.window.FindName("CustomTitle");
        input.Text=pasted;
        Check(input.Text==commandLink&&pageField.Text==spec.Page&&nameField.Text==spec.Title&&a.ParentFor(commandLink)==spec.Page,"universal input separates the video and the page");
        Check(((TextBlock)a.window.FindName("Counter")).Text.StartsWith("1 link"),"one request in the download counter");
        Screenshot("command",1254,781);
        input.AppendText(Environment.NewLine+second);
        Check(a.ParentFor(commandLink)==spec.Page&&a.ParentFor("https://media.example/other.mp4")=="https://two.example/"&&
            nameField.Text==""&&pageField.Text=="","sequential command pastes retain separate page associations");
        Click("ClearInput");
        input.Text=pasted.Replace(commandLink,"Link");
        Click("Download");
        Check(a.lib.Queue.Count==0&&((TextBlock)a.window.FindName("Alert")).Text.Length>0,"invalid command leaves queue untouched");
        Click("ClearInput");
        input.Text=commandLink;pageField.Text="https://lessons.example/unit?private=1";
        Check(a.ParentFor(commandLink)=="https://lessons.example/unit","separate fields pair the player with its page");
        Click("ClearInput");
        Check(input.Text==""&&nameField.Text==""&&pageField.Text==""&&a.ParentFor(commandLink)=="","clear resets the paired inputs");
        var autoBox=new TextBox();var autoLabel=new TextBlock();var field=new TitleField(autoBox,autoLabel);
        field.Suggest("Lecture 1: Q&A\n100% 🎬");
        Check(autoBox.Text=="Lecture 1: Q&A 100% 🎬"&&field.Custom==""&&autoLabel.Text.Contains("Auto"),"automatic titles are editable previews, not forced file names");
        autoBox.Text="My class";field.Suggest("New result");
        Check(field.Custom=="My class"&&autoBox.Text==field.Custom,"a late title cannot overwrite manual edits");
        field.SetCustom("");field.Suggest("Playlist");field.Suggest("","Title",true);
        Check(autoBox.Text==""&&field.Custom=="","a single title never becomes a batch prefix");
        Check(Detect.Html("https://site.example/watch","<title>Home</title><meta property='og:title' content='Training &amp; notes'>").Title=="Training & notes","prefer the shared page title when provided");
        input.Text="<iframe title='Unit 9 &amp; review' src='//player.vimeo.com/video/1000000061'></iframe>";
        Check(nameField.Text=="Unit 9 & review"&&((Button)a.window.FindName("CopyTitle")).Visibility==Visibility.Visible,"pasted iframe title is available to copy before network preview");
        Click("ClearInput");
        Check(nameField.Text==""&&((Button)a.window.FindName("CopyTitle")).Visibility==Visibility.Collapsed,"clearing input clears the automatic title and copy action");
        var list=App.ReadCards("url,page,title,format,quality\nhttps://cdn.example/a.mp4,https://courses.example/,\"Lesson, one\",MP4,720p\n"+pasted);
        Check(list.Count==2&&list[0].Title=="Lesson, one"&&list[1].Title=="Course_01","parse CSV and commands into cards");
        a.lib.Smart=false;
        a.UseCards(list.Take(1).ToList(),"");
        Check(nameField.Text=="Lesson, one","a kept card shows its saved custom title");
        nameField.Text="Revised";
        var one=a.CardEditor(null);
        Check(Children<TextBox>(one.content).Last().Text=="Revised","edits to a kept card carry back into the card editor");
        one.box.Close();
        a.UseCards(list,"");var editor=a.CardEditor(null);a.lib.Smart=true;Screenshot("cards",766,646,(FrameworkElement)editor.box.Content);
        Check(editor.apply.Content.ToString()=="Start downloads","download cards render");
        Click("ClearInput");
        var ranked=Detect.Html("https://server.example/","<video src='/ads/test.mp4'></video><div data-stream-url='/master.m3u8'></div><iframe src='https://player.vimeo.com/video/91'></iframe>");
        Check(ranked.Items.Count==3&&ranked.Items.Single(x=>x.Selected).Kind=="Vimeo","prefer embedded player over ads or stream alternatives");
        Check(App.TransferWidth(true,true,1,0,"")==12&&App.TransferWidth(true,true,2,0,"")==8&&App.TransferWidth(true,true,1,1,"")==6&&App.TransferWidth(true,true,1,0,"3")==1,"adaptive fragment budget, limits and retry backoff");
        Check(App.BookmarkAddress("https://example.org/topic?token=private#lesson")=="https://example.org/topic"&&App.BrowserRoot("Study")!=App.BrowserRoot("Work"),"profile separation and bookmark privacy");
        var course=new Course{Name="Systems fundamentals"};
        course.Add("01 - Getting started.mp4");course.Add("02 - Using the console.mp4");course.Add("01 - Getting started.mp4");course.Add("notes.srt");
        course.Lessons[0].Marks.Add(10);course.Lessons[0].Notes="Chapter notes";course.Lessons[0].Watched=true;
        a.lib.Courses.Add(course);
        var copy=Library.Restore(a.lib.Serialize()).Courses.Single();
        Check(copy.Lessons.Count==2&&copy.Lessons[0].Watched&&copy.Lessons[0].Marks.Single()==10&&copy.Lessons[0].Notes=="Chapter notes","course persistence, deduplication and notes");
        var cues=Enumerable.Range(0,24).Select(n=>Tuple.Create(n*10.0,n*10.0+9,"Explain topic "+n+" and its use.")).ToList();
        var summary=App.Highlights(cues);
        Check(summary.Count<10&&summary.Count>=3&&summary.All(t=>cues.Any(c=>c.Item3==t.Item2&&c.Item1==t.Item1)),"extractive summary preserves captions and timestamps");
        var study=a.StudyWindow(course.Lessons[0],0);
        Screenshot("study",1110,690,(FrameworkElement)study.Content);
        var browser=a.BrowserWindow();
        Screenshot("browser",1120,665,(FrameworkElement)browser.Content);
        Check(((DockPanel)browser.Content).Children.OfType<TabControl>().Single().Items.Count==1,"tabbed browser and study workspace render");
        Click("Courses");Screenshot("courses",1254,781);Click("Home");a.lib.Courses.Clear();
        using(var key=new System.Security.Cryptography.RSACryptoServiceProvider(2048)){
            key.PersistKeyInCsp=false;
            var manifest="Downverse-x64 10.1.0.0 "+new string('a',64);
            var signature=key.SignData(System.Text.Encoding.UTF8.GetBytes(manifest),"SHA256");string hash;
            Check(Updater.Verify(manifest,signature,key.ToXmlString(false),out hash).Minor==1&&hash.Length==64,"verify signed local release manifest");
            bool rejected=false;
            try{Updater.Verify(manifest+"x",signature,key.ToXmlString(false),out hash);}catch(InvalidDataException){rejected=true;}
            Check(rejected,"reject modified release manifest");
        }
        var review=a.MakeReview(null,new[]{doc},true);
        Screenshot("review",675,680,(FrameworkElement)review.box.Content);
        Check(review.apply.Content.ToString()=="Start batch","render media review and batch controls");
        var deny=new Discovery("https://public.example/");
        foreach(string raw in new[]{"file:///C:/x.mp4","javascript:bad()","blob:https://public.example/123","https://user:pw@example.org/movie.mp4","https://cdn.example/frag-5.m4s","https://cdn.example/watch.mp4?access_token=private","http://127.0.0.1/secret.mp4","http://192.168.0.1/foo.mp4","http://[::1]/private.mp4","https://cdn.example/key.key","https://cdn.example/segment-57.mp4","https://cdn.example/init.mp4"})
            deny.Add(raw,"test","",true);
        Check(deny.Items.Count==0,"ignore unsafe schemes, credentials, local targets, fragments and signed requests");
        deny.Add("https://cdn.example/stream","test","",false,"video/mp4");
        Check(deny.Items.Count==1&&deny.Items[0].Kind=="Video","MIME recognition of extensionless media");
        deny.Block();deny.Add("https://cdn.example/movie.mp4","test");Check(deny.Items.Count==0,"protected playback clears candidates");
        Check(!Detect.IsPage("https://youtu.be/testing?list=PL123")&&!Detect.IsPage("https://vimeo.com/123456")&&Detect.IsPage("https://example.org/news/1"),"page scans leave direct links and playlists alone");
        Check(Detect.Html("https://site.example/class","<a href='https://vimeo.com/2000000123'>Watch lesson</a>").SingleVideo().Kind=="Vimeo","find a direct player link when no embedded player is present");
        Check(Detect.Html("https://site.example/class","<script type='application/json'>{\"vimeoId\":2000000111}</script>").SingleVideo().Kind=="Vimeo","detect a structured Vimeo ID");
        Check(Candidate.PageName("Harbour Lights Episode 1 English Sub/Dub - Cinema","https://cinema.example/watch/1")=="Harbour Lights - Episode 01","clean episode name without language promo and site branding");
        Check(Candidate.PageName("River Season 2 Episode 11: On the Water","https://films.example/ep11")=="River Season 2 - Episode 11 - On the Water","keep season and episode subtitle");
        var ambiguous=new Discovery("https://course.example/watch"){Title="Lesson Episode 3"};
        ambiguous.RefineEpisodeTitle(new[]{"Episode 1: Intro","Episode 3: Alpha","Episode 3: Beta"});
        Check(ambiguous.Title=="Lesson Episode 3","ignore conflicting or unrelated episode headings");
        var variants=new Discovery("https://course.example/watch");
        variants.Add("https://media.example/manifest.txt","Playback request","",false,"application/vnd.apple.mpegurl");
        variants.Add("https://media.example/low.m3u8","Playback request");
        Check(variants.SingleVideo()==null,"two unverified manifests still need review");
        variants.ReadManifest(variants.Items[0],"#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=200000\nlow.m3u8");
        Check(variants.SingleVideo()==variants.Items[0],"confirmed renditions resolve to the main playlist");
        variants.Add("https://media.example/other.m3u8","Playback request");
        Check(variants.SingleVideo()==null,"unrelated playlists are never merged");
        variants.ReadManifest(variants.Items[1],"#EXTM3U\n#EXT-X-KEY:METHOD=SAMPLE-AES");
        Check(variants.Protected&&variants.Items.Count==0,"protected playlists stop automatic selection");
        var only=Detect.Html("https://courses.example/watch?token=private","<video src='/ads/intro.mp4'></video><iframe data-player-src='//player.vimeo.com/video/1000000123'></iframe>");
        Check(only.SingleVideo()!=null&&only.SingleVideo().Kind=="Vimeo"&&only.SingleVideo().EmbeddingPage=="https://courses.example/watch","resolve one clear player and omit the private page query");
        Check(example.SingleVideo()==null&&deny.SingleVideo()==null&&ranked.SingleVideo()==null,"ask for a choice when multiple videos or alternate streams remain");
        Check(Detect.Html("https://site.example/","<video src='/promos/preview.mp4'></video>").SingleVideo()==null&&
            Detect.Html("https://site.example/","<video src='/movie.mp4?token=private'></video>").SingleVideo()==null&&
            Detect.Html("https://site.example/","<iframe src='https://www.youtube.com/embed/abcdefg?list=PLabc'></iframe>").SingleVideo()==null,"never auto-pick previews, signed media or nested playlists");
        var original=new List<string>{doc.Source,"https://site.example/course/lesson.mp4","https://youtube.com/playlist?list=PLabc"};
        doc.Items.ForEach(i=>i.Selected=false);
        Check(App.MergeSelection(original,new[]{doc})==String.Join(Environment.NewLine,original),"no picks retains original batch");
        doc.Items[0].Selected=doc.Items[1].Selected=true;
        string batch=App.MergeSelection(original,new[]{doc});
        Check(batch.Split('\n').Length==3&&batch.Contains("playlist?list=PLabc")&&!batch.Contains("/watch"),"mixed batch preserves playlists and removes duplicate media");
    }
    static string Visit(string data,string url,bool remember){
        var page=new Discovery(url);
        using(var source=new HwndSource(new HwndSourceParameters("Profile test"){WindowStyle=0,Width=780,Height=460}))
        using(var player=new Playback(data,page,x=>{},remember)){
            source.RootVisual=player.View;
            var start=player.Start();
            Wait(()=>start.IsCompleted);start.GetAwaiter().GetResult();
            Wait(()=>page.Items.Any(x=>x.From=="Browser player"));
            source.RootVisual=null;
            return page.Items.First(x=>x.From=="Browser player").Url;
        }
    }
    static int BrowserTest(string url,string data){
        var pending=Detect.Read(url+"lab.html",CancellationToken.None);
        Wait(()=>pending.IsCompleted);
        var doc=pending.GetAwaiter().GetResult();
        Check(doc.Items.Count==0,"no discoverable static video before playback");
        string state="";
        using(var source=new HwndSource(new HwndSourceParameters("Offscreen playback test"){WindowStyle=0,Width=780,Height=460}))
        using(var player=new Playback(data,doc,x=>{state=x;Console.WriteLine(x);})){
            source.RootVisual=player.View;
            var started=player.Start();
            Wait(()=>started.IsCompleted);started.GetAwaiter().GetResult();
            Check(player.View.CoreWebView2.Profile.IsInPrivateModeEnabled,"isolated playback browser");
            Wait(()=>doc.Items.Any(i=>i.Url==url+"resource")||state.StartsWith("Page could not"));
            Check(doc.Items.Any(i=>i.Url==url+"resource"&&i.From=="Playback request"),"playback-only network URL detected by content type");
            Wait(()=>doc.Items.Any(i=>i.Url.EndsWith("/late.webm")));
            Check(doc.Items.Any(i=>i.Url.EndsWith("/late.webm")&&i.From=="Browser player"),"dynamically inserted video element");
            Wait(()=>doc.Items.Any(i=>i.Url.EndsWith("/shadow.mp4")));
            Check(doc.Items.Any(i=>i.Url.EndsWith("/shadow.mp4")&&i.From=="Browser player"),"open shadow-root player detection");
            Check(!doc.Items.Any(i=>i.Url.Contains("private")),"authenticated query excluded from browser scan");
            source.RootVisual=null;
        }
        var live=new Discovery(url+"dynamic.html");
        using(var surface=new HwndSource(new HwndSourceParameters("Dynamic page test"){WindowStyle=0,Width=720,Height=420}))
        using(var watch=new Playback(data,live,x=>{}){FollowNavigation=true}){
            surface.RootVisual=watch.View;
            var loaded=watch.Start();Wait(()=>loaded.IsCompleted);loaded.GetAwaiter().GetResult();
            Wait(()=>live.SingleVideo()!=null);
            Check(live.SingleVideo().Url=="https://player.vimeo.com/video/2000000033"&&live.SingleVideo().EmbeddingPage==live.Source&&live.Title=="Live player","automatically recognize a single late player and its containing page");
            var web=watch.View.CoreWebView2;
            web.Navigate(url+"choose.html");
            Wait(()=>live.Title=="Manual lesson"&&live.Items.Count>=2);
            Check(live.Items.All(h=>h.EmbeddingPage==url+"choose.html")&&web.CanGoBack,"manual browser follows the current page and discards the previous player");
            var pick=watch.PickPlayer();
            var click=web.ExecuteScriptAsync("document.querySelectorAll('[data-downverse-pick]')[1].click()");
            Wait(()=>click.IsCompleted&&pick.IsCompleted);
            Check(pick.GetAwaiter().GetResult()&&live.Items.Single(h=>h.Selected).Url==url+"second.mp4","pick a specific on-page player when several are visible");
            var other=watch.PickPlayer();
            var choose=web.ExecuteScriptAsync("document.querySelectorAll('[data-downverse-pick]')[2].click()");
            Wait(()=>choose.IsCompleted&&other.IsCompleted);
            Check(other.GetAwaiter().GetResult()&&live.Items.Single(h=>h.Selected).Url==url+"third.mp4","pick a linked video missing from automatic detection");
            Check(!watch.Choose("file:///hidden.mp4","",true)&&!watch.Choose(url+"fourth.mp4?token=secret","",true)&&
                watch.Choose(url+"fourth.mp4","",true)&&live.Items.Single(h=>h.Selected).EmbeddingPage==url+"choose.html","manual URL entry validates the address and attaches the page");
            web.GoBack();
            Wait(()=>live.Title=="Live player"&&live.SingleVideo()!=null);
            Check(web.CanGoForward&&live.Items.Count==1&&live.SingleVideo().EmbeddingPage==url+"dynamic.html","Back restores the original video and referring page");
            web.GoForward();Wait(()=>live.Title=="Manual lesson"&&live.Items.Count>=2);
            Check(live.Items.All(h=>h.EmbeddingPage==url+"choose.html"),"Forward refreshes players");
            var route=web.ExecuteScriptAsync("history.pushState({},'', '/unit2'); document.title='Next lesson';");
            Wait(()=>route.IsCompleted&&live.Items.Count>=2&&live.DocumentUrl==url+"unit2");
            Check(live.Items.All(h=>h.EmbeddingPage==url+"unit2"),"same-document navigation refreshes referring pages");
            live.Block();
            Check(!watch.Choose(url+"fourth.mp4","",true)&&live.Items.Count==0,"manual selection respects protected playback");
            surface.RootVisual=null;
        }
        foreach(bool saved in new[]{true,false}){
            var target=new Discovery(url+"filter.html");
            using(var surface=new HwndSource(new HwndSourceParameters("Filter test"){WindowStyle=0,Width=720,Height=420}))
            using(var w=new Playback(data,target,x=>{},saved){FollowNavigation=true}){
                surface.RootVisual=w.View;
                var init=w.Start();Wait(()=>init.IsCompleted);init.GetAwaiter().GetResult();
                Wait(()=>target.Title.Contains("control"));
                Check(saved?w.BlockerActive&&target.Title=="Check control":!w.BlockerActive&&target.Title=="Check ad control",
                    saved?"uBlock Origin Lite blocks an EasyList test URL while the control loads":"Private browsing keeps extensions off");
                surface.RootVisual=null;
            }
        }
        Visit(data,url+"remember.html",true);
        Check(Visit(data,url+"check.html",true)==url+"returning.mp4","reopen the same browser profile with a saved site session");
        Check(Visit(Path.Combine(data,"Study"),url+"check.html",true)==url+"guest.mp4","alternate browser profile has separate site data");
        Check(Visit(data,url+"check.html",false)==url+"guest.mp4","private mode does not use saved site session");
        var erase=Playback.ClearSites(data);Wait(()=>erase.IsCompleted);erase.GetAwaiter().GetResult();
        Check(Visit(data,url+"check.html",true)==url+"guest.mp4","clear saved site data signs the test site out");
        return 0;
    }
    static IEnumerable<T> Children<T>(DependencyObject parent) where T:DependencyObject {
        foreach(var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>()){
            if(child is T)yield return (T)child;
            foreach(var nested in Children<T>(child))yield return nested;
        }
    }
    static void BatchChecks(string root){
        var links=(TextBox)a.window.FindName("Links");
        var button=(Button)a.window.FindName("FindVideos");
        var pair=new List<string>{root+"episode.html",root+"late.html"};
        links.Text=String.Join(Environment.NewLine,pair);
        Check((string)button.Content=="Scan links","multiple inputs offer a scan action");
        a.Analyze();
        Wait(()=>links.Text.Contains("opaque.txt")||button.Content.ToString()=="View links");
        string expected=root+"opaque.txt"+Environment.NewLine+root+"second.mp4";
        Check(links.Text==expected&&a.ParentFor(root+"second.mp4")==root+"late.html","automatically resolve two JavaScript players in paste order");
        var again=a.CollectBatch(links.Text.Split(new[]{Environment.NewLine},StringSplitOptions.None).ToList(),null);
        Wait(()=>again.IsCompleted);
        var resolved=again.GetAwaiter().GetResult();
        Check(App.BatchText(resolved)==expected&&resolved[0].Items[0].SuggestedTitle=="Harbour Lights - Episode 01 - First Light","reopen auto-filled stream links with titles and no second lookup");
        Click("ClearInput");
        var mixed=new List<string>{root+"class.html",root+"embedded.html",root+"episode.html",root+"missing.html",root+"sample.mp4",root+"auto.mp4",root+"private?token=test"};
        for(int i=0;i<8;i++)mixed.Add(root+"another.html?lesson="+i);
        links.Text=String.Join(Environment.NewLine,mixed);
        var progress=new List<int>();
        var scan=a.CollectBatch(mixed,n=>progress.Add(n));
        Wait(()=>scan.IsCompleted);
        var pages=scan.GetAwaiter().GetResult();
        Check(pages.Select(p=>p.Source).SequenceEqual(mixed)&&progress.SequenceEqual(Enumerable.Range(1,mixed.Count)),"scan all pages in a batch above twelve and report each completion");
        string names=String.Join(Environment.NewLine,new[]{"auto.mp4","opaque.txt","sample.mp4","second.mp4"}.Select(x=>root+x));
        Check(App.BatchText(pages)==names&&pages[1].Items.Count==2&&!pages[1].Items.Any(x=>x.Selected)&&pages[3].Items.Count==0&&pages[6].Items.Count==0,"deduplicate media, skip private or missing links, and hold ambiguous videos for review");
        string copied="";
        var dialog=a.BatchReview(null,pages,1,1,value=>copied=value);
        Screenshot("batch-results",770,716,(FrameworkElement)dialog.box.Content);
        var output=Children<TextBox>(dialog.content).Single();
        Check(output.IsReadOnly&&output.Text==names&&dialog.apply.IsEnabled,"one copyable URL per line in batch results");
        Action<string> press=label=>Children<Button>(dialog.content).First(b=>b.Content.ToString()==label).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        press("Copy links");
        Check(copied==names,"Copy links sends all selected URLs in order");
        press("Next");press("Previous");press("Clear");
        Check(output.Text==""&&!dialog.apply.IsEnabled,"results navigation and clearing do not start a download");
        press("Select all");
        Check(output.Text.Split('\n').Length==6&&!output.Text.Contains("parts.m3u8")&&!output.Text.Contains("preview.mp4"),"include multiple videos without duplicate quality options or previews");
        string path=Path.Combine("build","batch-output.txt");
        App.SaveBatchText(path,output.Text);
        Check(File.ReadAllText(path)==output.Text,"text export matches the selected links");
        dialog.box.Close();
        a.UseBatch(pages);
        Check(links.Text==File.ReadAllText(path)&&a.ParentFor(root+"auto.mp4")==root+"class.html"&&
            a.ParentFor(root+"lesson-sample.mp4")==root+"embedded.html"&&a.lib.Queue.Count==0,"use only selected results, retain the first referring page and never auto-download");
        Click("ClearInput");
        links.Text=String.Join(Environment.NewLine,pair);
        var cancelled=a.CollectBatch(pair,null);
        Click("ClearInput");
        Wait(()=>cancelled.IsCompleted);
        Check(cancelled.IsCanceled&&links.Text=="","editing the input cancels outstanding batch work");
    }
    static void ScanTest(string root,string folder){
        BatchChecks(root);
        var links=(TextBox)a.window.FindName("Links");
        var pageField=(TextBox)a.window.FindName("EmbedPage");
        var heading=(TextBox)a.window.FindName("CustomTitle");
        var prior=a.lib.Defaults.Folder;
        a.lib.Defaults.Folder=folder;
        var titleLabel=(TextBlock)a.window.FindName("TitleLabel");
        links.Text=root+"episode.html";a.Analyze();
        var until=DateTime.Now.AddSeconds(28);
        Wait(()=>links.Text!=root+"episode.html"||DateTime.Now>=until||((Button)a.window.FindName("FindVideos")).Content.ToString().Contains("(2)"));
        Console.WriteLine("Auto player result: "+links.Text+" / "+heading.Text+" / "+((TextBlock)a.window.FindName("Estimate")).Text+" / "+((Button)a.window.FindName("FindVideos")).Content);
        Check(links.Text==root+"opaque.txt"&&pageField.Text==root+"episode.html"&&a.lib.Queue.Count==0,"paste alone resolves dynamic master playlist without starting the download");
        const string seriesTitle="Harbour Lights - Episode 01 - First Light";
        Check(heading.Text==seriesTitle,"page title wins over opaque stream filename on paste");
        a.Analyze();
        Wait(()=>((TextBlock)a.window.FindName("Counter")).Text.StartsWith(seriesTitle)||((TextBlock)a.window.FindName("Estimate")).Text=="No estimate available");
        Check(heading.Text==seriesTitle,"late stream metadata cannot replace the episode title");
        Screenshot("episode-auto",1254,781);
        Click("Download");Wait(()=>a.Idle);
        var episode=a.lib.Queue.Single();
        Console.WriteLine("Episode "+episode.State+" "+episode.Error+" "+episode.Heading+" "+episode.File);
        Check(episode.State=="Done"&&episode.Heading==seriesTitle&&a.lib.History.Single().Heading==seriesTitle&&
            Path.GetFileNameWithoutExtension(episode.File)==seriesTitle&&Studio.Probe(episode.File,new Worker()).Contains(seriesTitle),"queue, filename, media tag and history keep the episode name");
        Click("ClearDone");a.lib.History.Clear();
        links.Text=root+"episode.html";a.Analyze();
        heading.Text="My episode";
        var directSubmit=a.SubmitLinks(true);
        Wait(()=>directSubmit.IsCompleted);directSubmit.GetAwaiter().GetResult();Wait(()=>a.Idle);
        var named=a.lib.Queue.Single();
        Check(named.State=="Done"&&named.Url==root+"opaque.txt"&&named.EmbeddingPage==root+"episode.html"&&
            named.Heading=="My episode"&&Path.GetFileName(named.File)=="My episode.mp4","immediate Download shares the player lookup and preserves a typed name");
        Click("ClearDone");a.lib.History.Clear();
        links.Text=root+"class.html?source=test";
        heading.Text="Session 6";
        a.Analyze();Wait(()=>links.Text==root+"auto.mp4");
        Check(pageField.Text==root+"class.html"&&heading.Text=="Session 6"&&a.lib.Queue.Count==0,"automatic paste fills the player and sanitized page without starting a download");
        Screenshot("auto-web",1254,781);
        links.AppendText(Environment.NewLine+root+"second.mp4");
        Check(pageField.Text==""&&a.ParentFor(root+"auto.mp4")==root+"class.html"&&a.ParentFor(root+"second.mp4")=="","a detected page stays with its own video after appending");
        Click("ClearInput");
        pageField.Text=root+"class.html";a.Analyze();
        Wait(()=>links.Text==root+"auto.mp4");
        Check(pageField.Text==root+"class.html"&&heading.Text=="Lesson 6","a lone embedding page auto-fills the upper link and title");
        pageField.Clear();
        Check(a.ParentFor(links.Text)=="","clearing an automatic page really clears the association");
        Click("ClearInput");
        links.Text=root+"class.html";a.Analyze();
        links.Text=root+"another.html";a.Analyze();
        Wait(()=>links.Text==root+"second.mp4");
        Check(pageField.Text==root+"another.html","changing a link discards stale page results");
        Click("ClearInput");
        links.Text=root+"class.html\n"+root+"another.html\n"+root+"audio.mp4";a.Analyze();
        Wait(()=>links.Text.Contains("auto.mp4"));
        Check(links.Text.Replace("\r","")==root+"auto.mp4\n"+root+"second.mp4\n"+root+"audio.mp4"&&a.ParentFor(root+"second.mp4")==root+"another.html","mixed batch automatically pairs each page and keeps direct URLs");
        Click("ClearInput");
        var autoEditor=a.CardEditor(null);
        var cardFields=Children<TextBox>(autoEditor.content).ToArray();
        cardFields[0].Text=root+"class.html";
        Wait(()=>cardFields[0].Text==root+"auto.mp4");
        Check(cardFields[1].Text==root+"class.html","card auto-detects the video with its page");
        autoEditor.box.Close();
        a.UseCards(new List<LinkSpec>{new LinkSpec{Url=root+"class.html",Title="Web lesson",Format="MP4",Quality="720p"}},"");
        var submit=a.SubmitLinks(true);
        Wait(()=>submit.IsCompleted);submit.GetAwaiter().GetResult();Wait(()=>a.Idle);
        var resolved=a.lib.Queue.Single();
        Check(resolved.State=="Done"&&resolved.Url==root+"auto.mp4"&&resolved.EmbeddingPage==root+"class.html"&&
            resolved.CustomTitle=="Web lesson"&&resolved.Settings.Resolution=="720p"&&Path.GetFileName(resolved.File)=="Web lesson.mp4","immediate Download resolves and saves one video with the required referrer and card settings");
        Click("ClearDone");a.lib.History.Clear();
        links.Text=root+"sample.mp4";
        a.Analyze();
        Wait(()=>heading.Text!=""||((TextBlock)a.window.FindName("Estimate")).Text=="No estimate available");
        Check(heading.Text=="sample"&&titleLabel.Text.Contains("Auto"),"auto-fill from real yt-dlp metadata on paste");
        Screenshot("auto-title",1254,781);
        var privacy=(CheckBox)a.window.FindName("Private");
        privacy.IsChecked=true;privacy.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(heading.Text=="","private mode clears a previous automatic preview");
        privacy.IsChecked=false;privacy.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        links.Text=root+"audio.mp4";a.Analyze();
        links.Text=root+"second.mp4";a.Analyze();
        heading.Text="My name";
        Wait(()=>((TextBlock)a.window.FindName("Counter")).Text.StartsWith("second"));
        Check(heading.Text=="My name","editing during a lookup takes priority over both pending requests");
        heading.Clear();Click("Audio");Click("Video");
        Check(heading.Text=="second","clearing the custom name recovers the cached title");
        links.AppendText(Environment.NewLine+root+"lesson-sample.mp4");
        Check(heading.Text=="","batch paste clears the old automatic title");
        var dialog=a.CardEditor(null);
        var boxes=Children<TextBox>(dialog.content).ToList();
        Check(boxes.Count==6&&boxes[2].Text=="second","each card can reuse its own cached title");
        boxes[4].Text=root+"embedded.html";
        Wait(()=>boxes[5].Text!="");
        Check(boxes[5].Text=="lesson-sample","fresh card lookup uses the embedding page");
        boxes[3].Text=root+"audio.mp4";boxes[3].Text=root+"sample.mp4";
        Check(boxes[5].Text=="","changing the card source clears the previous suggestion");
        boxes[4].Clear();
        Wait(()=>boxes[5].Text!="");
        Check(boxes[5].Text=="sample","a card refresh uses the correct source and page");
        Children<Button>(dialog.content).First(b=>b.Content as string=="Keep in Downloads").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        links.Text=root+"playlist.html";a.Analyze();
        Wait(()=>heading.Text!=""||((TextBlock)a.window.FindName("Estimate")).Text=="No estimate available");
        Check(heading.Text=="Drift playlist"&&titleLabel.Text.Contains("Playlist"),"show the source playlist name");
        Click("Download");Wait(()=>a.Idle);
        Check(a.lib.Queue.Single().CustomTitle==""&&a.lib.Queue.Single().Count==3,"untouched auto title preserves separate playlist file names");
        Click("ClearDone");a.lib.History.Clear();
        links.Text=root+"embedded.html";a.Analyze();
        var originalPage=links.Text;
        Wait(()=>heading.Text=="Workshop");
        Check(titleLabel.Text.Contains("Page"),"an embedded page title appears before choosing its player");
        Check(links.Text==originalPage&&((Button)a.window.FindName("FindVideos")).Content.ToString()=="Review (2)","multiple players stay in review and never replace the pasted link");
        Click("ClearInput");
        string command="yt-dlp --referer \""+root+"embedded.html\" --merge-output-format mp4 -o \"Course_01.%(ext)s\" \""+root+"lesson-sample.mp4\"";
        Click("Audio");links.Text=command;
        Click("Download");Wait(()=>a.Idle);
        Check(a.lib.Queue.Count==1&&a.lib.Queue[0].State=="Done"&&Path.GetFileName(a.lib.Queue[0].File)=="Course_01.mp4"&&
            a.lib.Queue[0].EmbeddingPage==root+"embedded.html"&&a.lib.Queue[0].Url==root+"lesson-sample.mp4","real command paste saves only Course_01.mp4 with the required page");
        Click("ClearDone");a.lib.History.Clear();
        links.Text=root+"lesson-second.mp4";pageField.Text=root+"embedded.html";heading.Text="Manual";
        Click("Download");Wait(()=>a.Idle);
        Check(a.lib.Queue.Single().State=="Done"&&Path.GetFileName(a.lib.Queue[0].File)=="Manual.mp4"&&pageField.Text=="","manual pair downloads one file and clears both fields");
        Click("ClearDone");a.lib.History.Clear();
        links.Text=command.Replace("Course_01","Unit One")+"\n"+command.Replace("Course_01","Unit Two").Replace("lesson-sample","lesson-second").Replace("format mp4","format mkv");
        Click("Download");Wait(()=>a.Idle);
        Check(a.lib.Queue.Count==2&&a.lib.Queue.All(x=>x.State=="Done")&&Path.GetFileName(a.lib.Queue[0].File)=="Unit One.mp4"&&Path.GetFileName(a.lib.Queue[1].File)=="Unit Two.mkv","two commands save two custom files in independent formats");
        Click("ClearDone");a.lib.History.Clear();a.lib.Defaults.Folder=prior;
        pageField.Text=root+"embedded.html";
        Check(links.Text==""&&((TextBlock)a.window.FindName("Counter")).Text=="1 page to scan","scan a page entered in the embedding field alone");
        var detected=a.Look(new List<string>{pageField.Text});
        Wait(()=>detected.IsCompleted);
        var pages=detected.GetAwaiter().GetResult();
        Check(pages.Length==1&&pages[0].Items.Count==2,"scan pasted multi-player web page");
        Screenshot("detected",1254,781);
        Check(((Button)a.window.FindName("FindVideos")).Content.ToString()=="Review (2)","show detected count on Downloads");
        pages[0].Items[1].Selected=true;
        pages[0].Items[0].CustomTitle="Lesson 1 - 100%";
        pages[0].Items[1].CustomTitle="Second Lesson";
        var first=pages[0].Items[0];
        Check(first.EmbeddingPage==root+"embedded.html"&&Media.Fetch(first.Url,false,false,new Worker(),first.EmbeddingPage).Videos.Count>0,"preview requires and gets the original page");
        a.ApplyFound(new List<string>{pageField.Text},pages,false);
        Check(links.Text.Contains("sample.mp4")&&links.Text.Contains("second.mp4")&&!links.Text.Contains("embedded.html"),"transfer selected browser links to normal input");
        Check(a.ParentFor(first.Url)==first.EmbeddingPage,"keep embedding page in input");
        string previous=a.lib.Defaults.Folder;
        a.lib.Defaults.Folder=folder;
        Click("Download");Wait(()=>a.Idle);
        foreach(var job in a.lib.Queue)Console.WriteLine("Detection result "+job.State+" "+job.Error);
        Check(a.lib.Queue.Count==2&&a.lib.Queue.All(j=>j.State=="Done"&&File.Exists(j.File)),"save both detected files through normal queue");
        Check(a.lib.Queue.All(j=>j.CustomTitle!=""&&Path.GetFileNameWithoutExtension(j.File)==j.CustomTitle&&Studio.Probe(j.File,new Worker()).Contains(j.CustomTitle)),"individual custom titles in filenames and metadata");
        Check(Library.Restore(a.lib.Serialize()).Queue.All(j=>j.EmbeddingPage==first.EmbeddingPage&&j.CustomTitle!=""),"restore original page and title after restart");
        Click("ClearDone");a.lib.History.Clear();
        links.Text=root+"sample.mp4";
        var title=(TextBox)a.window.FindName("CustomTitle");title.Text="Second Lesson";
        Click("Download");Wait(()=>a.Idle);
        Check(a.lib.Queue.Single().State=="Done"&&Path.GetFileName(a.lib.Queue.Single().File)=="Second Lesson (2).mp4"&&title.Text=="","custom title input clears and duplicate filenames stay separate");
        Click("ClearDone");a.lib.History.Clear();
        var course=new Course{Name="Streaming"};a.lib.Courses.Add(course);
        var cards=App.ReadCards(root+"parts.m3u8,,Parallel,MP4,720p");
        a.UseCards(cards,course.Id);Click("Download");Wait(()=>a.Idle);
        var saved=a.lib.Queue.Single();
        Console.WriteLine("HLS "+saved.State+" "+saved.Error);
        Check(saved.State=="Done"&&saved.Fragments==12&&saved.Settings.Resolution=="720p"&&course.Lessons.Single().File==saved.File,"card settings, HLS download and course filing");
        Click("ClearDone");a.lib.History.Clear();a.lib.Courses.Clear();a.lib.Defaults.Folder=previous;
    }
}
}
