using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using System.Threading;
using System.Threading.Tasks;

namespace Drift {
partial class App {
    string cardCourse="";
    // Keep large imports from launching hundreds of extractor processes.
    readonly SemaphoreSlim titleSlots=new SemaphoreSlim(2);
    async Task ReadCardTitle(string url,string parent,bool playlist,TitleField title,CancellationToken cancel,bool render,Action<Candidate> pair){
        var key=MediaKey(url,playlist,parent);
        string pageTitle="";
        try{
            await Task.Delay(800,cancel);
            await titleSlots.WaitAsync(cancel);
            try{
                cancel.ThrowIfCancellationRequested();
                if(parent==""&&!playlist&&Detect.IsPage(url)){
                    var result=await ResolvePage(url,render,cancel,true);
                    cancel.ThrowIfCancellationRequested();
                    if(result.Protected)return;
                    var single=result.SingleVideo();
                    if(single!=null){
                        pair(single);
                        url=single.Url;parent=single.EmbeddingPage;key=MediaKey(url,playlist,parent);
                        pageTitle=single.SuggestedTitle;
                        if(pageTitle!="")title.Suggest(pageTitle,"Page title");
                        else if(!String.IsNullOrWhiteSpace(single.Label)&&single.Label!=new Uri(url).Host)title.Suggest(single.Label,"Player title");
                    }else if(result.Items.Count>0){title.Suggest(result.Title,"Page title");return;}
                }
                if(RecentMedia(key)==null){
                    var worker=new Worker();
                    using(cancel.Register(worker.Stop)){
                        var m=await Task.Run(()=>Media.Fetch(url,false,playlist,worker,parent),cancel);
                        cancel.ThrowIfCancellationRequested();
                        if(cache.Count>=60)cache.Clear();
                        cache[key]=m;
                    }
                }
                if(pageTitle=="")ShowSourceTitle(title,url,parent,playlist);
            }finally{titleSlots.Release();}
        }catch(OperationCanceledException){}
        catch(Exception){/* An unavailable preview must not prevent queueing. */}
    }
    internal static List<LinkSpec> ReadCards(string input){
        var output=new List<LinkSpec>();
        foreach(string raw in input.Split('\n')){
            string line=raw.Trim();
            if(line==""||line.StartsWith("#"))continue;
            LinkSpec spec;
            if(LinkSpec.LooksLike(line))spec=LinkSpec.Read(line);
            else {
                var cols=new List<string>();bool quoted=false;var word=new System.Text.StringBuilder();
                char sep=line.Contains("\t")?'\t':',';
                for(int i=0;i<line.Length;i++){
                    if(line[i]=='"'){
                        if(quoted&&i+1<line.Length&&line[i+1]=='"'){word.Append('"');i++;}
                        else quoted=!quoted;
                    }else if(line[i]==sep&&!quoted){cols.Add(word.ToString().Trim());word.Clear();}
                    else word.Append(line[i]);
                }
                cols.Add(word.ToString().Trim());
                if(cols[0].Equals("url",StringComparison.OrdinalIgnoreCase))continue;
                if(quoted||cols.Count>5)throw new Exception("Expected URL, page, title, format and quality.");
                while(cols.Count<5)cols.Add("");
                spec=new LinkSpec{Url=LinkSpec.Address(cols[0]),Page=cols[1],Title=cols[2],Format=cols[3],Quality=cols[4]};
            }
            if(spec==null||spec.Url==""||spec.Page!=""&&LinkSpec.Address(spec.Page)=="")throw new Exception("Check link "+(output.Count+1)+".");
            output.Add(spec);
        }
        return output;
    }
    internal void UseCards(List<LinkSpec> items,string course){
        var text=String.Join(Environment.NewLine,items.Select(c=>c.Url));
        if(text.Length>links.MaxLength)throw new Exception("Use fewer cards.");
        ClearOnline();picks.Clear();links.Text=text;
        foreach(var c in items)commandOptions[c.Url]=c;
        cardCourse=course;Count();
    }
    internal Dialog CardEditor(Window owner,string course=""){
        int bad,dupes;
        var entries=Inputs(out bad,out dupes);
        var d=new Dialog(owner,"Download cards","Start downloads");
        ((DockPanel)d.box.Content).Background=Brush("Surface");
        d.box.Width=Math.Min(824,SystemParameters.WorkArea.Width);
        d.Note("Each card keeps its page, filename and output together. A page with one clear video fills the player and page fields automatically.");
        var destinations=new List<Course>{new Course{Id="",Name="No course"}};
        destinations.AddRange(lib.Courses);
        var courseBox=d.List("Add completed files to",destinations.Select(c=>c.Name).ToArray(),(destinations.FirstOrDefault(c=>c.Id==(course==""?cardCourse:course))??destinations[0]).Name);
        var panel=new StackPanel();
        var readers=new List<Func<LinkSpec>>();
        var headings=new List<TextBlock>();
        var fields=new List<TextBox>();
        var stops=new Dictionary<TextBox,Action>();
        d.box.Closed+=(s,e)=>{foreach(var stop in stops.Values)stop();};
        var actions=new WrapPanel{Margin=new Thickness(0,6,0,12)};
        d.content.Children.Add(actions);
        var scroll=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,MaxHeight=Math.Max(170,Math.Min(400,SystemParameters.WorkArea.Height-350)),Content=panel};
        d.content.Children.Add(scroll);
        Action<LinkSpec> add=c=>{
            var box=new Dialog();
            var tile=new Border{Style=(Style)Application.Current.FindResource("Card"),Child=box.content,Padding=new Thickness(16),Margin=new Thickness(0,0,8,12),Background=Brush("Field")};
            panel.Children.Add(tile);
            var h=new DockPanel();box.content.Children.Add(h);
            var url=box.Field("Video or playlist URL",c.Url);
            var pageField=box.Field("Embedding page (optional)",c.Page);
            var line=new Grid();box.content.Children.Add(line);
            foreach(var width in new[]{2.0,1.0,1.25})line.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(width,GridUnitType.Star)});
            Func<int,Dialog> column=i=>{var part=new Dialog();Grid.SetColumn(part.content,i);line.Children.Add(part.content);return part;};
            var nameColumn=column(0);
            var title=nameColumn.Field("Title",c.Title);title.MaxLength=96;
            var name=new TitleField(title,(TextBlock)nameColumn.content.Children[0]);
            CancellationTokenSource lookup=null;
            Action stop=()=>{
                if(lookup!=null){lookup.Cancel();lookup.Dispose();lookup=null;}
            };
            stops[url]=stop;
            bool pairing=false;
            string autoUrl="",streamTitle=c.SuggestedTitle;
            Action suggest=async ()=>{
                if(pairing)return;
                stop();
                var source=LinkSpec.Address(url.Text);
                var parent=LinkSpec.Address(pageField.Text);
                if(source==""||parent==""&&pageField.Text.Trim()!=""){name.Suggest("");return;}
                parent=Engine.ParentPage(parent,source);
                var playlist=PlaylistFor(source);
                ShowSourceTitle(name,source,parent,playlist);
                if(!AutomaticPreviews||!fields.Contains(url)||fields.IndexOf(url)>=12||RecentMedia(MediaKey(source,playlist,parent))!=null)return;
                lookup=new CancellationTokenSource();
                await ReadCardTitle(source,parent,playlist,name,lookup.Token,fields.Count==1,hit=>{
                    pairing=true;streamTitle=hit.SuggestedTitle;
                    try{pageField.Text=hit.EmbeddingPage;autoUrl=url.Text=hit.Url;}
                    finally{pairing=false;}
                });
            };
            pageField.TextChanged+=(s,e)=>{if(!pairing)autoUrl=streamTitle="";suggest();};
            var types=Engine.Video.Concat(Engine.Audio).Distinct().ToArray();
            var format=column(1).List("Format",types,types.FirstOrDefault(x=>x.Equals(c.Format,StringComparison.OrdinalIgnoreCase))??opt.Format);
            Func<bool> audio=()=>Engine.Audio.Contains((string)format.SelectedItem)&&(string)format.SelectedItem!="Original";
            Func<string[]> choices=()=>audio()?Engine.Rates:Engine.Resolutions;
            var quality=column(2).List("Quality",choices(),choices().FirstOrDefault(x=>x.StartsWith(c.Quality==""?opt.Quality:c.Quality,StringComparison.OrdinalIgnoreCase)));
            format.SelectionChanged+=(s,e)=>{quality.ItemsSource=choices();quality.SelectedIndex=0;};
            url.TextChanged+=(s,e)=>{
                if(pairing)return;
                streamTitle="";
                if(autoUrl!=""&&url.Text!=autoUrl){
                    autoUrl="";pairing=true;
                    try{pageField.Clear();}finally{pairing=false;}
                }
                if(!LinkSpec.LooksLike(url.Text)){suggest();return;}
                stop();name.Suggest("");
                var parsed=LinkSpec.Read(url.Text);if(parsed==null)return;
                name.SetCustom(parsed.Title);pageField.Text=parsed.Page;url.Text=parsed.Url;
                if(parsed.Format!="")format.SelectedItem=parsed.Format;
            };
            Func<LinkSpec> read=()=>{
                string address=LinkSpec.Address(url.Text),parent=LinkSpec.Address(pageField.Text);
                if(address==""||parent==""&&pageField.Text.Trim()!="")throw new Exception("Enter a valid video and optional page on each card.");
                return new LinkSpec{Url=address,Page=parent,Title=name.Custom,SuggestedTitle=streamTitle,Format=(string)format.SelectedItem,Quality=(string)quality.SelectedItem};
            };
            readers.Add(read);
            var heading=Note("Download "+readers.Count.ToString("00"),true);headings.Add(heading);fields.Add(url);
            suggest();
            AddDock(h,ActionButton("Remove",()=>{readers.Remove(read);panel.Children.Remove(tile);
                stop();stops.Remove(url);headings.Remove(heading);fields.Remove(url);
                for(int i=0;i<headings.Count;i++)headings[i].Text="Download "+(i+1).ToString("00");
            }),Dock.Right);
            h.Children.Add(heading);
        };
        int index=0;
        foreach(var u in entries){
            LinkSpec saved;commandOptions.TryGetValue(u,out saved);
            add(new LinkSpec{Url=u,Page=ParentFor(u),SuggestedTitle=SuggestedName(u,ParentFor(u),PlaylistFor(u)),Title=TitleFor(u,mainTitle.Custom,entries.Count,++index),Format=CommandFormat(u),Quality=saved==null?"":saved.Quality});
        }
        if(entries.Count==0)add(new LinkSpec{Page=embedBox.Text,Title=mainTitle.Custom});
        actions.Children.Add(ActionButton("+ Add card",()=>{add(new LinkSpec());scroll.ScrollToBottom();}));
        actions.Children.Add(ActionButton("Import CSV or text",()=>{
            var f=new OpenFileDialog{Filter="Links or CSV|*.csv;*.tsv;*.txt"};
            if(f.ShowDialog(d.box)!=true)return;
            try{
                if(new FileInfo(f.FileName).Length>1000000)throw new Exception("Use a file under 1 MB.");
                var cards=ReadCards(File.ReadAllText(f.FileName));
                if(cards.Count==0||cards.Count+readers.Count>250)throw new Exception("Import 1–249 cards at a time.");
                if(readers.Count==1&&entries.Count==0&&fields[0].Text==""){foreach(var stop in stops.Values)stop();stops.Clear();readers.Clear();headings.Clear();fields.Clear();panel.Children.Clear();}
                foreach(var card in cards)add(card);
                scroll.ScrollToBottom();
            }catch(Exception ex){d.warning.Text=ex.Message;}
        }));
        Action<bool> accept=start=>{
            try{
                var items=readers.Select(r=>r()).ToList();
                if(items.Count==0||items.Select(c=>Engine.Key(c.Url,PlaylistFor(c.Url))).Distinct().Count()!=items.Count)throw new Exception("Add at least one link and remove duplicate cards.");
                var id=destinations[courseBox.SelectedIndex].Id;
                if(id!=""&&Get<CheckBox>("Private").IsChecked==true)throw new Exception("Private downloads cannot be saved to courses.");
                UseCards(items,id);d.box.Close();if(start)Enqueue();
            }catch(Exception ex){d.warning.Text=ex.Message;}
        };
        actions.Children.Add(ActionButton("Keep in Downloads",()=>accept(false)));
        d.apply.Click+=(s,e)=>accept(true);
        return d;
    }
    void EditCards(string course=""){
        if(page!="Home")Page("Home");
        StopAnalysis();
        CardEditor(window,course).box.ShowDialog();
        if(!closing&&!submitting&&page=="Home"&&!String.IsNullOrWhiteSpace(OnlineText))Count();
    }
}
}
