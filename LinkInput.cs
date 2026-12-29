using System;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Windows;
using System.Threading.Tasks;
using System.Windows.Controls;

namespace Drift {
// A pasted command is a description of a download, never a command to run.
sealed class LinkSpec {
    public string Url="",Page="",Title="",Format="",Quality="",SuggestedTitle="";
    static readonly Regex Command=new Regex(@"^\s*[\[\x60]*\s*(?:\.\\|\./)?yt-dlp(?:\.exe)?(?:\s|$)",RegexOptions.IgnoreCase);
    static readonly Regex Words=new Regex(@"\G\s*(?:""([^""]*)""|'([^']*)'|([^\s""']+))");
    public static bool LooksLike(string line){
        return Command.IsMatch(line)||Regex.IsMatch(line,@"(?i)(?:^|\s)--referr?er(?:\s|=)");
    }
    public static string Address(string value){
        string address=value.Trim().Replace(@"\:",":").Replace(@"\/","/").Replace("&amp;","&");
        if(address.StartsWith("//"))address="https:"+address;
        else if(Regex.IsMatch(address,@"^(?:[\p{L}\d-]+\.)+[\p{L}]{2,63}(?::\d{1,5})?(?:[/?#]|$)"))address="https://"+address;
        Uri uri;
        if(address.Length>16000||address.Any(Char.IsWhiteSpace)||address.Any(Char.IsControl)||
            address.IndexOfAny(new[]{'"','<','>','\\'})>=0||!Uri.TryCreate(address,UriKind.Absolute,out uri)||!Detect.Web(uri))return "";
        return address;
    }
    public static LinkSpec Read(string line){
        if(line.Length>50000)return null;
        var raw=line.Trim().Trim('\u0060').Trim().Replace('\u201c','"').Replace('\u201d','"');
        if(raw.StartsWith("[")&&raw.EndsWith("]"))raw=raw.Substring(1,raw.Length-2).Trim();
        if(!Command.IsMatch(raw))return null;
        raw=Regex.Replace(raw,@"(?i)(?<=\s)(--(?:referr?er|merge-output-format|output))=","$1 ");
        var words=new List<string>();
        int start=0;
        while(start<raw.Length){
            var m=Words.Match(raw,start);
            if(!m.Success||words.Count>16)return null;
            words.Add(m.Groups[1].Success?m.Groups[1].Value:m.Groups[2].Success?m.Groups[2].Value:m.Groups[3].Value);
            start+=m.Length;
        }
        var spec=new LinkSpec();
        for(int i=1;i<words.Count;i++){
            string word=words[i];
            if(word=="--"&&i==words.Count-2)continue;
            if(!word.StartsWith("-")){
                if(spec.Url!=""||(spec.Url=Address(word))=="")return null;
                continue;
            }
            if(++i>=words.Count)return null;
            string value=words[i];
            switch(word){
                case "--referrer":case "--referer":
                    if(spec.Page!=""||(spec.Page=Address(value))=="")return null;
                    break;
                case "--merge-output-format":
                    spec.Format=Engine.Video.FirstOrDefault(x=>x!="Original"&&x.Equals(value,StringComparison.OrdinalIgnoreCase));
                    if(spec.Format==null)return null;
                    break;
                case "-o":case "--output":
                    var stem=Regex.Replace(value,@"(?i)\.(?:%\(ext\)s|mp4|webm|mkv)$","");
                    if(stem=="%(title)s")break;
                    if(stem.Contains("%(")||stem.IndexOfAny(new[]{'/','\\',':'})>=0)return null;
                    spec.Title=Engine.CleanTitle(stem);
                    break;
                default:return null;
            }
        }
        return spec.Url==""?null:spec;
    }
}

// Suggestions are editable, but only an explicit rename overrides the output
// template. This keeps playlist item names, IDs and format suffixes intact.
sealed class TitleField {
    readonly TextBox field;
    readonly TextBlock label;
    bool writing,automatic,batch;
    string suggestion="",kind="";
    public string Custom {get{return automatic?"":Engine.CleanTitle(field.Text);}}
    public TitleField(TextBox field,TextBlock label){
        this.field=field;this.label=label;
        field.TextChanged+=(s,e)=>{if(!writing){automatic=false;Caption();}};
        field.LostKeyboardFocus+=(s,e)=>Refresh();
        Caption();
    }
    void Caption(){
        label.Text=batch?"Batch title (optional)":automatic?kind+"  ·  Auto":field.Text.Length>0?"Custom title":"Title (optional)";
    }
    void Write(string value,bool auto){
        automatic=auto;
        writing=true;
        try{if(field.Text!=value)field.Text=value;}
        finally{writing=false;}
        Caption();
    }
    public void SetCustom(string text){
        suggestion="";Write(text??"",false);
    }
    void Refresh(){
        if(automatic||field.Text.Length==0&&!field.IsKeyboardFocusWithin)
            Write(suggestion,suggestion!="");
        else Caption();
    }
    public void Suggest(string value,string origin="Title",bool multiple=false){
        batch=multiple;kind=origin;
        value=Regex.Replace(value??"",@"[\s\x00-\x1f\u202a-\u202e\u2066-\u2069]+"," ").Trim();
        if(value.Length>512)value=value.Substring(0,Char.IsHighSurrogate(value[511])?511:512);
        suggestion=multiple||value=="NA"?"":value;
        Refresh();
    }
}

partial class App {
    TitleField mainTitle;
    bool AutomaticPreviews {get{return lib.Smart&&!lib.Lean&&Get<CheckBox>("Private").IsChecked!=true;}}
    Media RecentMedia(string key){
        Media m;
        return Get<CheckBox>("Private").IsChecked!=true&&cache.TryGetValue(key,out m)&&m.Fetched>=DateTime.UtcNow.AddMinutes(-15)?m:null;
    }
    string SuggestedName(string url,string parent,bool playlist){
        if(playlist||local||String.IsNullOrEmpty(parent))return "";
        Candidate hit;LinkSpec card;
        if(selections.TryGetValue(url,out hit)&&hit.EmbeddingPage==parent&&hit.SuggestedTitle!="")return hit.SuggestedTitle;
        if(commandOptions.TryGetValue(url,out card)&&Engine.ParentPage(card.Page,url)==parent)return card.SuggestedTitle;
        return "";
    }
    void ShowSourceTitle(TitleField field,string url,string parent,bool playlist){
        string suggested=SuggestedName(url,parent,playlist);
        if(suggested!=""){field.Suggest(suggested,"Page title");return;}
        var media=RecentMedia(MediaKey(url,playlist,parent));
        string name=media==null?"":media.Title;
        Pick pick;
        if(String.IsNullOrWhiteSpace(name)&&picks.TryGetValue(url,out pick)&&pick.Playlist==playlist&&pick.Parent==parent)name=pick.Title;
        if(!String.IsNullOrWhiteSpace(name)){
            field.Suggest(name,playlist?"Playlist title":"Title");return;
        }
        Candidate hit;
        if(selections.TryGetValue(url,out hit)&&hit.EmbeddingPage==parent&&!String.IsNullOrWhiteSpace(hit.Label)&&hit.Label!=new Uri(url).Host){
            field.Suggest(hit.Label,"Player title");return;
        }
        Task<Discovery> scan;
        if(scans.TryGetValue(url,out scan)&&scan.Status==TaskStatus.RanToCompletion&&!scan.Result.Protected){
            field.Suggest(Candidate.PageName(scan.Result.Title,url),"Page title");return;
        }
        if(field==mainTitle&&links.Text.Length<32000&&links.Text.TrimStart().StartsWith("<")){
            field.Suggest(Detect.InlineTitle(links.Text,url),"Player title");return;
        }
        field.Suggest("");
    }
    LinkSpec shownCard;
    void SyncTitle(List<string> input){
        if(page!="Home")return;
        LinkSpec card=null;
        if(input.Count==1&&input[0]!=singleCommand)commandOptions.TryGetValue(input[0],out card);
        Candidate selected;
        if(input.Count==1&&selections.TryGetValue(input[0],out selected)&&!String.IsNullOrEmpty(selected.CustomTitle)){
            mainTitle.SetCustom(selected.CustomTitle);selected.CustomTitle="";
        }
        if(shownCard!=card){
            if(shownCard!=null&&singleCommand==""){shownCard.Title=mainTitle.Custom;mainTitle.SetCustom("");}
            shownCard=card;
            if(card!=null&&card.Title!="")mainTitle.SetCustom(card.Title);
        }
        if(input.Count!=1){mainTitle.Suggest("","Title",input.Count>1);return;}
        var url=input[0];
        ShowSourceTitle(mainTitle,url,ParentFor(url),PlaylistFor(url));
    }

