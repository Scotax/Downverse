using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
namespace Drift {
public class Lesson {
    public string File="",Title="",Notes="",Captions="";
    public bool Watched;
    public double Position;
    public List<double> Marks=new List<double>();
}
public class Course {
    public string Id=Guid.NewGuid().ToString("N"),Name="";
    public List<Lesson> Lessons=new List<Lesson>();
    public void Add(string file){
        if(Lessons.Any(x=>String.Equals(x.File,file,StringComparison.OrdinalIgnoreCase)))return;
        if(!Regex.IsMatch(file,@"(?i)\.(mp4|mkv|webm|m4v|mp3|wav|m4a|aac|flac|mov|avi|opus|ogg|wmv|wma)$"))return;
        var captions=Path.ChangeExtension(file,"srt");
        Lessons.Add(new Lesson{File=file,Title=Path.GetFileNameWithoutExtension(file),Captions=System.IO.File.Exists(captions)?captions:""});
    }
}
public partial class Library {public List<Course> Courses=new List<Course>();}
public partial class Entry {public string CourseId="";}
partial class App {
    string selectedCourse="";
    internal void AddCompletedLessons(Entry job){
        if(job.Settings.Private||String.IsNullOrEmpty(job.CourseId))return;
        var course=lib.Courses.FirstOrDefault(c=>c.Id==job.CourseId);if(course==null)return;
        foreach(var file in job.Files())course.Add(file);
        if(page=="Courses")Hub();
    }
    internal static List<Tuple<double,double,string>> Captions(Lesson lesson){
        if(!File.Exists(lesson.Captions))return new List<Tuple<double,double,string>>();
        if(new FileInfo(lesson.Captions).Length>10000000)throw new Exception("Choose a caption file under 10 MB.");
        return ReadCues(File.ReadAllText(lesson.Captions));
    }
    // Extractive summary. Rank time windows against a corpus weighted term vector.
    internal static List<Tuple<double,string>> Highlights(List<Tuple<double,double,string>> cues){
        var lines=new List<Tuple<double,string>>();
        var segment="";double start=0;
        foreach(var cue in cues){
            if(segment=="")start=cue.Item1;
            segment=(segment+" "+Regex.Replace(cue.Item3,@"\s+"," ")).Trim();
            if(segment.Length>190||Regex.IsMatch(segment,@"[.!?।]$")||cue.Item2-start>=22){
                lines.Add(Tuple.Create(start,segment));segment="";
            }
        }
        if(segment!="")lines.Add(Tuple.Create(start,segment));
        if(lines.Count<=5)return lines;
        var stop=new HashSet<string>("this that when with what have from will about your they then here into there like just".Split(' '));
        var terms=lines.Select(x=>Regex.Matches(x.Item2.ToLowerInvariant(),@"[\p{L}\p{M}\d]{3,}").Cast<Match>().Select(m=>m.Value).Where(t=>!stop.Contains(t)).Distinct().ToArray()).ToArray();
        var counts=terms.SelectMany(t=>t).GroupBy(t=>t).ToDictionary(g=>g.Key,g=>g.Count());
        int n=Math.Min(10,Math.Max(3,(int)Math.Sqrt(lines.Count)));
        var best=new List<Tuple<double,string>>();
        for(int k=0;k<n;k++){
            int first=k*lines.Count/n,last=(k+1)*lines.Count/n;
            var chosen=Enumerable.Range(first,last-first).OrderByDescending(i=>terms[i].Sum(t=>counts[t]*Math.Log((1.0+lines.Count)/(1+counts[t])))/Math.Sqrt(1+terms[i].Length)).First();
            best.Add(lines[chosen]);
        }
        return best;
    }
    void Courses(Grid grid){
        var a=Card(grid,0,0,"My courses");var b=Card(grid,1,0,"Lessons");
        a.Note("Group local files or use Download cards to add new videos as they finish.");
        var name=a.Field("New course","");
        var feedback=Note("");a.content.Children.Add(feedback);
        a.Button("Create course",()=>{
            var title=Engine.CleanTitle(name.Text);
            if(title==""||lib.Courses.Any(x=>x.Name.Equals(title,StringComparison.OrdinalIgnoreCase))){feedback.Text="Choose a unique course name.";return;}
            var created=new Course{Name=title};lib.Courses.Add(created);selectedCourse=created.Id;Save();Hub();
        });
        if(lib.Courses.Count==0){b.Note("Create a course to start tracking lessons, notes and watch progress.");return;}
        var course=lib.Courses.FirstOrDefault(c=>c.Id==selectedCourse)??lib.Courses[0];
        var which=a.List("Current course",lib.Courses.Select(c=>c.Name).ToArray(),course.Name);
        which.SelectionChanged+=(s,e)=>{if(which.SelectedIndex>=0){selectedCourse=lib.Courses[which.SelectedIndex].Id;Hub();}};
        int done=course.Lessons.Count(x=>x.Watched);
        a.Label(done+" of "+course.Lessons.Count+" watched");
        a.content.Children.Add(new ProgressBar{Height=7,Minimum=0,Maximum=Math.Max(1,course.Lessons.Count),Value=done,Foreground=Brush("Violet"),Margin=new Thickness(0,0,0,12)});
        a.Button("Add download cards",()=>EditCards(course.Id));
        a.Button("Add media files",()=>{
            var pick=new OpenFileDialog{Multiselect=true,Filter="Audio and video|*.mp4;*.mkv;*.webm;*.m4v;*.mp3;*.wav;*.m4a;*.aac;*.flac;*.mov;*.avi;*.opus;*.ogg;*.wmv;*.wma"};
            if(pick.ShowDialog(window)!=true)return;
            foreach(var file in pick.FileNames)course.Add(file);Save();Hub();
        });
        a.Button("Add from library",()=>{
            var d=new Dialog(window,"Choose files","Add selected");
            var choices=new Dictionary<CheckBox,string>();
            foreach(var f in Inventory(lib).Where(x=>x.Found))choices.Add(d.Check(f.Title,false),f.Path);
            if(choices.Count==0)d.Note("No files in the library yet.");
            d.apply.Click+=(s,e)=>{foreach(var pair in choices.Where(x=>x.Key.IsChecked==true))course.Add(pair.Value);Save();d.box.Close();Hub();};
            d.box.ShowDialog();
        });
        a.Button("Remove course",()=>{
            if(MessageBox.Show(window,"Remove this course and its notes? The media files stay on disk.","Downverse",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
            lib.Courses.Remove(course);Save();Hub();
        });
        var search=b.Field("Search lessons and notes","");
        var rows=new StackPanel();
        b.Button("Search course transcripts",async()=>{
            string q=search.Text.Trim();if(q==""){feedback.Text="Enter a term to search.";return;}
            var files=course.Lessons.ToArray();feedback.Text="Searching…";
            var hits=await Task.Run(()=>{
                var matches=new List<Tuple<Lesson,double,string>>();
                foreach(var f in files){
                    try{foreach(var cue in Captions(f).Where(c=>c.Item3.IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0)){
                        matches.Add(Tuple.Create(f,cue.Item1,cue.Item3));if(matches.Count>=100)return matches;
                    }}catch(IOException){}catch(Exception){}
                }
                return matches;
            });
            rows.Children.Clear();feedback.Text=hits.Count+" matches shown (up to 100)";
            foreach(var hit in hits){
                rows.Children.Add(Note(hit.Item1.Title,true));
                rows.Children.Add(ActionButton(Studio.Time(hit.Item2)+"  "+hit.Item3,()=>Study(hit.Item1,hit.Item2)));
            }
        });
        b.content.Children.Add(rows);
        Action draw=()=>{
            rows.Children.Clear();
            foreach(var l in course.Lessons.Where(x=>(x.Title+" "+x.Notes).IndexOf(search.Text.Trim(),StringComparison.OrdinalIgnoreCase)>=0)){
                var group=new StackPanel{Margin=new Thickness(0,14,0,0)};
                group.Children.Add(Note((l.Watched?"✓   ":"")+l.Title,true));
                group.Children.Add(Note((File.Exists(l.File)?"Resume at "+Studio.Time(l.Position):"Missing file")+"   ·   "+l.Marks.Count+(l.Marks.Count==1?" bookmark":" bookmarks")));
                var tools=new WrapPanel{Margin=new Thickness(0,6,0,0)};
                tools.Children.Add(ActionButton("Study",()=>Study(l,l.Position),"Primary"));
                tools.Children.Add(ActionButton(l.Watched?"Unwatch":"Watched",()=>{l.Watched=!l.Watched;Save();Hub();}));
                tools.Children.Add(ActionButton("Remove",()=>{if(MessageBox.Show(window,"Remove this lesson and its notes? The file stays on disk.","Downverse",MessageBoxButton.YesNo)==MessageBoxResult.Yes){course.Lessons.Remove(l);Save();Hub();}}));
                group.Children.Add(tools);rows.Children.Add(group);
            }
            if(rows.Children.Count==0)rows.Children.Add(Note("No matching lessons."));
        };
        search.TextChanged+=(s,e)=>draw();draw();
    }
    void Study(Lesson lesson,double position){
        StudyWindow(lesson,position).ShowDialog();if(page=="Courses")Hub();
    }
    internal Window StudyWindow(Lesson lesson,double position){
        var win=new Window{Title="Downverse   /   "+lesson.Title,Owner=testing?null:window,Width=Math.Min(1150,SystemParameters.WorkArea.Width),Height=Math.Min(760,SystemParameters.WorkArea.Height),MinHeight=480,MinWidth=750,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Brush("Base")};
        var grid=new Grid{Background=Brush("Base"),Margin=new Thickness(14)};win.Content=grid;
        grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1.25,GridUnitType.Star)});
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var left=new DockPanel{Margin=new Thickness(0,0,14,0)};grid.Children.Add(left);
        var right=new DockPanel();Grid.SetColumn(right,1);grid.Children.Add(right);
        var video=new MediaElement{LoadedBehavior=MediaState.Manual,UnloadedBehavior=MediaState.Manual,Stretch=Stretch.Uniform};
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(500)};
        var label=Note(lesson.Title,true);label.Margin=new Thickness(0,0,0,10);AddDock(left,label,Dock.Top);
        var notes=new TextBox{Text=lesson.Notes,MaxLength=100000,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,Height=130,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        notes.TextChanged+=(s,e)=>{lesson.Notes=notes.Text;Save();};
        AddDock(left,notes,Dock.Bottom);
        var noteHeading=Note("Notes   ·   saved automatically",true);noteHeading.Margin=new Thickness(0,12,0,8);AddDock(left,noteHeading,Dock.Bottom);
        var marks=new ComboBox{Width=125};
        Action refreshMarks=()=>{marks.ItemsSource=lesson.Marks.Select(t=>Studio.Time(t)).ToList();};
        refreshMarks();
        var playback=new WrapPanel();
        AddDock(left,playback,Dock.Bottom);
        bool playing=false,ready=false,seekChange=false;
        var play=ActionButton("Play",()=>{});playback.Children.Add(play);
        play.Click+=(s,e)=>{if(playing)video.Pause();else video.Play();playing=!playing;play.Content=playing?"Pause":"Play";};
        var seek=new Slider{Minimum=0,Maximum=1,Margin=new Thickness(0,8,0,8)};
        seek.ValueChanged+=(s,e)=>{if(!seekChange&&ready)video.Position=TimeSpan.FromSeconds(seek.Value);};
        AddDock(left,seek,Dock.Bottom);
        var clockText=Note(Studio.Time(position));playback.Children.Add(clockText);
        playback.Children.Add(ActionButton("+ Bookmark",()=>{if(!ready)return;lesson.Marks.Add(video.Position.TotalSeconds);lesson.Marks.Sort();refreshMarks();Save();}));
        playback.Children.Add(marks);
        marks.SelectionChanged+=(s,e)=>{if(marks.SelectedIndex>=0)seek.Value=lesson.Marks[marks.SelectedIndex];};
        playback.Children.Add(ActionButton("Finish lesson",()=>{lesson.Watched=true;win.Close();}));
        left.Children.Add(video);
        video.MediaOpened+=(s,e)=>{if(video.NaturalDuration.HasTimeSpan){seek.Maximum=video.NaturalDuration.TimeSpan.TotalSeconds;ready=true;seek.Value=position;timer.Start();}};
        video.MediaFailed+=(s,e)=>label.Text="Playback unavailable. Try an MP4 conversion.";
        video.MediaEnded+=(s,e)=>{lesson.Watched=true;playing=false;play.Content="Play";video.Stop();lesson.Position=0;Save();};
        timer.Tick+=(s,e)=>{seekChange=true;lesson.Position=seek.Value=video.Position.TotalSeconds;seekChange=false;clockText.Text=Studio.Time(seek.Value)+"  ";};
        win.Loaded+=(s,e)=>{if(File.Exists(lesson.File)){video.Source=new Uri(Path.GetFullPath(lesson.File));video.Play();video.Pause();}};
        var tools=new WrapPanel();AddDock(right,tools,Dock.Top);
        var status=new TextBlock{Text="Open captions or transcribe a lesson for a searchable summary.",Foreground=Brush("Muted"),Margin=new Thickness(4,12,0,12),TextWrapping=TextWrapping.Wrap};
        AddDock(right,status,Dock.Top);
        var query=new TextBox{ToolTip="Search the transcript",Margin=new Thickness(0,0,0,10)};
        AddDock(right,query,Dock.Top);
        var list=new ListBox{Foreground=Brush("Ink"),Background=Brush("Surface"),BorderBrush=Brush("Line")};
        ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Disabled);right.Children.Add(list);
        var cues=new List<Tuple<double,double,string>>();
        var points=new List<Tuple<double,string>>();
        bool highlights=false,alive=true;
        Action refresh=()=>{
            var data=highlights?points:cues.Select(c=>Tuple.Create(c.Item1,c.Item3));
            list.Items.Clear();
            foreach(var item in data.Where(c=>c.Item2.IndexOf(query.Text,StringComparison.OrdinalIgnoreCase)>=0).Take(500)){
                list.Items.Add(new TextBlock{Text=Studio.Time(item.Item1)+"    "+item.Item2,Tag=item.Item1,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(7)});
            }
            status.Text=cues.Count==0?"Load an SRT or transcribe this lesson.":"Double-click to seek. "+(highlights?"Key excerpts from the transcript.":"Search captions below. Showing up to 500 matches.");
        };
        list.MouseDoubleClick+=(s,e)=>{var t=list.SelectedItem as TextBlock;if(t!=null)seek.Value=(double)t.Tag;};
        query.TextChanged+=(s,e)=>refresh();
        Func<Task> load=async()=>{
            try{
                var text=await Task.Run(()=>Captions(lesson));cues=text;points=await Task.Run(()=>Highlights(text));refresh();
            }catch(Exception e){status.Text=e.Message;}
        };
        tools.Children.Add(ActionButton("Open SRT",async()=>{
            var f=new OpenFileDialog{Filter="Timed text|*.srt;*.vtt"};if(f.ShowDialog(win)!=true)return;
            lesson.Captions=f.FileName;Save();await load();
        }));
        Worker transcribing=null;
        tools.Children.Add(ActionButton("Transcribe",async()=>{
            if(transcribing!=null){transcribing.Stop();return;}
            if(speechWorker!=null){status.Text="A transcription is already running.";return;}
            var worker=transcribing=speechWorker=new Worker();status.Text="Transcribing locally. Click Transcribe again to cancel.";
            try{
                var saved=await Task.Run(()=>Studio.Transcribe(lesson.File,Path.GetDirectoryName(lesson.File),worker,"auto"));
                if(alive){lesson.Captions=saved;Save();await load();}
            }catch(Exception e){status.Text=worker.Stopped?"Canceled":e.Message;}
            finally{transcribing=speechWorker=null;}
        }));
        var summary=ActionButton("Summary",()=>{});
        summary.Click+=(s,e)=>{highlights=!highlights;summary.Content=highlights?"Transcript":"Summary";query.Clear();refresh();};
        tools.Children.Add(summary);
        tools.Children.Add(ActionButton("Export notes",()=>{
            var save=new SaveFileDialog{Filter="Markdown|*.md",FileName=Engine.CleanTitle(lesson.Title)+" notes.md"};
            if(save.ShowDialog(win)!=true)return;
            try{File.WriteAllText(save.FileName,"# "+lesson.Title+"\n\n"+lesson.Notes+"\n\n## Key excerpts\n\n"+String.Join("\n",points.Select(p=>"- "+Studio.Time(p.Item1)+"  "+p.Item2))+"\n\n## Bookmarks\n\n"+String.Join("\n",lesson.Marks.Select(t=>"- "+Studio.Time(t))));}
            catch(Exception e){status.Text=e.Message;}
        }));
        win.Loaded+=async(s,e)=>await load();
        win.Closed+=(s,e)=>{alive=false;timer.Stop();video.Close();if(transcribing!=null)transcribing.Stop();Save();};
        return win;
    }
}
}
