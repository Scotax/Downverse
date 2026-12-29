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

partial class App {
    readonly Dictionary<string,Task<Discovery>> scans=new Dictionary<string,Task<Discovery>>();
    readonly System.Threading.SemaphoreSlim scanSlots=new System.Threading.SemaphoreSlim(3);
    readonly System.Threading.SemaphoreSlim playerSlots=new System.Threading.SemaphoreSlim(2);
    System.Threading.CancellationTokenSource scanLife=new System.Threading.CancellationTokenSource();
    // Selections live with the current input. Only the sanitized page address and
    // chosen title go into a non-private queue row; browser data never does.
    readonly Dictionary<string,Candidate> selections=new Dictionary<string,Candidate>();
    void PruneSelections(){
        if(page!="Home"||selections.Count==0)return;
        int bad,dup;
        var current=new HashSet<string>(Inputs(out bad,out dup));
        foreach(string url in selections.Keys.Where(x=>!current.Contains(x)).ToArray())selections.Remove(url);
    }
    internal string ParentFor(string url){
        Candidate saved;
        var pageAddress=InputPage(url);
        if(pageAddress!="")return pageAddress;
        return !local&&selections.TryGetValue(url,out saved)?saved.EmbeddingPage:"";
    }
    string TitleFor(string url,string batch,int count,int index){
        if(local)return "";
        Candidate saved;
        if(selections.TryGetValue(url,out saved)&&saved.CustomTitle!="")return Engine.CleanTitle(saved.CustomTitle);
        LinkSpec command;
        if(singleCommand!=url&&commandOptions.TryGetValue(url,out command)&&command!=shownCard&&command.Title!="")return command.Title;
        if(batch==""||count<=1)return batch;
        return Engine.CleanTitle(index.ToString("00")+" - "+batch);
    }
    static string MediaKey(string url,bool playlist,string parent){
        return url+(playlist?"|playlist":"")+(String.IsNullOrEmpty(parent)?"":"|page:"+parent);
    }
    string reviewedText;
    bool submitting;
    Discovery autoReview, browserPage;
    string pairedVideo="";
    bool CanPair(List<string> urls,Discovery[] pages){
        if(pages.Length==0||pages.Any(p=>p.SingleVideo()==null||!urls.Contains(p.Source)))return false;
        // Keep manually supplied entries intact when two pages point to the same player.
        var keys=new HashSet<string>();
        foreach(var u in urls){
            var pageResult=pages.FirstOrDefault(p=>p.Source==u);
            var target=new Uri(pageResult==null?u:pageResult.SingleVideo().Url);
            if(!keys.Add(Detect.Key(target,Detect.Kind(target))))return false;
        }
        return true;
    }
    bool AutoPick(List<string> urls,Discovery[] pages,bool download){
        if(!CanPair(urls,pages))return false;
        foreach(var p in pages){
            var hit=p.SingleVideo();
            foreach(var item in p.Items)item.Selected=item==hit;
        }
        ApplyFound(urls,pages,download,true);
        return true;
    }
    void OfferBrowser(string source){
        Task<Discovery> scan;
        if(!scans.TryGetValue(source,out scan)||scan.Status!=TaskStatus.RanToCompletion||scan.Result.Items.Count!=0)return;
        browserPage=scan.Result;
        Btn("FindVideos").Content="Browser scan";
        Txt("Estimate").Text="Choose Manual browser to select a video";
        Txt("Estimate").ToolTip=Txt("Estimate").Text;
    }
    void ResetFind(){
        scanLife.Cancel();scanLife.Dispose();
        scanLife=new System.Threading.CancellationTokenSource();
        scans.Clear();reviewedText=null;autoReview=null;browserPage=null;
        Btn("FindVideos").Content="Find videos";
    }
    bool ShouldLook(string url){
        LinkSpec spec;
        bool explicitCommand=commandOptions.TryGetValue(url,out spec)&&spec.Quality=="";
        return page=="Home"&&!explicitCommand&&ParentFor(url)==""&&!selections.ContainsKey(url)
            &&reviewedText!=links.Text&&!PlaylistFor(url)&&!picks.ContainsKey(url)&&Detect.IsPage(url);
    }
    async Task<Discovery> ResolvePage(string url,bool render,System.Threading.CancellationToken token,bool quiet=false){
        var result=await Detect.Read(url,token);
        token.ThrowIfCancellationRequested();
        if(!render||!AutomaticPreviews||!lib.AutoPlayer||!result.Scripted||result.Items.Count>0||result.Protected||result.Incomplete)return result;
        var source=new Uri(url);
        if(!Detect.Allowed(source,source))return result;
        if(!quiet){
            Btn("FindVideos").Content="Scanning…";
            Txt("Estimate").Text="Checking the video player…";
            mainTitle.Suggest(Candidate.PageName(result.Title,url),"Page title");
        }
        string root=testing?Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"PlayerTest"):Playback.ProfileRoot;
        await playerSlots.WaitAsync(token);
        try{return await Playback.Resolve(root,result,token);}
        finally{playerSlots.Release();}
    }
    async Task<Discovery> LimitedRead(string url,System.Threading.CancellationToken token,bool batch){
        await scanSlots.WaitAsync(token);
        try{
            var uri=new Uri(url);
            if(batch&&!Detect.Allowed(uri,uri))return new Discovery(url){Message="Private link skipped."};
            return await ResolvePage(url,true,token,batch);
        }catch(OperationCanceledException){throw;}
        catch(Exception){return new Discovery(url){Message="Could not scan this page."};}
        finally{scanSlots.Release();}
    }
    Task<Discovery> ReadPage(string url,bool batch){
        Task<Discovery> t;
        if(!scans.TryGetValue(url,out t))scans[url]=t=LimitedRead(url,scanLife.Token,batch);
        return t;
    }
    internal async Task<Discovery[]> Look(List<string> input){
        int gen=smartVersion;
        var sources=input.Where(ShouldLook).ToArray();
        if(sources.Length==0)return new Discovery[0];
        Btn("FindVideos").Content="Scanning…";
        try{
            int checkedCount=0;
            var data=await Task.WhenAll(sources.Select(async u=>{
                var result=await ReadPage(u,input.Count>1);
                if(input.Count>1&&gen==smartVersion&&!closing)
                    Txt("Estimate").Text="Checked "+(++checkedCount)+" of "+sources.Length+" pages";
                return result;
            }));
            if(gen!=smartVersion||closing)return null;
            if(data.Any(p=>p.Protected)){
                if(input.Count>1){
                    Btn("FindVideos").Content="View links";
                    Txt("Estimate").Text="Protected pages skipped. Choose View links for results.";
                    return null;
                }
                Btn("FindVideos").Content="Find videos";
                Txt("Estimate").Text="Protected playback detected";
                Alert("Protected playback detected. No media was imported.");
                return null;
            }
            var found=data.Where(p=>p.Items.Any(i=>i.Url!=p.Source)).ToArray();
            int count=found.Sum(p=>p.Items.Count);
            Btn("FindVideos").Content=input.Count>1?"View links":count==0?"Find videos":"Review ("+count+")";
            if(count>0){
                Txt("Counter").Text=count+" media link"+(count==1?"":"s")+" found";
                Txt("Estimate").Text="Review embedded videos before downloading";
                Txt("Estimate").ToolTip=Txt("Estimate").Text;
            }
            // Keep unresolved pages available for review instead of dropping them on auto-fill.
            if(input.Count>1&&!submitting&&data.Any(p=>p.Items.Count==0)){
                Txt("Estimate").Text="Some pages need review. Choose View links.";
                return data;
            }
            return found;
        }catch(OperationCanceledException){return null;}
        catch(Exception){if(gen==smartVersion)Btn("FindVideos").Content="Find videos";return new Discovery[0];}
    }
    internal async void Enqueue(){
        await SubmitLinks(!testing);
    }
    internal async Task SubmitLinks(bool scan){
        if(submitting)return;
        int bad,dup;
        var inputs=Inputs(out bad,out dup);
        bool smart=scan&&lib.Smart&&Get<CheckBox>("Private").IsChecked!=true&&inputs.Count<=12&&bad==0;
        if(PageOnly&&bad==0&&inputs.Count==1&&Detect.IsPage(inputs[0])&&!smart){FindVideos();return;}
        if(!smart||!inputs.Any(ShouldLook)){NewBatch();return;}
        if(browserPage!=null&&inputs.Count==1&&browserPage.Source==inputs[0]){
            OpenPlayer(inputs,browserPage);return;
        }
        submitting=true;
        Btn("Download").IsEnabled=false;Btn("FindVideos").IsEnabled=false;
        try{
            StopAnalysis();
            int gen=smartVersion;
            var results=await Look(inputs);
            if(results==null||gen!=smartVersion||closing)return;
            if(results.Length>0){
                if(!AutoPick(inputs,results,true))Review(inputs,results,true);
            }else if(PageOnly&&inputs.Count==1&&scans.ContainsKey(inputs[0])&&scans[inputs[0]].Status==TaskStatus.RanToCompletion){
                var data=scans[inputs[0]].Result;
                if(data.Items.Count==0)OpenPlayer(inputs,data);
                else NewBatch();
            }else NewBatch();
        }finally{
            Btn("Download").IsEnabled=true;Btn("FindVideos").IsEnabled=true;submitting=false;
        }
    }
    void ManualBrowser(){
        if(submitting||page!="Home")return;
        int bad,dup;var urls=Inputs(out bad,out dup);
        if(urls.Count==0){BrowserWorkspace();return;}
        string target=urls[0];
        StopAnalysis();
        if(urls.Count>1){
            var d=new Dialog(window,"Open a page manually","Open");
            var source=d.List("Choose a link",urls.ToArray(),target);
            bool picked=false;
            d.apply.Click+=(s,e)=>{picked=true;d.box.Close();};d.box.ShowDialog();
            if(!picked)return;
            target=(string)source.SelectedItem;
        }
        OpenPlayer(urls,new Discovery(target));
    }
    void OpenPlayer(List<string> inputs,Discovery source){
        StopAnalysis();
        int gen=smartVersion;
        var live=new Discovery(source.Source);
        var original=ParentFor(source.Source);
        if(original=="")original=source.Source;
        if(!BrowserScan(window,live,false,true,original)||closing||gen!=smartVersion)return;
        if(!live.Items.Any(h=>h.Selected)||live.Protected)return;
        bool one=live.Items.Count(x=>x.Selected)==1&&live.SingleVideo()==live.Items.First(x=>x.Selected);
        ApplyFound(inputs,new[]{live},false,one);
    }
    void FindVideos(){
        if(page!="Home"||submitting)return;
        int bad,dup;var urls=Inputs(out bad,out dup);
        if(inputIssue!=""){Alert(inputIssue);return;}
        if(urls.Count>1||urls.Count==1&&bad>0){ScanBatch(urls,bad,dup);return;}
        if(bad!=0||urls.Count==0){Alert("Paste a web page link to find its videos.");links.Focus();return;}
        if(browserPage!=null&&urls.Count==1&&browserPage.Source==urls[0]){OpenPlayer(urls,browserPage);return;}
        if(autoReview!=null&&urls.Count==1&&urls[0]==pairedVideo){
            StopAnalysis();
            Review(new List<string>{autoReview.Source},new[]{autoReview},false);return;
        }
        StopAnalysis();
        int gen=smartVersion;
        if(urls.All(url=>scans.ContainsKey(url)&&scans[url].Status==TaskStatus.RanToCompletion)){
            int invalid,repeated;
            Review(Inputs(out invalid,out repeated),urls.Select(url=>scans[url].Result).ToArray(),false);return;
        }
        var loading=new Dialog(window,"Smart video detection","Close");
        loading.Note("Checking "+urls.Count+" link"+(urls.Count==1?"":"s")+" for video players and media files…");
        var progress=new ProgressBar{Height=5,IsIndeterminate=true,Foreground=Brush("Violet")};loading.content.Children.Add(progress);
        bool done=false;Discovery[] pages=null;
        loading.apply.Click+=(s,e)=>loading.box.Close();
        loading.box.Loaded+=async(s,e)=>{
            try{
                var found=await Task.WhenAll(urls.Select(u=>ReadPage(u,false)));
                if(!loading.box.IsVisible||gen!=smartVersion)return;
                pages=found;done=true;loading.box.Close();
            }catch(Exception){if(loading.box.IsVisible)loading.box.Close();}
        };
        loading.box.ShowDialog();
        if(!done){ResetFind();return;}
        int b,c;var current=Inputs(out b,out c);
        if(b==0&&AutomaticPreviews&&AutoPick(current,pages,false))return;
        Review(current,pages,false);
    }
    // Batch scans share the in-flight paste check. Only three pages and at
    // most two temporary browser controls can run concurrently.
    async Task<Discovery> BatchPage(string url){
        var source=new Uri(url);
        var item=new Discovery(url);
        if(!Detect.Allowed(source,source)){item.Message="Private link skipped.";return item;}
        Candidate saved;
        if(selections.TryGetValue(url,out saved)){
            item.Title=saved.SuggestedTitle!=""?saved.SuggestedTitle:saved.Label;
            item.DocumentUrl=saved.EmbeddingPage==""?url:saved.EmbeddingPage;
            var hit=saved.Copy();
            hit.Key=Detect.Key(source,Detect.Kind(source));
            hit.From="Selected link";hit.Selected=true;
            item.Items.Add(hit);
            return item;
        }
        string kind=Detect.Kind(source);
        if(kind!=""||Engine.IsPlaylistLink(url)||commandOptions.ContainsKey(url)&&!ShouldLook(url)){
            item.Add(url,"Direct link");
            // A pasted command may point to a stream with no media extension.
            if(item.Items.Count==0&&commandOptions.ContainsKey(url))
                item.Items.Add(new Candidate{Url=url,Kind="Media",Label=source.Host,From="Direct link",Key=Detect.Key(source,kind)});
            if(item.Items.Count>0){
                var hit=item.Items[0];
                hit.EmbeddingPage=ParentFor(url);
                hit.SuggestedTitle=SuggestedName(url,hit.EmbeddingPage,PlaylistFor(url));
                item.Title=hit.SuggestedTitle;
                hit.Selected=true;
            }
            return item;
        }
        var scan=await ReadPage(url,true);
        item=scan.Copy();
        var single=item.SingleVideo();
        foreach(var hit in item.Items)hit.Selected=hit==single||hit.From=="Direct link";
        return item;
    }
    internal async Task<Discovery[]> CollectBatch(List<string> urls,Action<int> progress){
        var token=scanLife.Token;
        int next=0,done=0;
        var pages=new Discovery[urls.Count];
        // The dispatcher owns input, result order and progress. Slow pages
        // cannot delay displaying the count of already completed checks.
        Func<Task> worker=async()=>{
            while(next<urls.Count){
                token.ThrowIfCancellationRequested();
                int index=next++;
                try{pages[index]=await BatchPage(urls[index]);}
                catch(OperationCanceledException){throw;}
                catch(Exception){pages[index]=new Discovery(urls[index]){Message="Could not check this page."};}
                token.ThrowIfCancellationRequested();
                if(progress!=null)progress(++done);
                if(next%25==0)await Task.Yield();
            }
        };
        await Task.WhenAll(Enumerable.Range(0,Math.Min(3,urls.Count)).Select(_=>worker()));
        token.ThrowIfCancellationRequested();
        return pages;
    }
    internal static void SelectBatch(Discovery item,bool value){
        // A master playlist already includes its listed quality variants.
        var variants=new HashSet<string>(item.Items.SelectMany(x=>x.Variants));
        foreach(var hit in item.Items)
            hit.Selected=value&&!item.Protected&&hit.Score>0&&!variants.Contains(hit.Url);
    }
    internal static IEnumerable<Candidate> BatchPicks(Discovery[] pages){
        var seen=new HashSet<string>(StringComparer.Ordinal);
        foreach(var page in pages){
            if(page.Protected)continue;
            foreach(var item in page.Items){
                if(!item.Selected)continue;
                Uri uri;
                if(!Uri.TryCreate(item.Url,UriKind.Absolute,out uri)||!Detect.Allowed(uri,new Uri(page.Source))||
                    LinkSpec.Address(item.Url)!=item.Url||item.Url.IndexOfAny(new[]{'\r','\n'})>=0)continue;
                if(seen.Add(Detect.Key(uri,Detect.Kind(uri))))yield return item;
            }
        }
    }
    internal static string BatchText(Discovery[] pages){
        return String.Join(Environment.NewLine,BatchPicks(pages).Select(h=>h.Url));
    }
    internal void UseBatch(Discovery[] pages){
        var keep=new HashSet<Candidate>(BatchPicks(pages));
        if(keep.Count==0)return;
        foreach(var p in pages)foreach(var h in p.Items)h.Selected=keep.Contains(h);
        var selected=pages.Where(p=>p.Items.Any(h=>h.Selected)).ToArray();
        ApplyFound(selected.Select(p=>p.Source).ToList(),selected,false);
    }
    void ScanBatch(List<string> urls,int invalid,int duplicates){
        StopAnalysis();
        int gen=smartVersion;
        var loading=new Dialog(window,"Scanning links","Close");
        loading.apply.Content="Cancel scan";
        var status=Note("Checking "+urls.Count+" links…",true);
        loading.content.Children.Add(status);
        var progress=new ProgressBar{Height=6,Maximum=urls.Count,Foreground=Brush("Violet"),Margin=new Thickness(0,14,0,16)};
        loading.content.Children.Add(progress);
        loading.Note("Checking pages and players. No downloads will start.");
        Discovery[] pages=null;
        loading.apply.Click+=(s,e)=>loading.box.Close();
        var scan=CollectBatch(urls,n=>{
            progress.Value=n;status.Text=n+" of "+urls.Count+" checked";
        });
        if(scan.Status==TaskStatus.RanToCompletion){pages=scan.Result;loading.box.Close();}
        else{
            loading.box.Loaded+=async(s,e)=>{
                try{
                    var results=await scan;
                    if(gen==smartVersion&&loading.box.IsVisible&&!closing)pages=results;
                }catch(OperationCanceledException){}
                catch(Exception){if(loading.box.IsVisible)Alert("Scan interrupted. Check your links and try again.");}
                finally{if(loading.box.IsVisible)loading.box.Close();}
            };
            loading.box.ShowDialog();
        }
        if(pages==null||gen!=smartVersion||closing){
            if(!closing&&gen==smartVersion){ResetFind();Btn("FindVideos").Content="Scan links";Txt("Estimate").Text="Scan cancelled";}
            return;
        }
        Btn("FindVideos").Content="View links";
        Txt("Estimate").Text="Checked "+pages.Length+" links";
        var d=BatchReview(window,pages,invalid,duplicates,Clipboard.SetText);
        bool apply=false;
        d.apply.Click+=(s,e)=>{apply=true;d.box.Close();};
        d.box.ShowDialog();
        if(apply&&!closing&&gen==smartVersion)UseBatch(pages);
        else if(Get<CheckBox>("Private").IsChecked==true){ResetFind();Btn("FindVideos").Content="Scan links";}
    }
    internal Dialog BatchReview(Window owner,Discovery[] pages,int invalid,int duplicates,Action<string> copyText){
        var d=new Dialog(owner,"Scan results","Use links");
        d.box.Width=Math.Min(785,SystemParameters.WorkArea.Width);
        ((DockPanel)d.box.Content).Background=Brush("Surface");
        var summary=Note("",true);d.content.Children.Add(summary);
        summary.Margin=new Thickness(0,0,0,6);
        var extras=(invalid>0?"   ·   "+invalid+" invalid":"")+(duplicates>0?"   ·   "+duplicates+" repeated":"");
        d.Note("Check a page to include its matches, or choose Review to pick individual videos.");
        var toolbar=new DockPanel{Margin=new Thickness(0,0,0,8)};
        d.content.Children.Add(toolbar);
        var rows=new StackPanel();
        d.content.Children.Add(rows);
        var outputBar=new DockPanel{Margin=new Thickness(0,8,0,8)};
        d.content.Children.Add(outputBar);
        var notice=Note("");notice.Foreground=Brush("Violet");
        var output=new TextBox{IsReadOnly=true,AcceptsReturn=true,Height=92,TextWrapping=TextWrapping.NoWrap,
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,
            Padding=new Thickness(10,7,10,7),Margin=new Thickness(0,0,5,8)};
        System.Windows.Automation.AutomationProperties.SetName(output,"Selected media links");
        d.content.Children.Add(output);
        d.Note("Use links keeps the embedding pages for your selected videos. Copy and Save include URLs only.");
        int start=0;
        const int perPage=4;
        Action paint=null,tally=null;
        var pager=Note("");pager.Margin=new Thickness(4,0,10,0);
        var right=ActionButton("Next",()=>{start+=perPage;paint();});
        var left=ActionButton("Previous",()=>{start-=perPage;paint();});
        AddDock(toolbar,right,Dock.Right);AddDock(toolbar,pager,Dock.Right);AddDock(toolbar,left,Dock.Right);
        var bulk=LinePanel();
        bulk.Children.Add(ActionButton("Select all",()=>{foreach(var item in pages)SelectBatch(item,true);paint();}));
        bulk.Children.Add(ActionButton("Clear",()=>{foreach(var item in pages)SelectBatch(item,false);paint();}));
        toolbar.Children.Add(bulk);
        var save=ActionButton("Save .txt",()=>{
            var file=new SaveFileDialog{Filter="Text file (*.txt)|*.txt",DefaultExt=".txt",FileName="Downverse links.txt",AddExtension=true,OverwritePrompt=true};
            if(file.ShowDialog(d.box)!=true)return;
            try{SaveBatchText(file.FileName,output.Text);notice.Text="Saved";d.warning.Text="";}
            catch(Exception){d.warning.Text="Could not save the list. Choose another folder.";}
        });
        var copy=ActionButton("Copy links",()=>{
            try{copyText(output.Text);notice.Text="Copied";d.warning.Text="";}
            catch(Exception){d.warning.Text="Clipboard busy. Select the links below and press Ctrl+C.";}
        });
        var selected=Note("",true);selected.Margin=new Thickness(0,0,10,0);
        AddDock(outputBar,copy,Dock.Right);AddDock(outputBar,save,Dock.Right);AddDock(outputBar,selected,Dock.Left);
        outputBar.Children.Add(notice);
        tally=()=>{
            var chosen=BatchPicks(pages).ToArray();
            output.Text=String.Join(Environment.NewLine,chosen.Select(x=>x.Url));
            int matches=pages.Count(p=>!p.Protected&&p.Items.Count>0);
            summary.Text=matches+" of "+pages.Length+" links matched"+extras;
            selected.Text=chosen.Length+" unique link"+(chosen.Length==1?"":"s");
            notice.Text="";d.warning.Text="";
            save.IsEnabled=copy.IsEnabled=chosen.Length>0;
            d.apply.IsEnabled=chosen.Length>0&&output.Text.Length<=links.MaxLength;
            if(output.Text.Length>links.MaxLength)d.warning.Text="Save or copy this list, or choose fewer links to use in Downloads.";
        };
        paint=()=>{
            rows.Children.Clear();
            left.IsEnabled=start>0;right.IsEnabled=start+perPage<pages.Length;
            left.Visibility=right.Visibility=pager.Visibility=Show(pages.Length>perPage);
            pager.Text=(start+1)+"–"+Math.Min(start+perPage,pages.Length)+" of "+pages.Length;
            for(int i=start;i<Math.Min(start+perPage,pages.Length);i++){
                int index=i;
                var page=pages[i];
                var uri=new Uri(page.Source);
                bool privateUrl=!Detect.Allowed(uri,uri);
                bool locked=page.Protected||privateUrl;
                var row=new DockPanel();
                int total=page.Items.Count,n=page.Items.Count(h=>h.Selected);
                var cb=new CheckBox{IsChecked=n>0,IsEnabled=!locked&&page.Items.Any(h=>h.Score>0),
                    Margin=new Thickness(0,0,12,0),VerticalAlignment=VerticalAlignment.Center};
                System.Windows.Automation.AutomationProperties.SetName(cb,"Select matches for link "+(i+1));
                cb.Click+=(s,e)=>{SelectBatch(page,cb.IsChecked==true);paint();};
                AddDock(row,cb,Dock.Left);
                var review=ActionButton(total>0?"Review":"Manual browser",()=>{
                    var draft=page.Copy();
                    if(draft.Items.Count==0){
                        if(!BrowserScan(d.box,draft))return;
                        pages[index]=draft;paint();return;
                    }
                    var choose=MakeReview(d.box,new[]{draft},false,false,true);
                    choose.apply.Click+=(s,e)=>{pages[index]=draft;choose.box.Close();paint();};
                    choose.box.ShowDialog();
                });
                review.Visibility=Show(!locked);
                review.Margin=new Thickness(10,0,0,0);
                AddDock(row,review,Dock.Right);
                var top=page.Items.FirstOrDefault(h=>h.Selected);
                string status=page.Protected?"Protected":privateUrl?"Skipped":total==0?"No match":
                    total==1?page.Items[0].Kind:n==0?"Choose from "+total:
                    n==1&&top==page.SingleVideo()?top.Kind:n+" of "+total+" selected";
                var label=Note(status,true);label.Foreground=Brush(n>0?"Violet":"Muted");
                AddDock(row,new Border{Child=label,Background=Brush("Chip"),CornerRadius=new CornerRadius(6),Margin=new Thickness(8,0,0,0),
                    Padding=new Thickness(9,4,9,4),VerticalAlignment=VerticalAlignment.Center},Dock.Right);
                var body=new StackPanel();
                var title=top!=null&&top.CustomTitle!=""?top.CustomTitle:top!=null&&top.SuggestedTitle!=""?top.SuggestedTitle:page.Title;
                if(String.IsNullOrWhiteSpace(title))title=uri.Host;
                body.Children.Add(Note((i+1).ToString("00")+"   "+title,true));
                string origin=top!=null&&top.EmbeddingPage!=""?top.EmbeddingPage:page.Source;
                var address=Note(new Uri(origin).GetLeftPart(UriPartial.Path));address.Margin=new Thickness(0,3,0,0);
                if(total==0&&page.Message!="")address.ToolTip=page.Message;
                body.Children.Add(address);row.Children.Add(body);
                rows.Children.Add(new Border{Child=row,Background=Brush("Field"),BorderBrush=Brush("Line"),BorderThickness=new Thickness(1),
                    CornerRadius=new CornerRadius(8),Margin=new Thickness(0,0,5,6),Padding=new Thickness(12,8,12,8)});
            }
            tally();
        };
        paint();
        return d;
    }
    internal static void SaveBatchText(string path,string text){
        File.WriteAllText(path,text,new System.Text.UTF8Encoding(false));
    }
    internal static string MergeSelection(List<string> originals,IEnumerable<Discovery> pages){
        var chosen=pages.ToDictionary(x=>x.Source,x=>x.Items.Where(v=>v.Selected).Select(v=>v.Url).ToList());
        var merged=new List<string>();var keys=new HashSet<string>();
        foreach(string link in originals){
            List<string> urls;
            if(!chosen.TryGetValue(link,out urls)||urls.Count==0)urls=new List<string>{link};
            foreach(var url in urls){
                var uri=new Uri(url);
                if(keys.Add(Detect.Key(uri,Detect.Kind(uri))))merged.Add(url);
            }
        }
        return String.Join(Environment.NewLine,merged);
    }
    internal void ApplyFound(List<string> originals,Discovery[] pages,bool download,bool automatic=false){
        var text=MergeSelection(originals,pages);
        if(text.Length>links.MaxLength){Alert("Selection is too large. Use fewer links.");return;}
        var transfers=new Dictionary<string,LinkSpec>();
        foreach(var p in pages){
            var chosen=p.Items.Where(i=>i.Selected).ToArray();
            if(chosen.Length==0)continue;
            picks.Remove(p.Source);
            LinkSpec spec;
            if(!commandOptions.TryGetValue(p.Source,out spec)||spec.Quality=="")continue;
            foreach(var hit in chosen){
                if(commandOptions.ContainsKey(hit.Url))continue;
                transfers[hit.Url]=new LinkSpec{Url=hit.Url,Page=hit.EmbeddingPage,Quality=spec.Quality,
                    Format=spec.Format,Title=spec==shownCard?mainTitle.Custom:spec.Title};
            }
        }
        if(PageOnly)embedBox.Clear();
        links.Text=text;reviewedText=text;
        foreach(var spec in transfers)commandOptions[spec.Key]=spec.Value;
        foreach(var p in pages)foreach(var item in p.Items.Where(x=>x.Selected)){
            item.SetPageName(p.Title);
            if(item.EmbeddingPage!=""||item.CustomTitle!="")selections[item.Url]=new Candidate{Url=item.Url,Label=item.Label,Kind=item.Kind,SuggestedTitle=item.SuggestedTitle,EmbeddingPage=item.EmbeddingPage,CustomTitle=Engine.CleanTitle(item.CustomTitle)};
        }
        if(!text.Contains("\n")&&selections.ContainsKey(text)&&selections[text].CustomTitle!=""){
            mainTitle.SetCustom(selections[text].CustomTitle);
            selections[text].CustomTitle="";
        }
        if(automatic&&originals.Count==1&&pages.Length==1&&!commandOptions.ContainsKey(text)){
            var hit=pages[0].SingleVideo();
            if(hit!=null&&hit.EmbeddingPage!=""){
                loadingInput=true;
                try{embedBox.Text=hit.EmbeddingPage;}
                finally{loadingInput=false;}
                pairedVideo=hit.Url;autoReview=pages[0];
                Btn("FindVideos").Content="Review";
            }
        }
        if(!download){
            Count();
            if(automatic){
                Txt("Counter").Text=pages.Length==1&&originals.Count==1?pages[0].SingleVideo().Kind+" detected  ·  "+new Uri(text).Host:
                    pages.Length+" embedded link"+(pages.Length==1?"":"s")+" detected";
                links.CaretIndex=links.Text.Length;
            }else{links.Focus();links.ScrollToHome();}
            if(originals.Count>1)Btn("FindVideos").Content="View links";
        }else NewBatch();
    }
    internal static Candidate MatchingPlayer(string url,Discovery page){
        var uri=new Uri(url);
        string expected=Detect.Key(uri,Detect.Kind(uri));
        return page.Items.FirstOrDefault(x=>x.Key==expected&&x.EmbeddingPage!="");
    }
    void RepairEmbed(Entry job,string origin){
        if(!lib.Queue.Contains(job)||job.State!="Failed")return;
        var d=new Dialog(window,"Find the original player","Retry download");
        d.Note("Checking the page for the same video. If the player appears only after sign-in or playback, open the browser scan.");
        var label=Note("Reading page…");d.content.Children.Add(label);
        var result=new Discovery(origin);
        var life=new System.Threading.CancellationTokenSource();
        d.apply.IsEnabled=false;
        Candidate match=null;
        Action check=()=>{
            match=MatchingPlayer(job.Url,result);
            d.apply.IsEnabled=match!=null;
            label.Text=match!=null?"Player found on "+new Uri(match.EmbeddingPage).Host:"No matching player yet. Try Scan in browser.";
        };
        var scan=d.Button("Scan in browser",()=>{BrowserScan(d.box,result,job.Settings.Private);check();});
        scan.IsEnabled=false;
        d.box.Closed+=(s,e)=>life.Cancel();
        d.box.Loaded+=async(s,e)=>{
            try{
                result=await Detect.Read(origin,life.Token);
                if(life.IsCancellationRequested)return;
                check();scan.IsEnabled=true;
            }catch(OperationCanceledException){}
            catch(Exception){if(d.box.IsVisible){label.Text="Page unavailable.";scan.IsEnabled=true;}}
        };
        d.apply.Click+=(s,e)=>{
            if(match==null||job.State!="Failed"||!lib.Queue.Contains(job))return;
            job.Url=match.Url;job.EmbeddingPage=match.EmbeddingPage;
            d.box.Close();Act(job);
        };
        d.box.ShowDialog();life.Dispose();
    }
    void Review(List<string> originals,Discovery[] pages,bool download){
        var d=MakeReview(window,pages,download);
        bool apply=false;
        d.apply.Click+=(s,e)=>{apply=true;d.box.Close();};
        d.box.ShowDialog();
        if(apply)ApplyFound(originals,pages,download);
        else if(Get<CheckBox>("Private").IsChecked==true)ResetFind();
    }
    internal Dialog MakeReview(Window owner,Discovery[] pages,bool download,bool inBrowser=false,bool batchEdit=false){
        var d=new Dialog(owner,"Smart video detection",batchEdit?"Done":download?"Start batch":"Use links");
        ((DockPanel)d.box.Content).Background=Brush("Surface");
        d.box.Width=Math.Min(735,SystemParameters.WorkArea.Width);
        d.box.MinHeight=Math.Min(420,SystemParameters.WorkArea.Height);
        d.Note(batchEdit?"Select the videos to include from this page. Clear the selection to skip this page.":"Choose the media to use for each page. Clear all choices to keep its original link. Other links in your batch stay in place.");
        var chooser=d.List("Page",pages.Select(x=>x.Source).ToArray(),pages[0].Source);
        var title=Note("",true);title.Margin=new Thickness(0,12,0,8);d.content.Children.Add(title);
        var hint=new TextBlock{TextWrapping=TextWrapping.Wrap,Foreground=Brush("Muted"),Margin=new Thickness(0,0,8,12)};
        d.content.Children.Add(hint);
        var bar=LinePanel();d.content.Children.Add(bar);
        var search=d.Field("Filter by player, title or site","");
        var results=new StackPanel();
        d.content.Children.Add(new ScrollViewer{Content=results,Margin=new Thickness(0,14,6,4),MaxHeight=Math.Max(100,Math.Min(245,SystemParameters.WorkArea.Height-490)),VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        Func<Discovery> current=()=>pages[chooser.SelectedIndex];
        Action paint=null;
        var count=Note("");count.Margin=new Thickness(0,8,0,2);d.content.Children.Add(count);
        Action tally=()=>{
            int n=pages.Sum(x=>x.Items.Count(i=>i.Selected));
            count.Text=batchEdit?n+" selected":n+" selected   ·   "+pages.Count(x=>!x.Items.Any(i=>i.Selected))+" original page(s) kept";
        };
        var launch=ActionButton("Scan in browser",()=>{
            var item=current();if(BrowserScan(d.box,item))paint();
        });
        if(!inBrowser)bar.Children.Add(launch);
        bar.Children.Add(ActionButton("Select all",()=>{
            if(batchEdit)SelectBatch(current(),true);
            else foreach(var item in current().Items)item.Selected=true;
            paint();
        }));
        bar.Children.Add(ActionButton("Clear selection",()=>{foreach(var item in current().Items)item.Selected=false;paint();}));
        bar.Children.Add(ActionButton("Copy selected",()=>{
            string value=String.Join(Environment.NewLine,pages.SelectMany(x=>x.Items).Where(i=>i.Selected).Select(i=>i.Url).Distinct());
            if(value.Length==0){d.warning.Text="Choose at least one link to copy.";return;}
            try{
                Clipboard.SetText(value);
                d.warning.Text=pages.SelectMany(p=>p.Items).Any(i=>i.Selected&&i.EmbeddingPage!="")?
                    "Copied player links only. Choose "+(batchEdit?"Done and then Use links":download?"Start batch":"Use links")+" to keep the containing page.":"Copied links to the clipboard.";
            }catch{d.warning.Text="Clipboard busy. Please try again.";}
        }));
        paint=()=>{
            var item=current();results.Children.Clear();d.warning.Text="";
            title.Text=(String.IsNullOrWhiteSpace(item.Title)?new Uri(item.Source).Host:item.Title)+"    ·    "+item.Items.Count+" found";
            title.ToolTip=title.Text;launch.IsEnabled=!item.Protected;
            hint.Text=item.Message!=""?item.Message:"Missing a video? Choose Scan in browser and press Play. Prefer a player link over separate streams of the same video.";
            foreach(var hit in item.Items.OrderByDescending(h=>h.Score).Where(h=>(h.Label+" "+h.Kind+" "+h.Url+" "+h.CustomTitle).IndexOf(search.Text.Trim(),StringComparison.OrdinalIgnoreCase)>=0)){
                var row=new DockPanel{LastChildFill=true};
                var cb=new CheckBox{IsChecked=hit.Selected,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,10,0)};
                cb.Click+=(s,e)=>{hit.Selected=cb.IsChecked==true;tally();};
                AddDock(row,cb,Dock.Left);
                var preview=ActionButton("Preview",()=>PreviewCandidate(d.box,hit,inBrowser));
                preview.Margin=new Thickness(0);AddDock(row,preview,Dock.Right);
                var rename=ActionButton("Title",()=>{
                    var titleDialog=new Dialog(d.box,"Custom video title","Save");
                    titleDialog.Note("Applies to this video and its output files. Leave blank to use the batch or source title.");
                    var field=titleDialog.Field("Title",hit.CustomTitle);field.MaxLength=96;
                    titleDialog.apply.Click+=(s,e)=>{hit.CustomTitle=Engine.CleanTitle(field.Text);titleDialog.box.Close();paint();};
                    titleDialog.box.ShowDialog();
                });
                AddDock(row,rename,Dock.Right);
                var tag=Note((hit.Score==4?"★ ":hit.Score==0?"Preview · ":"")+hit.Kind,true);tag.Foreground=Brush("Violet");
                AddDock(row,new Border{Child=tag,Background=Brush("Chip"),CornerRadius=new CornerRadius(7),Padding=new Thickness(9,5,9,5),VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(8,0,10,0)},Dock.Right);
                var body=new StackPanel();
                var text=Note(hit.CustomTitle!=""?hit.CustomTitle:hit.From+"   ·   "+hit.Label,true);
                body.Children.Add(text);
                var address=Note(hit.Url);address.Margin=new Thickness(0,3,0,0);body.Children.Add(address);
                body.Cursor=System.Windows.Input.Cursors.Hand;
                body.MouseLeftButtonUp+=(s,e)=>{hit.Selected=!hit.Selected;cb.IsChecked=hit.Selected;tally();};
                row.Children.Add(body);
                results.Children.Add(new Border{Child=row,Background=Brush("Field"),BorderBrush=Brush("Line"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(9),Margin=new Thickness(0,0,5,7),Padding=new Thickness(12)});
            }
            tally();
        };
        search.TextChanged+=(s,e)=>paint();
        chooser.SelectionChanged+=(s,e)=>paint();paint();
        d.Note(batchEdit?"Choose Done to return to scan results.":download?"Start batch uses the selected output settings. Cancel returns to Downloads.":"Use links returns to Downloads. Open Preview & select there to inspect streams and quality.");
        return d;
    }
    async void PreviewCandidate(Window owner,Candidate hit,bool inBrowser=false){
        var d=new Dialog(owner,"Video preview","Close");
        d.box.Width=Math.Min(570,SystemParameters.WorkArea.Width);
        d.Note(hit.Kind+"   ·   "+new Uri(hit.Url).Host);
        var hint=Note("Reading the selected link…");d.content.Children.Add(hint);
        var worker=new Worker();
        bool privateJob=inBrowser||Get<CheckBox>("Private").IsChecked==true;
        string referer=hit.EmbeddingPage!=""?hit.EmbeddingPage:ParentFor(hit.Url);
        var reading=Task.Run(()=>Media.Fetch(hit.Url,false,false,worker,referer));
        d.box.Closed+=(s,e)=>worker.Stop();
        d.box.Loaded+=async(s,e)=>{
            try{
                var m=await reading;
                if(worker.Stopped)return;
                hint.Text=hit.SuggestedTitle!=""?hit.SuggestedTitle:m.Title;hint.ToolTip=hint.Text;
                var art=new Image{MaxHeight=190,HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,12,0,6)};
                d.content.Children.Add(art);
                d.Note(String.Join("   ·   ",new[]{m.Channel,m.Duration>0?Studio.Time(m.Duration):""}.Where(x=>!String.IsNullOrEmpty(x))));
                var resolutions=m.Videos.Where(v=>v.Height>0).Select(v=>v.Height).Distinct().OrderByDescending(x=>x).Take(10).Select(x=>x+"p");
                d.Label("Available resolutions");
                d.Note(resolutions.Any()?String.Join("   ·   ",resolutions):"No resolution reported");
                long size=Estimate(m,opt);
                d.Label(opt.Format+"   ·   "+opt.Quality);
                d.Note(size>0?"Estimated size   ·   "+Studio.Size(size):"Size unavailable for this source");
                if(!privateJob){
                    if(cache.Count>=60)cache.Clear();
                    cache[MediaKey(hit.Url,false,referer)]=m;
                    if(!String.IsNullOrEmpty(m.Thumb))art.Source=await Photo(m.Thumb);
                }
            }catch(Exception ex){if(!worker.Stopped)hint.Text=Engine.EmbedError(ex.Message)?"Paste the page containing the video and use Find videos.":"Preview unavailable. Check the original page."; }
        };
        d.box.ShowDialog();
        try{await reading;}catch{}
    }
    bool BrowserScan(Window owner,Discovery item,bool privateJob=false,bool direct=false,string initial=null){
        if(item.Protected)return false;
        bool accepted=false,manual=false;
        var live=new Discovery(initial??item.Source);
        bool remember=lib.RememberSites&&!privateJob&&Get<CheckBox>("Private").IsChecked!=true;
        var win=new Window{Title="Downverse   ·   Manual browser",Owner=owner,Width=Math.Min(1160,SystemParameters.WorkArea.Width),Height=Math.Min(770,SystemParameters.WorkArea.Height),WindowStartupLocation=WindowStartupLocation.CenterOwner,ShowInTaskbar=false,MinWidth=720,MinHeight=445,Background=Brush("Base")};
        var frame=new DockPanel{Margin=new Thickness(16)};win.Content=frame;
        var row=new DockPanel{Margin=new Thickness(0,0,0,12)};AddDock(frame,row,Dock.Top);
        var address=new TextBox{Text=live.Source,MaxLength=16000,VerticalContentAlignment=VerticalAlignment.Center,Padding=new Thickness(8,4,8,4)};
        var footer=Note(remember?"Saved session   ·   Check the address before signing in.":"Private session   ·   Sign-ins are temporary.");
        footer.Margin=new Thickness(0,10,0,0);AddDock(frame,footer,Dock.Bottom);
        var side=new StackPanel{Margin=new Thickness(14,0,4,0)};
        AddDock(frame,new ScrollViewer{Width=278,Content=side,VerticalScrollBarVisibility=ScrollBarVisibility.Auto},Dock.Right);
        var heading=Note("Select videos",true);side.Children.Add(heading);
        var info=new TextBlock{Text="Opening page…",TextWrapping=TextWrapping.Wrap,Foreground=Brush("Muted"),Margin=new Thickness(0,8,0,10)};
        side.Children.Add(info);
        var list=new StackPanel();
        var done=ActionButton(direct?"Use selected":"Confirm selection",()=>{accepted=true;win.Close();},"Primary");
        done.IsEnabled=false;done.Height=38;done.Margin=new Thickness(0,0,0,12);
        Action tally=()=>{
            int n=live.Items.Count(h=>h.Selected);
            heading.Text=live.Items.Count+" found   ·   "+n+" selected";
            done.IsEnabled=n>0&&!live.Protected;
        };
        Action draw=()=>{
            if(!manual){
                var one=live.SingleVideo();
                foreach(var h in live.Items)h.Selected=h==one;
            }
            list.Children.Clear();
            foreach(var hit in live.Items.OrderByDescending(h=>h.Score)){
                var uri=new Uri(hit.Url);
                var body=new StackPanel{Width=184};
                body.Children.Add(Note(hit.Kind+"   ·   "+uri.Host,true));
                body.Children.Add(Note(uri.AbsolutePath));
                var check=new CheckBox{Content=body,ToolTip=hit.Url,IsChecked=hit.Selected,Margin=new Thickness(0,5,0,7)};
                check.Click+=(s,e)=>{manual=true;hit.Selected=check.IsChecked==true;tally();};
                list.Children.Add(check);
            }
            tally();
        };
        try{
            string root=testing?Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"PlayerTest"):BrowserRoot(lib.WebProfile);
            using(var watcher=new Playback(root,live,text=>{info.Text=text;draw();},remember){FollowNavigation=true}){
                var badge=PlayerTools(win,side,()=>watcher,msg=>info.Text=msg,()=>{
                    manual=true;draw();info.Text="Player selected. Check the address below before continuing.";
                });
                side.Children.Add(done);
                side.Children.Add(new TextBlock{Text="Press Play, then check a stream below. You can also choose Pick on page and click a purple label.",TextWrapping=TextWrapping.Wrap,Foreground=Brush("Muted"),Margin=new Thickness(0,0,0,10)});
                side.Children.Add(list);
                watcher.BlockerStatus+=text=>{badge.Text=text;badge.ToolTip=text;};
                NavigationBar(row,address,()=>watcher,()=>{
                    var link=LinkSpec.Address(address.Text);
                    if(link=="")info.Text="Enter a valid HTTP or HTTPS page.";
                    else if(watcher.View.CoreWebView2!=null)watcher.View.CoreWebView2.Navigate(link);
                    return Task.FromResult(0);
                });
                watcher.LocationChanged+=uri=>{
                    manual=false;address.Text=uri.AbsoluteUri;address.CaretIndex=0;
                    address.Foreground=Brush(uri.Scheme=="https"?"Ink":"Error");draw();
                };
                frame.Children.Add(watcher.View);
                win.Loaded+=async(s,e)=>{
                    try{await watcher.Start();}
                    catch(Exception ex){if(win.IsVisible)info.Text="Browser unavailable. "+ex.Message;}
                };
                win.ShowDialog();
                if(!accepted||live.Protected||!live.Items.Any(h=>h.Selected))return false;
                item.Items.Clear();item.Items.AddRange(live.Items);
                item.Title=live.Title;item.DocumentUrl=live.DocumentUrl;item.Incomplete=live.Incomplete;
                item.Message="Manual selection saved. Check the selected links before continuing.";
                return true;
            }
        }catch(Exception ex){item.Message="Browser scan unavailable. "+ex.Message;if(direct)Alert(item.Message);return false;}
    }
}
}
