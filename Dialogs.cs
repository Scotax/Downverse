using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Text.RegularExpressions;
using System.Collections.Generic;

namespace Drift {
partial class App {
    internal class Dialog {
        public Window box;
        public StackPanel content = new StackPanel();
        public TextBlock warning;
        public Button apply;
        public Dialog() {}
        public Dialog(Window owner,string title,string action) {
            box=new Window { Owner=owner, Title="Downverse", Width=484, MaxHeight=Math.Min(760,SystemParameters.WorkArea.Height),
                SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner,
                ResizeMode=ResizeMode.NoResize, Background=Brush("Surface"), ShowInTaskbar=false };
            var panel=new DockPanel { Margin=new Thickness(26,22,26,24) };
            box.Content=panel;
            var heading=new TextBlock {Text=title,FontWeight=FontWeights.SemiBold,FontSize=21,Margin=new Thickness(0,0,0,18)};
            DockPanel.SetDock(heading,Dock.Top);panel.Children.Add(heading);
            var buttons=new StackPanel {Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,18,0,0)};
            DockPanel.SetDock(buttons,Dock.Bottom);panel.Children.Add(buttons);
            if(action!="Close") buttons.Children.Add(new Button {Content="Cancel", IsCancel=true, Margin=new Thickness(0,0,10,0)});
            apply=new Button { Content=action, Style=(Style)Application.Current.FindResource("Primary"), Height=38, MinWidth=94, IsCancel=action=="Close" };
            buttons.Children.Add(apply);
            warning=new TextBlock {Foreground=Brush("Error"),TextWrapping=TextWrapping.Wrap};
            DockPanel.SetDock(warning,Dock.Bottom);panel.Children.Add(warning);
            panel.Children.Add(new ScrollViewer {Content=content,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        }
        public void Note(string text) {
            content.Children.Add(new TextBlock {Text=text,FontSize=13,Foreground=Brush("Muted"),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,2,4,10)});
        }
        public Button Button(string label,Action click) {
            var b=new Button{Content=label,Style=(Style)Application.Current.FindResource("Light"),Margin=new Thickness(0,5,6,5)};
            b.Click+=(s,e)=>click();content.Children.Add(b);return b;
        }
        public ComboBox List(string label,string[] choices,string selected) {
            Label(label);
            var b=new ComboBox{ItemsSource=choices,SelectedIndex=Math.Max(0,Array.IndexOf(choices,selected)),Margin=new Thickness(0,0,6,6)};
            content.Children.Add(b);return b;
        }
        public void Label(string text) {
            content.Children.Add(new TextBlock {Text=text,TextWrapping=TextWrapping.Wrap,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,8,0,6)});
        }
        public CheckBox Check(string text,bool value) {
            var input=new CheckBox { Content=text, IsChecked=value, Margin=new Thickness(0,5,0,9) };
            content.Children.Add(input); return input;
        }
        public TextBox Field(string label,string value) {
            Label(label);
            var input=new TextBox {Text=value, Margin=new Thickness(0,0,5,5)};
            content.Children.Add(input); return input;
        }
    }
    void Advanced() {
        var d=new Dialog(window,"More options","Apply");
        d.Note("Set one or both times for a clip. Clear both for the entire file.");
        var start=d.Field("Start (hh:mm:ss or seconds)",opt.Start);
        var end=d.Field("End",opt.End);
        var split=d.Check("Split into separate chapter files",opt.Split);
        var level=d.Check("Normalize audio loudness",opt.Normalize);
        var meta=d.Check("Embed metadata and chapters when available",opt.Metadata);
        var encoder=d.List("Converter video encoder",new[]{"Auto","CPU","h264_nvenc","h264_qsv","h264_amf"},opt.Encoder);
        d.Note("Auto tries NVIDIA, Intel and AMD H.264 hardware, then CPU. WebM uses CPU.");
        var organize=d.List("Folder organization",new[]{"Flat","Channel","Playlist","Year","Format","Upload date","Category"},opt.Organize);
        var plus=new Dictionary<string,CheckBox>();
        d.Label("Additional outputs");
        foreach(string fmt in Engine.Video.Concat(Engine.Audio).Where(v=>v!="Original"))plus[fmt]=d.Check(fmt,opt.Extras.Split(',').Contains(fmt));
        if(local)d.Button("Encoding, metadata and audio",ProOptions);
        int webStart=d.content.Children.Count;
        var naming=d.List("Filename order",new[]{"Title first","Channel first","Date first"},opt.Naming);
        var track=d.Field("Preferred audio language (optional code)",opt.Track);
        var only=d.Check("Only download the thumbnail (JPG)",opt.ThumbnailOnly);
        var cover=d.Check("Save the thumbnail as a separate file",opt.Cover);
        var subs=d.Check("Save subtitles as separate SRT files",opt.Subs);
        var auto=d.Check("Include automatic captions when available",opt.AutoSubs);
        var lang=d.Field("Subtitle languages",opt.Languages);
        d.Note("Use language codes like en,hi,ja or all.");
        Action update=()=>{auto.IsEnabled=lang.IsEnabled=subs.IsChecked==true;};
        subs.Click+=(s,e)=>update(); update();
        var range=d.Field("Playlist items",PlaylistRange);
        d.Note("Use 1-10 or 1,3,5-8. Leave blank for all items. This only applies when Download playlist is on.");
        var speed=d.Field("Speed limit per download (MB/s)",opt.Limit);
        d.Note("Leave blank for unlimited speed.");
        if(local)for(int i=webStart;i<d.content.Children.Count;i++)d.content.Children[i].Visibility=Visibility.Collapsed;
        d.apply.Click+=(s,e)=>{
            string from=start.Text.Trim(),to=end.Text.Trim();
            try {
                if(Studio.Seconds(from)>=Studio.Seconds(to) && to!="")throw new Exception("End must be later than start.");
                if((from!=""||to!="")&&split.IsChecked==true)throw new Exception("Use trimming or chapter splitting separately.");
                if(!local && split.IsChecked==true && level.IsChecked==true)throw new Exception("Use the converter to normalize split chapters together.");
                if(!Regex.IsMatch(track.Text.Trim(),@"^[a-zA-Z0-9-]{0,32}$"))throw new Exception("Use a language code such as en or hi.");
            }catch(Exception ex){d.warning.Text=ex.Message;return;}
            string l=lang.Text.Trim(),r=range.Text.Replace(" ",""),limit=speed.Text.Trim();
            if(subs.IsChecked==true && !Regex.IsMatch(l,@"^[a-zA-Z0-9-]+(,[a-zA-Z0-9-]+)*$")) {d.warning.Text="Enter comma-separated language codes.";return;}
            if(r!="" && !Regex.IsMatch(r,@"^[1-9]\d{0,6}(-[1-9]\d{0,6})?(,[1-9]\d{0,6}(-[1-9]\d{0,6})?)*$")) {d.warning.Text="Use positive item numbers or ranges.";return;}
            if(limit!="" && (!Regex.IsMatch(limit,@"^[0-9]{1,5}(\.[0-9]{1,3})?$") || !Regex.IsMatch(limit,@"[1-9]"))) {d.warning.Text="Use a positive speed such as 1.5.";return;}
            opt.Extras=String.Join(",",plus.Where(x=>x.Value.IsChecked==true).Select(x=>x.Key));
            opt.Start=from;opt.End=to;opt.Split=split.IsChecked==true;opt.Normalize=level.IsChecked==true;
            Get<CheckBox>("Level").IsChecked=opt.Normalize;
            opt.Track=track.Text.Trim();opt.ThumbnailOnly=only.IsChecked==true;
            opt.Encoder=(string)encoder.SelectedItem;opt.Organize=(string)organize.SelectedItem;opt.Naming=(string)naming.SelectedItem;
            opt.Metadata=meta.IsChecked==true;opt.Cover=cover.IsChecked==true;
            opt.Subs=subs.IsChecked==true;opt.AutoSubs=auto.IsChecked==true; opt.Languages=l;if(opt.Playlist)opt.Range=r;else automaticRange=r;opt.Limit=limit;
            Count();Save();d.box.Close();
        };
        d.box.ShowDialog();
    }
    void Details(Entry j) {
        var d=new Dialog(window,"Download details","Close");
        var o=j.Settings;
        d.Note(o.Format+"  ·  "+(o.Audio && !Engine.Lossy(o.Format)?"Source quality":o.Quality)+"  ·  "+j.State);
        if(j.State=="Failed")d.Note(Engine.Advice(j.Error));
        if(!j.Local&&!history&&j.State!="Done"&&j.State!="Running"){
            var custom=d.Field("Custom title (optional)",j.CustomTitle);custom.MaxLength=96;
            d.Button("Save title",()=>{
                if(active.ContainsKey(j)||j.State=="Done"){d.warning.Text="Pause the job before changing its title.";return;}
                j.CustomTitle=Engine.CleanTitle(custom.Text);j.Refresh();Save();d.box.Close();
            });
            if(j.State=="Failed"&&Engine.EmbedError(j.Error)){
                var origin=d.Field("Page where this video is embedded",j.EmbeddingPage);
                d.Note("Paste the actual page address from your browser. If it needs sign-in, choose Scan in browser.");
                d.Button("Find video on this page",()=>{
                    int bad,dupes;
                    var linksFound=Engine.Parse(origin.Text,out bad,out dupes);
                    if(bad!=0||linksFound.Count!=1||linksFound[0]==j.Url){
                        d.warning.Text="Enter one containing page, not the player URL.";return;
                    }
                    j.CustomTitle=Engine.CleanTitle(custom.Text);Save();d.box.Close();
                    RepairEmbed(j,linksFound[0]);
                });
            }
        }
        if(!history && j.State!="Done") {
            var priority=d.List("Priority",new[]{"Low","Normal","High"},null);priority.SelectedIndex=j.Priority+1;
            priority.SelectionChanged+=(s,e)=>{j.Priority=priority.SelectedIndex-1;j.Refresh();Save();};
            if(!j.Local){
                var limit=d.Field("Speed limit (MB/s, blank for unlimited)",o.Limit);
                d.Button("Apply limit on next start",()=>{
                    if(limit.Text!="" && (!Regex.IsMatch(limit.Text,@"^\d{1,5}(\.\d{1,3})?$")||Studio.Number(limit.Text)<=0)){d.warning.Text="Enter a positive number.";return;}
                    o.Limit=limit.Text;Save();d.box.Close();
                });
            }
            if(j.Due>DateTime.UtcNow.Ticks)d.Button("Start now",()=>{j.Due=0;Pump();Save();d.box.Close();});
        }
        var lines = new List<string>{j.Title,j.Url,"",o.Folder};
        foreach(string file in j.Files()){
            lines.Add(file);
            if(System.IO.File.Exists(file))d.Button("Show "+System.IO.Path.GetFileName(file),()=>OpenFolder(o.Folder,file));
        }
        if(!String.IsNullOrEmpty(j.Recovery))d.Note(j.Recovery);
        if(j.Error!=null) lines.Add("\n"+j.Error);
        if(logs.ContainsKey(j)) lines.AddRange(logs[j]);
        var info=new TextBox {IsReadOnly=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            MaxHeight=360,Text=String.Join(Environment.NewLine,lines).Trim()};
        d.content.Children.Add(info);
        var reuse=new Button {Content="Add to input",Margin=new Thickness(0,10,0,0),Style=(Style)Application.Current.FindResource("Light")};
        reuse.Click+=(s,e)=>{
            Page(j.Local?"Converter":"Home");Append(j.Url);
            if(!j.Local){
                selections[j.Url]=new Candidate{Url=j.Url,EmbeddingPage=j.EmbeddingPage,CustomTitle=j.CustomTitle};
                if(links.Text.Trim()==j.Url){mainTitle.SetCustom(j.CustomTitle);selections[j.Url].CustomTitle="";}
                Count();
            }
            d.box.Close();
        };
        d.content.Children.Add(reuse);
        d.box.ShowDialog();
    }
}
}