    TextBox embedBox;
    bool loadingInput;
    string inputIssue="";
    readonly Dictionary<string,LinkSpec> commandOptions=new Dictionary<string,LinkSpec>();
    string singleCommand="";
    bool PageOnly {get{return !local&&String.IsNullOrWhiteSpace(links.Text)&&!String.IsNullOrWhiteSpace(embedBox.Text);}}
    string OnlineText {get{return PageOnly?LinkSpec.Address(embedBox.Text):links.Text;}}
    void ClearOnline(){
        loadingInput=true;
        try{
            shownCard=null;pairedVideo="";links.Clear();embedBox.Clear();mainTitle.SetCustom("");
            commandOptions.Clear();selections.Clear();cardCourse="";singleCommand="";inputIssue="";
        }finally{loadingInput=false;}
        ResetFind();Count();
    }
    void LinkChanged(){
        if(loadingInput)return;
        if(page!="Home"){ResetFind();Count();return;}
        loadingInput=true;
        try{
            ResetFind();inputIssue="";
            string input=links.Text;
            var pending=new List<LinkSpec>();
            if(input.IndexOf("yt-dlp",StringComparison.OrdinalIgnoreCase)>=0||input.IndexOf("--ref",StringComparison.OrdinalIgnoreCase)>=0){
                var lines=Regex.Split(Regex.Replace(input,@"[\\^\x60]\s*\r?\n\s*"," "),@"\r?\n");
                for(int i=0;i<lines.Length;i++){
                    if(!LinkSpec.LooksLike(lines[i]))continue;
                    var spec=LinkSpec.Read(lines[i]);
                    if(spec==null){
                        inputIssue=Regex.IsMatch(lines[i],@"(?i)[""']link[""']")?"Replace Link with the actual video URL.":
                            "Use one video URL per command. Supported options are --referer, --merge-output-format and -o with a filename.";
                        break;
                    }
                    pending.Add(spec);lines[i]=spec.Url;
                }
                if(pending.Count>0&&inputIssue==""){
                    links.Text=String.Join(Environment.NewLine,lines);
                    links.CaretIndex=links.Text.Length;
                }
            }
            int bad,dup;
            var targets=Engine.Parse(links.Text,out bad,out dup);
            if(pairedVideo!=""&&(targets.Count!=1||targets[0]!=pairedVideo||pending.Count>0)){
                // The original page belongs to the detected video, never to the next paste.
                embedBox.Clear();pairedVideo="";
            }
            if(singleCommand!=""&&(targets.Count!=1||targets[0]!=singleCommand||pending.Count>0)){
                if(targets.Contains(singleCommand)&&commandOptions.ContainsKey(singleCommand)){
                    var previous=commandOptions[singleCommand];
                    previous.Title=mainTitle.Custom;previous.Page=LinkSpec.Address(embedBox.Text);
                    previous.Format=opt.Audio?"":opt.VideoType;
                }
                embedBox.Clear();mainTitle.SetCustom("");singleCommand="";
            }
            if(targets.Count==0)cardCourse="";
            var current=new HashSet<string>(targets);
            foreach(var key in commandOptions.Keys.Where(k=>!current.Contains(k)).ToArray())commandOptions.Remove(key);
            if(inputIssue=="")foreach(var item in pending){
                commandOptions[item.Url]=item;
                selections.Remove(item.Url);picks.Remove(item.Url);
                if(targets.Count!=1)continue;
                singleCommand=item.Url;
                embedBox.Text=item.Page;mainTitle.SetCustom(item.Title);
                if(item.Format!=""){opt.VideoType=item.Format;Mode(false);}
            }
            PruneSelections();
        }finally{loadingInput=false;}
        Count();
    }
    string InputPage(string url){
        if(local||PageOnly)return "";
        LinkSpec item;
        if(commandOptions.TryGetValue(url,out item)&&singleCommand!=url)return Engine.ParentPage(item.Page,url);
        return Engine.ParentPage(LinkSpec.Address(embedBox.Text),url);
    }
    string CommandFormat(string url){
        LinkSpec item;
        return !local&&singleCommand!=url&&commandOptions.TryGetValue(url,out item)?item.Format:"";
    }
    void SetUpInput(){
        var name=Get<TextBox>("CustomTitle");
        mainTitle=new TitleField(name,Txt("TitleLabel"));
        var copy=Btn("CopyTitle");
        name.TextChanged+=(s,e)=>{
            copy.Visibility=Show(!String.IsNullOrWhiteSpace(name.Text));
            copy.Content="Copy title";
        };
        copy.Click+=async(s,e)=>{
            try{
                Clipboard.SetText(name.Text);
                copy.Content="Copied";
                await Task.Delay(1500);
                copy.Content="Copy title";
            }catch{Alert("Clipboard busy. Select the title and press Ctrl+C.");}
        };
        embedBox=Get<TextBox>("EmbedPage");
        embedBox.TextChanged+=(s,e)=>{
            Txt("EmbedHint").Visibility=Show(embedBox.Text.Length==0);
            if(loadingInput||page!="Home")return;
            if(pairedVideo!=""){
                selections.Remove(pairedVideo);picks.Remove(pairedVideo);pairedVideo="";
            }
            ResetFind();Count();
        };
        links.TextChanged+=(s,e)=>LinkChanged();
        Btn("ClearInput").Click+=(s,e)=>{if(local)links.Clear();else ClearOnline();};
        Btn("PastePage").Click+=(s,e)=>{
            try{embedBox.Text=Clipboard.GetText().Trim();embedBox.Focus();embedBox.SelectAll();}
            catch{Alert("Clipboard busy. Paste the page directly.");}
        };
    }
}
}
