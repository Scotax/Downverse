using System;
using System.IO;
using System.Net;
using System.Reflection;
using System.Diagnostics;
using System.Windows;
using System.Threading.Tasks;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Drift {
static class Updater {
    static string Folder {get{return AppDomain.CurrentDomain.BaseDirectory;}}
    static string Feed {get{return Path.Combine(Folder,"publish","repository.txt");}}
    static string Key {get{return Path.Combine(Folder,"publish","public.xml");}}
    internal static bool Enabled {get{return File.Exists(Feed)&&File.Exists(Key)&&Studio.Embedded;}}
    internal static Version Verify(string manifest,byte[] signature,string key,out string hash){
        using(var rsa=new RSACryptoServiceProvider()){
            rsa.PersistKeyInCsp=false;rsa.FromXmlString(key);
            if(rsa.KeySize<2048||!rsa.VerifyData(Encoding.UTF8.GetBytes(manifest),CryptoConfig.MapNameToOID("SHA256"),signature))
                throw new InvalidDataException("Release signature rejected.");
        }
        var match=Regex.Match(manifest,@"\ADownverse-x64 ([0-9]+\.[0-9]+\.[0-9]+\.[0-9]+) ([a-f0-9]{64})\z");
        if(!match.Success)throw new InvalidDataException("Unrecognized release.");
        hash=match.Groups[2].Value;return new Version(match.Groups[1].Value);
    }
    static void Fetch(string url,Stream dest,long maximum){
        var r=(HttpWebRequest)WebRequest.Create(url);r.UserAgent="Downverse/10.0";r.Timeout=20000;r.ReadWriteTimeout=30000;
        using(var response=r.GetResponse())using(var stream=response.GetResponseStream()){
            if(response.ResponseUri.Scheme!="https")throw new IOException("Expected an HTTPS download.");
            var buffer=new byte[131072];int n;
            while((n=stream.Read(buffer,0,buffer.Length))!=0){
                maximum-=n;if(maximum<0)throw new IOException("Release exceeds download limit.");
                dest.Write(buffer,0,n);
            }
        }
    }
    static byte[] Small(string url){using(var ms=new MemoryStream()){Fetch(url,ms,16384);return ms.ToArray();}}
    public static string Stage(){
        if(!Enabled)return "No published update channel is configured.";
        var repo=File.ReadAllText(Feed).Trim();
        if(!Regex.IsMatch(repo,@"\A[\w-]+/[\w-][\w.-]*\z"))throw new InvalidDataException("Invalid repository.");
        string url="https://github.com/"+repo+"/releases/latest/download/";
        string hash;
        var ver=Verify(Encoding.UTF8.GetString(Small(url+"downverse.txt")),Small(url+"downverse.sig"),File.ReadAllText(Key),out hash);
        if(ver<=Assembly.GetExecutingAssembly().GetName().Version)return "Downverse is up to date.";
        var exe=Assembly.GetExecutingAssembly().Location;
        string next=Path.Combine(Folder,"Downverse-"+Guid.NewGuid().ToString("N")+".tmp");
        try{
            using(var output=new FileStream(next,FileMode.CreateNew,FileAccess.Write))Fetch(url+"Downverse.exe",output,600000000);
            if(SystemTools.Hash(next)!=hash||FileVersionInfo.GetVersionInfo(next).FileVersion!=ver.ToString())throw new InvalidDataException("Release verification failed.");
            File.Replace(next,exe,exe+".bak");
            return "Downverse "+ver+" is ready. Restart to use the update.";
        }finally{if(File.Exists(next))File.Delete(next);}
    }
}
partial class App {
    bool checkingApp;
    string updateText="";
    void ReleaseControls(Dialog d){
        d.Label("Application updates");
        var auto=d.Check("Check and apply signed releases at startup",lib.CheckApp&&Updater.Enabled);
        auto.IsEnabled=Updater.Enabled;
        auto.Click+=(s,e)=>{lib.CheckApp=auto.IsChecked==true;Save();};
        d.Button("Check for app updates",()=>CheckAppUpdate(true)).IsEnabled=Updater.Enabled&&!checkingApp;
        d.Note(!Updater.Enabled?"Local build. A published repository and verification key are needed to enable app updates.":checkingApp?"Checking for updates…":updateText==""?"Updates take effect on restart. The last executable is saved beside the app.":updateText);
    }
    async void CheckAppUpdate(bool manual){
        if(!Updater.Enabled||checkingApp)return;
        checkingApp=true;if(page=="Tools")Settings();
        try{updateText=await Task.Run(()=>Updater.Stage());}
        catch(Exception ex){updateText="App update unavailable. "+ex.Message;}
        checkingApp=false;if(closing)return;
        if(page=="Tools")Settings();
        if(!manual&&updateText.Contains("Restart"))MessageBox.Show(window,updateText,"Downverse");
    }
}
}
