using System;
using System.Windows.Forms;
using System.IO;
using System.Reflection;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Drawing;
using Microsoft.Win32;
[assembly:AssemblyTitle("Downverse Setup")]
[assembly:AssemblyVersion("10.0.6.0")]
[assembly:AssemblyInformationalVersion("10.0")]
namespace Drift {
static class Release {
    public static string Data=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Drift");
}
class Setup : Form {
    const string Reg=@"Software\Microsoft\Windows\CurrentVersion\Uninstall\Downverse100";
    const string Caption="Downverse 10.0";
    readonly TextBox path=new TextBox{Width=350};
    readonly CheckBox desktop=new CheckBox{Text="Desktop shortcut",AutoSize=true,Checked=true};
    readonly CheckBox start=new CheckBox{Text="Start menu shortcut",AutoSize=true,Checked=true};
    readonly Label status=new Label{Width=460,Height=76};
    readonly Button install=new Button{Text="Install or repair",Width=172,Height=38};
    readonly Button remove=new Button{Text="Uninstall",Width=120,Height=38};
    readonly string maintenance=Path.Combine(Release.Data,"DownverseMaintenance","Setup.exe");
    readonly string folder;
    bool running;
    static string Read(string key){return Registry.GetValue(@"HKEY_CURRENT_USER\"+Reg,key,"") as string??"";}
    static string Link(Environment.SpecialFolder where){return Path.Combine(Environment.GetFolderPath(where),Caption+".lnk");}
    static void Shortcut(Environment.SpecialFolder where,string target,bool create){
        string file=Link(where);
        if(!File.Exists(file)&&!create)return;
        dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        dynamic shortcut=shell.CreateShortcut(file);
        if(File.Exists(file)&&!String.Equals((string)shortcut.TargetPath,target,StringComparison.OrdinalIgnoreCase))return;
        if(!create){File.Delete(file);return;}
        shortcut.TargetPath=target;shortcut.WorkingDirectory=Path.GetDirectoryName(target);shortcut.Save();
    }
    static void Extract(string file){
        using(var source=Assembly.GetExecutingAssembly().GetManifestResourceStream("Downverse.exe"))
        using(var target=new FileStream(file,FileMode.CreateNew,FileAccess.Write))source.CopyTo(target);
    }
    static void Uninstall(string file){
        if(File.Exists(file)){
            if(!String.Equals(Read("DownverseHash"),SystemTools.Hash(file),StringComparison.OrdinalIgnoreCase))throw new Exception("The application changed after setup. Only files installed by this setup can be removed.");
            File.Delete(file);
        }
        Shortcut(Environment.SpecialFolder.DesktopDirectory,file,false);
        Shortcut(Environment.SpecialFolder.Programs,file,false);
        foreach(string ext in new[]{".mp4",".webm",".mkv",".avi",".mov",".mp3",".wav",".m4a",".flac",".ogg",".opus",".aac",".wmv"}){
            string key=@"Software\Classes\SystemFileAssociations\"+ext+@"\shell\Drift.Convert";
            if(String.Equals(Registry.GetValue(@"HKEY_CURRENT_USER\"+key,"Icon","") as string,file,StringComparison.OrdinalIgnoreCase))
                Registry.CurrentUser.DeleteSubKeyTree(key,false);
        }
        Registry.CurrentUser.DeleteSubKeyTree(Reg,false);
        try{Directory.Delete(Path.GetDirectoryName(file),false);}catch{}
    }
    async void Change(bool uninstall){
        if(running)return;
        running=true;
        try{
            string dir=Path.GetFullPath(path.Text.Trim()),exe=Path.Combine(dir,"Downverse.exe");
            if(uninstall&&folder=="")return;
            if(File.Exists(exe)&&(folder==""||Read("DownverseHash")!=SystemTools.Hash(exe)))throw new Exception("Another Downverse executable is here. Choose an empty folder or move that copy first.");
            using(var mutex=new System.Threading.Mutex(false,@"Local\Drift.YtDlp.Desktop")){
                bool acquired;try{acquired=mutex.WaitOne(0);}catch(System.Threading.AbandonedMutexException){acquired=true;}
                if(!acquired)throw new Exception("Close Downverse before using setup.");
                try{
                    if(uninstall){
                        if(MessageBox.Show("Remove the installed app and shortcuts? Media, local settings, shared tools and the repair utility will be kept.","Downverse",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
                        Uninstall(exe);status.Text="Uninstalled. Your media and shared Downverse data were kept.";
                    }else{
                        Directory.CreateDirectory(dir);
                        string temp=Path.Combine(dir,Guid.NewGuid().ToString("N")+".tmp");
                        try{
                            Extract(temp);
                            var progress=new Progress<string>(message=>status.Text=message);
                            if(!SystemTools.Ready()||folder!="")await Task.Run(()=>SystemTools.Bootstrap(((IProgress<string>)progress).Report));
                            Directory.CreateDirectory(Path.GetDirectoryName(maintenance));
                            if(!String.Equals(Application.ExecutablePath,maintenance,StringComparison.OrdinalIgnoreCase))File.Copy(Application.ExecutablePath,maintenance,true);
                            if(File.Exists(exe))File.Replace(temp,exe,null);else File.Move(temp,exe);
                            using(var key=Registry.CurrentUser.CreateSubKey(Reg)){
                                key.SetValue("DisplayName",Caption);key.SetValue("DisplayVersion","10.0");key.SetValue("DisplayIcon",exe);
                                key.SetValue("InstallLocation",dir);key.SetValue("DownverseHash",SystemTools.Hash(exe));key.SetValue("UninstallString","\""+maintenance+"\" --uninstall");
                            }
                            Shortcut(Environment.SpecialFolder.DesktopDirectory,exe,desktop.Checked);
                            Shortcut(Environment.SpecialFolder.Programs,exe,start.Checked);
                            status.Text="Installed in "+dir+". Open Downverse.exe to begin.";
                        }finally{if(File.Exists(temp))File.Delete(temp);}
                    }
                    install.Enabled=remove.Enabled=false;
                }finally{mutex.ReleaseMutex();}
            }
        }catch(Exception ex){status.Text=ex.Message;}
        finally{running=false;}
    }
    Setup(){
        Text="Downverse Setup";Font=new Font("Segoe UI",10);ClientSize=new Size(505,390);StartPosition=FormStartPosition.CenterScreen;
        FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=false;AutoScaleMode=AutoScaleMode.Dpi;
        var body=new FlowLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(20),FlowDirection=FlowDirection.TopDown,WrapContents=false};Controls.Add(body);
        body.Controls.Add(new Label{Text=Caption,Font=new Font("Segoe UI",21,FontStyle.Bold),AutoSize=true});
        body.Controls.Add(new Label{Text="Install for this account. Setup retrieves missing tools from GitHub and Node.js. Repair refreshes the shared tools.",Width=440,Height=52});
        var row=new FlowLayoutPanel{Width=465,Height=42};body.Controls.Add(row);
        folder=Read("InstallLocation");
        path.Text=folder!=""?folder:Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","Downverse");
        var browse=new Button{Text="Browse",Height=29,Width=86};
        browse.Click+=(s,e)=>{if(!running)using(var p=new FolderBrowserDialog())if(p.ShowDialog()==DialogResult.OK)path.Text=p.SelectedPath;};
        path.ReadOnly=folder!="";browse.Enabled=folder=="";
        row.Controls.Add(path);row.Controls.Add(browse);body.Controls.Add(start);body.Controls.Add(desktop);body.Controls.Add(status);
        var actions=new FlowLayoutPanel{Width=440,Height=50};body.Controls.Add(actions);
        actions.Controls.Add(install);actions.Controls.Add(remove);remove.Enabled=folder!="";
        FormClosing+=(s,e)=>e.Cancel=running;
        install.Click+=(s,e)=>Change(false);remove.Click+=(s,e)=>Change(true);
        if(Environment.CommandLine.EndsWith("--uninstall"))Shown+=(s,e)=>Change(true);
    }
    [STAThread]static int Main(string[] args){
        if(args.Length==2&&args[0]=="--verify-payload"){Extract(args[1]);return 0;}
        System.Net.ServicePointManager.SecurityProtocol|=System.Net.SecurityProtocolType.Tls12;
        Application.EnableVisualStyles();Application.Run(new Setup());return 0;
    }
}
}
