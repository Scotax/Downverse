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
    [System.Runtime.InteropServices.DllImport("user32.dll")]static extern bool RegisterHotKey(IntPtr handle,int id,uint modifiers,uint vk);
    [System.Runtime.InteropServices.DllImport("user32.dll")]static extern bool UnregisterHotKey(IntPtr handle,int id);
    IntPtr handle;
    const string Verb=@"Software\Classes\SystemFileAssociations\";
    static string[] extensions={".mp4",".webm",".mkv",".avi",".mov",".mp3",".wav",".m4a",".flac",".ogg",".opus",".aac",".wmv"};
    static string VerbKey(string ext){return Verb+ext+@"\shell\Drift.Convert";}
    static void SetVerb(bool on){
        string exe=System.Windows.Forms.Application.ExecutablePath;
        foreach(string ext in extensions){
            if(!on){Registry.CurrentUser.DeleteSubKeyTree(VerbKey(ext),false);continue;}
            using(var key=Registry.CurrentUser.CreateSubKey(VerbKey(ext))){
                key.SetValue("","Convert with Downverse");key.SetValue("Icon",exe);
                using(var command=key.CreateSubKey("command"))command.SetValue("","\""+exe+"\" --convert \"%1\"");
            }
        }
    }
    static string PipeName(){return "Drift.Convert."+System.Security.Principal.WindowsIdentity.GetCurrent().User.Value;}
    static string RequestedFile(){
        var args=Environment.GetCommandLineArgs();
        if(args.Length==3&&args[1]=="--convert"&&Path.IsPathRooted(args[2])&&extensions.Contains(Path.GetExtension(args[2]).ToLowerInvariant())&&File.Exists(args[2]))return args[2];
        return "";
    }
    static bool Forward(){
        try{
            string file=RequestedFile();if(file=="")return false;
            using(var p=new System.IO.Pipes.NamedPipeClientStream(".",PipeName(),System.IO.Pipes.PipeDirection.Out)){
                p.Connect(1500);using(var writer=new StreamWriter(p))writer.WriteLine(file);
            }return true;
        }catch{return false;}
    }
    System.IO.Pipes.NamedPipeServerStream pipe;
    async void Listen(){
        while(!closing)try{
            var security=new System.IO.Pipes.PipeSecurity();
            security.SetAccessRuleProtection(true,false);
            security.AddAccessRule(new System.IO.Pipes.PipeAccessRule(System.Security.Principal.WindowsIdentity.GetCurrent().User,System.IO.Pipes.PipeAccessRights.FullControl,System.Security.AccessControl.AccessControlType.Allow));
            using(pipe=new System.IO.Pipes.NamedPipeServerStream(PipeName(),System.IO.Pipes.PipeDirection.In,1,System.IO.Pipes.PipeTransmissionMode.Byte,System.IO.Pipes.PipeOptions.Asynchronous,4096,4096,security)){
                await pipe.WaitForConnectionAsync();
                string file=await new StreamReader(pipe).ReadLineAsync();
                if(!closing&&!String.IsNullOrWhiteSpace(file)&&Path.IsPathRooted(file)&&extensions.Contains(Path.GetExtension(file).ToLowerInvariant())&&File.Exists(file)){
                    Restore();Page("Converter");Append(file);
                }
            }
        }catch{return;}
    }
    void StartIntegration(){
        window.SourceInitialized+=(s,e)=>{
            handle=new System.Windows.Interop.WindowInteropHelper(window).Handle;
            System.Windows.Interop.HwndSource.FromHwnd(handle).AddHook(KeyMessage);Hotkeys();
        };
        window.Loaded+=(s,e)=>{Listen();var file=RequestedFile();if(file!=""){Page("Converter");Append(file);}};
    }
    void StopIntegration(){
        if(speechWorker!=null)speechWorker.Stop();
        if(pipe!=null)pipe.Dispose();
        if(handle!=IntPtr.Zero){UnregisterHotKey(handle,41);UnregisterHotKey(handle,42);}
        if(cpu!=null)cpu.Dispose();foreach(var counter in gpu)counter.Dispose();
    }
    IntPtr KeyMessage(IntPtr hwnd,int msg,IntPtr w,IntPtr l,ref bool handled){
        if(msg==0x312&&window.IsEnabled&&(w.ToInt32()==41||w.ToInt32()==42)){
            Restore();if(w.ToInt32()==41){Page("Home");links.Focus();}else Compact();handled=true;
        }
        return IntPtr.Zero;
    }
    bool Hotkeys(){
        UnregisterHotKey(handle,41);UnregisterHotKey(handle,42);
        if(!lib.HotKeys)return true;
        if(RegisterHotKey(handle,41,0x4003,0x44)&&RegisterHotKey(handle,42,0x4003,0x4D))return true;
        UnregisterHotKey(handle,41);UnregisterHotKey(handle,42);lib.HotKeys=false;return false;
    }
    void WindowsSettings(){
        var d=new Dialog(window,"Windows integration","Apply");
        var keys=d.Check("Global keyboard shortcuts",lib.HotKeys);
        d.Note("Ctrl+Alt+D opens Downloads. Ctrl+Alt+M opens the compact manager. These keys are active only while Downverse runs.");
        bool present=Registry.GetValue(@"HKEY_CURRENT_USER\"+VerbKey(".mp4"),"",null)!=null;
        var explorer=d.Check("Show Convert with Downverse in Explorer",present);
        d.Note("Adds a menu action for common media files for this Windows account. It loads your selection into Converter. On Windows 11, look under Show more options.");
        d.apply.Click+=(s,e)=>{
            try{
                if(explorer.IsChecked!=present)SetVerb(explorer.IsChecked==true);
                lib.HotKeys=keys.IsChecked==true;
                if(!Hotkeys()){keys.IsChecked=false;d.warning.Text="One of these keys is in use.";return;}
                Save();d.box.Close();
            }catch(Exception ex){d.warning.Text=ex.Message;}
        };d.box.ShowDialog();
    }
    void CustomColors(){
        var resources=Application.Current.Resources;
        if(Regex.IsMatch(lib.Tint??"","^#[0-9A-Fa-f]{6}$")){
            resources["Action"]=Color(lib.Tint);resources["Violet"]=Color(lib.Tint);resources["Chip"]=Color("#28"+lib.Tint.Substring(1));
        }
        var shell=Get<DockPanel>("Shell");
        shell.ClearValue(Panel.BackgroundProperty);shell.SetResourceReference(Panel.BackgroundProperty,"Base");
        try{
            if(!String.IsNullOrEmpty(lib.Wallpaper)&&File.Exists(lib.Wallpaper)){
                var photo=new System.Windows.Media.Imaging.BitmapImage();
                using(var stream=File.OpenRead(lib.Wallpaper)){
                    photo.BeginInit();photo.CacheOption=System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;photo.DecodePixelWidth=1920;photo.StreamSource=stream;photo.EndInit();photo.Freeze();
                }
                shell.Background=new ImageBrush(photo){Stretch=Stretch.UniformToFill,Opacity=.32};
            }
        }catch{}
        if(lib.Theme=="Frosted glass"||!String.IsNullOrEmpty(lib.Wallpaper)){
            var brush=Brush("Surface").Clone();brush.Opacity=Math.Max(.5,Math.Min(1,lib.Glass/100.0));resources["Surface"]=brush;
        }
        window.FontSize=Math.Min(18,Math.Max(12,lib.TextSize));
    }
    string L(string en,string hi,string or){return lib.Language=="हिन्दी"?hi:lib.Language=="ଓଡ଼ିଆ"?or:en;}
    void Personalize(){
        string[] names=L("Dashboard|Downloads|Browser|Library|Courses|Converter|Editor|Subtitles|Automation|Statistics|Settings|Help",
            "डैशबोर्ड|डाउनलोड|ब्राउज़र|लाइब्रेरी|पाठ्यक्रम|कन्वर्टर|संपादक|उपशीर्षक|ऑटोमेशन|आँकड़े|सेटिंग्स|सहायता",
            "ଡ୍ୟାସବୋର୍ଡ|ଡାଉନଲୋଡ୍|ବ୍ରାଉଜର|ଲାଇବ୍ରେରୀ|ପାଠ୍ୟକ୍ରମ|ରୂପାନ୍ତର|ସମ୍ପାଦକ|ଉପଶୀର୍ଷକ|ସ୍ୱୟଂଚାଳନ|ପରିସଂଖ୍ୟାନ|ସେଟିଂସ୍|ସହାୟତା").Split('|');
        for(int i=0;i<sidebar.Length;i++){
            string id=sidebar[i];Btn(id).ToolTip=Txt(id+"Name").Text=names[i];Txt(id+"Name").FontSize=window.FontSize;
            Btn(id).Visibility=Show(id=="Tools"||id=="Home"||!(lib.Hidden??"").Split(',').Contains(id)&&(!lib.Simple||!new[]{"Automation","Statistics","Editor"}.Contains(id)));
        }
        Txt("VideoLabel").Text=L("Video","वीडियो","ଭିଡିଓ");Txt("AudioLabel").Text=L("Audio","ऑडियो","ଅଡିଓ");
        Btn("Presets").Content=L("Presets","प्रीसेट","ପ୍ରିସେଟ୍");
        Btn("Setup").Content=L("Quick setup","सेटअप","ସେଟଅପ୍");
        Get<CheckBox>("Private").Content=L("Private","निजी","ବ୍ୟକ୍ତିଗତ");
        Btn("Schedule").Visibility=Btn("Advanced").Visibility=Btn("Power").Visibility=Show(!lib.Simple);
        if(lib.Simple){Get<CheckBox>("Both").IsChecked=false;schedule=0;after="Do nothing";}
    }
    void TranslateBatch(int n,bool full){
        if(lib.Language=="English"){Txt("OutputTitle").Text="Output";return;}
        Txt("InputTitle").Text=local?L("Local media","स्थानीय फ़ाइलें","ସ୍ଥାନୀୟ ଫାଇଲ୍"):L("Add links","लिंक जोड़ें","ଲିଙ୍କ୍ ଯୋଡ଼ନ୍ତୁ");
        Txt("OutputTitle").Text=L("Output","आउटपुट","ଆଉଟପୁଟ୍");
        Txt("Hint").Text=local?L("Choose files","फ़ाइलें चुनें","ଫାଇଲ୍ ବାଛନ୍ତୁ"):L("Paste links","लिंक पेस्ट करें","ଲିଙ୍କ୍ ପେଷ୍ଟ କରନ୍ତୁ");
        Txt("QualityLabel").Text=L("Quality","गुणवत्ता","ଗୁଣବତ୍ତା");
        if(schedule<=DateTime.UtcNow.Ticks&&!opt.ThumbnailOnly)Txt("ActionText").Text=(local?L("Convert","बदलें","ରୂପାନ୍ତର କରନ୍ତୁ"):full&&n==1?L("Download playlist","प्लेलिस्ट डाउनलोड करें","ପ୍ଲେଲିଷ୍ଟ ଡାଉନଲୋଡ୍"):L("Download","डाउनलोड","ଡାଉନଲୋଡ୍"))+(n>1?" × "+n:"");
    }
    void Customize(){
        var d=new Dialog(window,"Customize workspace","Apply");
        var simple=d.Check("Simple mode",lib.Simple);
        d.Note("Hide advanced controls and specialist pages. Switch back here for full access.");
        var language=d.List("Navigation and main actions",new[]{"English","हिन्दी","ଓଡ଼ିଆ"},lib.Language);
        var size=d.List("Base text size",new[]{"12","14","16","18"},lib.TextSize.ToString());
        var tint=d.Field("Custom accent · #RRGGBB or blank",lib.Tint);
        var background=d.Field("Background image path",lib.Wallpaper);
        d.Button("Browse image",()=>{var pick=new OpenFileDialog{Filter="Image|*.jpg;*.jpeg;*.png;*.bmp"};if(pick.ShowDialog(d.box)==true)background.Text=pick.FileName;});
        d.Label("Panel opacity with image or Frosted glass");
        var glass=new Slider{Minimum=50,Maximum=100,Value=lib.Glass};d.content.Children.Add(glass);
        d.Label("Visible sidebar pages");
        var shown=new Dictionary<string,CheckBox>();
        foreach(string key in sidebar.Where(x=>x!="Tools"&&x!="Home"))shown[key]=d.Check(Txt(key+"Name").Text,Btn(key).Visibility==Visibility.Visible||lib.Simple);
        d.apply.Click+=(s,e)=>{
            if(tint.Text!=""&&!Regex.IsMatch(tint.Text,"^#[a-fA-F0-9]{6}$")){d.warning.Text="Enter a hex color, such as #5532DC.";return;}
            if(background.Text!=""&&!File.Exists(background.Text)){d.warning.Text="Choose an existing image.";return;}
            lib.Hidden=String.Join(",",shown.Where(x=>x.Value.IsChecked!=true).Select(x=>x.Key));lib.Language=(string)language.SelectedItem;
            lib.TextSize=int.Parse((string)size.SelectedItem);lib.Simple=simple.IsChecked==true;lib.Glass=(int)glass.Value;lib.Tint=tint.Text;lib.Wallpaper=background.Text;
            ApplyTheme();Personalize();Sidebar();Page("Tools");Save();d.box.Close();
        };d.box.ShowDialog();
    }
}

}
