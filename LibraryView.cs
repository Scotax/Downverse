using System;
using System.Linq;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Input;
using System.Windows.Threading;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Diagnostics;
using Microsoft.Win32;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Drift {
class MediaFile {
    public Entry Job;
    public string Path,Title,Extension,Date;
    public bool Found;
    public long Size;
}
partial class App {
    static Button ActionButton(string text,Action action,string style="Light"){
        var b=new Button{Content=text,Style=(Style)Application.Current.FindResource(style),Margin=new Thickness(0,0,6,0)};
        b.Click+=(s,e)=>action();return b;
    }
    static TextBlock Note(string text,bool title=false){
        return new TextBlock{Text=text,ToolTip=text,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center,
            Foreground=Brush(title?"Ink":"Muted"),FontWeight=title?FontWeights.SemiBold:FontWeights.Normal,FontSize=title?14:13};
    }
    static void AddDock(DockPanel p,UIElement item,Dock where){
        DockPanel.SetDock(item,where);p.Children.Add(item);
    }
    static StackPanel LinePanel(){return new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};}
    public static List<MediaFile> Inventory(Library library){
        var files=new List<MediaFile>();var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var j in library.History)
        foreach(string file in j.Files()){
            if(!seen.Add(file))continue;
            try{
                var info=new FileInfo(file);
                long date=j.Finished>0?j.Finished:info.Exists?info.LastWriteTimeUtc.Ticks:0;
                files.Add(new MediaFile{Path=file,Title=Path.GetFileNameWithoutExtension(file),Job=j,Found=info.Exists,
                    Size=info.Exists?info.Length:0,Extension=info.Extension.TrimStart('.').ToUpperInvariant(),
                    Date=date>0?new DateTime(date,DateTimeKind.Utc).ToLocalTime().ToString("yyyy-MM-dd"):""});
            }catch{}
        }
        return files;
    }
    string libraryQuery="",collection="All files";
    int generation;
    readonly System.Threading.SemaphoreSlim thumbnailSlots=new System.Threading.SemaphoreSlim(2);
    readonly Dictionary<string,ImageSource> localArt=new Dictionary<string,ImageSource>();
    async void LibraryArt(Image image,MediaFile f,int gen){
        if(lib.Lean || !f.Found || !Regex.IsMatch(f.Extension,"^(MP4|MKV|MOV|WEBM|AVI|PNG|JPG|JPEG|WEBP|M4V)$"))return;
        ImageSource src;
        if(localArt.TryGetValue(f.Path,out src)){image.Source=src;return;}
        await thumbnailSlots.WaitAsync();
        try{
            if(gen!=generation || !history)return;
            src=await Task.Run(()=>Studio.PreviewImage(f.Path,false));
            if(src!=null&&gen==generation){if(localArt.Count>=160)localArt.Clear();localArt[f.Path]=src;image.Source=src;}
        }catch{}finally{thumbnailSlots.Release();}
    }
    void OpenLibrary(){
        int gen=++generation;
        var host=Get<Grid>("LibraryPage");host.Children.Clear();
        var layout=new DockPanel();host.Children.Add(layout);
        var top=LinePanel();top.Margin=new Thickness(0,0,0,16);AddDock(layout,top,System.Windows.Controls.Dock.Top);
        var files=Inventory(lib);
        var found=files.Where(f=>f.Found).ToList();
        foreach(string label in new[]{files.Count+" files",Studio.Size(found.Sum(f=>(double)f.Size))+" on disk",files.Count(f=>lib.Stars.Contains(f.Path))+" favorites",(files.Count-found.Count)+" missing"}){
            top.Children.Add(new Border{Background=Brush("Surface"),CornerRadius=new CornerRadius(10),Padding=new Thickness(14,11,14,11),Margin=new Thickness(0,0,10,0),Child=Note(label,true)});
        }
        var controls=new DockPanel{Margin=new Thickness(0,0,0,16)};
        AddDock(layout,controls,System.Windows.Controls.Dock.Top);
        AddDock(controls,ActionButton(lib.GridView?"List view":"Grid view",()=>{lib.GridView=!lib.GridView;Save();OpenLibrary();}),System.Windows.Controls.Dock.Right);
        AddDock(controls,ActionButton("Refresh",()=>{localArt.Clear();OpenLibrary();}),System.Windows.Controls.Dock.Right);
        var groups=new[]{"All files","Favorites","Missing files"}.Concat(lib.Collections.Values.Where(x=>!String.IsNullOrWhiteSpace(x)).Distinct().OrderBy(x=>x)).ToArray();
        var group=new ComboBox{ItemsSource=groups,SelectedIndex=Math.Max(0,Array.IndexOf(groups,collection)),Width=165,Margin=new Thickness(12,0,12,0)};
        AddDock(controls,group,System.Windows.Controls.Dock.Right);
        var search=new TextBox{Text=libraryQuery,Padding=new Thickness(10,7,10,7)};
        var hint=Note("Search by title, channel, format or YYYY-MM-DD");hint.IsHitTestVisible=false;hint.Margin=new Thickness(12,0,0,0);
        var field=new Grid();field.Children.Add(search);field.Children.Add(hint);controls.Children.Add(field);
        var scroll=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        layout.Children.Add(scroll);
        Action show=()=>{
            gen=++generation;hint.Visibility=Show(search.Text=="");collection=(string)group.SelectedItem;libraryQuery=search.Text;
            Panel list=lib.GridView?(Panel)new WrapPanel():new StackPanel();
            scroll.Content=list;scroll.ScrollToHome();
            foreach(var f in files){
                string name;lib.Collections.TryGetValue(f.Path,out name);
                if(group.SelectedIndex==1&&!lib.Stars.Contains(f.Path)||group.SelectedIndex==2&&f.Found||group.SelectedIndex>2&&name!=collection)continue;
                if((f.Title+" "+f.Job.Title+" "+f.Job.Channel+" "+f.Extension+" "+f.Date+" "+name).IndexOf(libraryQuery,StringComparison.OrdinalIgnoreCase)<0)continue;
                var body=new DockPanel();
                var card=new Border{Child=body,Style=(Style)Application.Current.FindResource("Card"),Margin=new Thickness(0,0,12,12),Padding=new Thickness(12)};
                if(lib.GridView)card.Width=242;
                var thumb=new Grid{Width=lib.GridView?216:108,Height=lib.GridView?112:68,ClipToBounds=true,Background=Brush("Chip"),Margin=lib.GridView?new Thickness(0,0,0,10):new Thickness(0,0,14,0)};
                var fallback=Note(f.Found?f.Extension:"Missing",true);fallback.HorizontalAlignment=HorizontalAlignment.Center;thumb.Children.Add(fallback);
                var image=new Image{Stretch=Stretch.UniformToFill};thumb.Children.Add(image);
                if(f.Job.Picture!=null && f.Job.Count==1)image.Source=f.Job.Picture;else LibraryArt(image,f,gen);
                if(f.Job.Duration>0)thumb.Children.Add(new Border{VerticalAlignment=VerticalAlignment.Bottom,HorizontalAlignment=HorizontalAlignment.Right,CornerRadius=new CornerRadius(5),Margin=new Thickness(4),Padding=new Thickness(6,2,6,2),Background=Color("#B0000000"),Child=new TextBlock{Text=f.Job.DurationText,Foreground=Brushes.White,FontSize=11}});
                AddDock(body,thumb,lib.GridView?System.Windows.Controls.Dock.Top:System.Windows.Controls.Dock.Left);
                var actions=LinePanel();actions.Margin=lib.GridView?new Thickness(0,9,0,0):new Thickness(10,0,0,0);
                var play=ActionButton("\uE768",()=>Play(f),"Icon");play.ToolTip="Play or preview";play.IsEnabled=f.Found;
                var star=ActionButton(lib.Stars.Contains(f.Path)?"\uE735":"\uE734",()=>{
                    if(!lib.Stars.Remove(f.Path))lib.Stars.Add(f.Path);Save();OpenLibrary();
                },"Icon");star.ToolTip="Toggle favorite";star.Foreground=Brush("Violet");
                var folder=ActionButton("\uE838",()=>OpenFolder(Path.GetDirectoryName(f.Path),f.Path),"Icon");folder.ToolTip="Show file";folder.IsEnabled=f.Found;
                var edit=ActionButton("\uE70F",()=>{Page("Editor");LoadEditor(f.Path);},"Icon");edit.ToolTip="Edit video";edit.IsEnabled=f.Found;
                var more=ActionButton("\uE712",()=>Organize(f),"Icon");more.ToolTip="Collection and details";
                foreach(var b in new[]{play,star,folder,edit,more})actions.Children.Add(b);
                AddDock(body,actions,lib.GridView?System.Windows.Controls.Dock.Bottom:System.Windows.Controls.Dock.Right);
                var text=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
                text.Children.Add(Note(f.Title,true));
                text.Children.Add(Note(f.Extension+"   ·   "+(f.Found?Studio.Size(f.Size):"Missing")+"   ·   "+f.Date));
                text.Children.Add(Note(String.IsNullOrEmpty(name)?(String.IsNullOrEmpty(f.Job.Channel)?"Unsorted":f.Job.Channel):name));
                body.Children.Add(text);list.Children.Add(card);
                Point pt=new Point();
                thumb.Cursor=Cursors.Hand;thumb.ToolTip=f.Path;
                thumb.MouseLeftButtonDown+=(s,e)=>{pt=e.GetPosition(thumb);if(e.ClickCount==2&&f.Found)Play(f);};
                thumb.MouseMove+=(s,e)=>{if(e.LeftButton==MouseButtonState.Pressed&&f.Found&&(e.GetPosition(thumb)-pt).Length>8)DragDrop.DoDragDrop(thumb,new DataObject(DataFormats.FileDrop,new[]{f.Path}),DragDropEffects.Copy);};
            }
            if(list.Children.Count==0)list.Children.Add(Note(files.Count==0?"Finished downloads and conversions will appear here.":"No matching files.",true));
        };
        search.TextChanged+=(s,e)=>show();group.SelectionChanged+=(s,e)=>show();show();
    }
    void Organize(MediaFile f){
        var d=new Dialog(window,"File details","Save");
        d.Note(f.Path);d.Note(f.Job.Channel+"   "+f.Date+"    "+Studio.Size(f.Size));
        string current;lib.Collections.TryGetValue(f.Path,out current);
        var field=d.Field("Collection",current??"");d.Note("Use the same collection name to group files. Leave blank to ungroup.");
        d.Button("View source and all outputs",()=>{d.box.Close();Details(f.Job);});
        d.Button("Remove from library only",()=>{
            var j=f.Job;j.Outputs=j.Files().Where(x=>x!=f.Path).ToList();j.File=j.Outputs.LastOrDefault();j.Count=j.Outputs.Count;
            if(j.Count==0)lib.History.Remove(j);
            lib.Collections.Remove(f.Path);lib.Stars.Remove(f.Path);d.box.Close();Save();OpenLibrary();
        });
        d.apply.Click+=(s,e)=>{
            if(field.Text.Trim()=="")lib.Collections.Remove(f.Path);else lib.Collections[f.Path]=field.Text.Trim();
            Save();d.box.Close();OpenLibrary();
        };d.box.ShowDialog();
    }
    void Play(MediaFile f){
        var d=new Dialog(window,"Preview","Close");d.box.Width=Math.Min(820,SystemParameters.WorkArea.Width);
        d.Note(f.Title);
        if(Regex.IsMatch(f.Extension,"^(JPG|JPEG|PNG|WEBP)$")){
            d.content.Children.Add(new Image{Source=Studio.PreviewImage(f.Path,false),MaxHeight=400});
        } else if(Regex.IsMatch(f.Extension,"^(SRT|VTT|ASS|LRC)$")){
            try{d.Note(File.ReadAllText(f.Path));}catch(Exception ex){d.Note(ex.Message);}
        }else{
            var player=new MediaElement{LoadedBehavior=MediaState.Manual,UnloadedBehavior=MediaState.Close,Height=335,Source=new Uri(f.Path)};
            var bar=new Slider{Minimum=0,Maximum=1000,Margin=new Thickness(0,10,0,8)};
            var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(200)};
            bool playing=true;
            player.MediaFailed+=(s,e)=>d.warning.Text="Windows playback is unavailable for this codec. Use Converter to create an MP4 or MP3.";
            timer.Tick+=(s,e)=>{if(!bar.IsMouseCaptureWithin)bar.Value=player.Position.TotalSeconds;};
            player.MediaOpened+=(s,e)=>{if(player.NaturalDuration.HasTimeSpan)bar.Maximum=player.NaturalDuration.TimeSpan.TotalSeconds;};
            bar.PreviewMouseLeftButtonUp+=(s,e)=>player.Position=TimeSpan.FromSeconds(bar.Value);
            d.content.Children.Add(player);d.content.Children.Add(bar);
            d.Button("Play / Pause",()=>{if(playing)player.Pause();else player.Play();playing=!playing;});
            d.box.Closed+=(s,e)=>{timer.Stop();player.Close();};
            d.box.Loaded+=(s,e)=>{timer.Start();player.Play();};
        }
        d.box.ShowDialog();
    }
}
}
