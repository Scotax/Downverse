using System;
using System.Linq;
using System.IO;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Threading.Tasks;

namespace Drift {
public partial class Library {
    public Dictionary<string,List<string>> Bookmarks=new Dictionary<string,List<string>>();
    public string WebProfile="Default";
}
partial class App {
    internal static string BrowserRoot(string profile){
        return profile=="Study"||profile=="Work"?Path.Combine(Playback.ProfileRoot,"profiles",profile):Playback.ProfileRoot;
    }
    internal static string BookmarkAddress(string text){
        Uri u;
        return Uri.TryCreate(text,UriKind.Absolute,out u)&&Detect.Web(u)?u.GetLeftPart(UriPartial.Path):"";
    }
    static void NavigationBar(DockPanel row,TextBox address,Func<Playback> current,Func<Task> go){
        Action<int> navigate=step=>{
            var watcher=current();
            if(watcher==null||watcher.View.CoreWebView2==null)return;
            var web=watcher.View.CoreWebView2;
            if(step<0&&web.CanGoBack)web.GoBack();
            if(step>0&&web.CanGoForward)web.GoForward();
            if(step==0)web.Reload();
        };
        AddDock(row,ActionButton("Back",()=>navigate(-1)),Dock.Left);
        AddDock(row,ActionButton("Forward",()=>navigate(1)),Dock.Left);
        AddDock(row,ActionButton("Reload",()=>navigate(0)),Dock.Left);
        AddDock(row,ActionButton("Go",async()=>await go()),Dock.Right);
        address.KeyDown+=async(s,e)=>{if(e.Key==Key.Enter){e.Handled=true;await go();}};
        row.Children.Add(address);
    }
    static TextBlock PlayerTools(Window owner,StackPanel side,Func<Playback> player,Action<string> message,Action selected){
        var badge=Note("uBlock Origin Lite");
        badge.Foreground=Brush("Violet");badge.Margin=new Thickness(0,0,0,12);side.Children.Add(badge);
        var buttons=new WrapPanel{Margin=new Thickness(0,0,0,8)};side.Children.Add(buttons);
        Button pick=null;
        pick=ActionButton("Pick on page",async()=>{
            var w=player();
            if(w==null||w.View.CoreWebView2==null){message("Open a page first.");return;}
            pick.Content="Cancel pick";
            try{if(await w.PickPlayer())selected();}
            finally{pick.Content="Pick on page";}
        });
        pick.ToolTip="Mark visible players and video links. Click one on the page to select it.";
        buttons.Children.Add(pick);
        buttons.Children.Add(ActionButton("Add URL",()=>{
            var w=player();
            if(w==null||w.View.CoreWebView2==null){message("Open a page first.");return;}
            var d=new Dialog(owner,"Add a media URL","Select");
            d.Note("Paste a video or player link you have permission to use. The current page will be attached.");
            var url=d.Field("Media URL","");url.MaxLength=16000;
            d.apply.Click+=(s,e)=>{
                if(!w.Choose(url.Text,"",true)){d.warning.Text="Use an accessible HTTP or HTTPS media link without sign-in parameters.";return;}
                d.box.Close();selected();
            };
            d.box.ShowDialog();
        }));
        return badge;
    }
    void BrowserWorkspace(){BrowserWindow().ShowDialog();}
    internal Window BrowserWindow(){
        bool temporary=Get<CheckBox>("Private").IsChecked==true||!lib.RememberSites;
        var win=new Window{Title="Downverse   /   Browser",Owner=testing?null:window,Width=Math.Min(1160,SystemParameters.WorkArea.Width),Height=Math.Min(800,SystemParameters.WorkArea.Height),MinWidth=760,MinHeight=480,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Brush("Base")};
        var shell=new DockPanel{Background=Brush("Base"),Margin=new Thickness(16)};win.Content=shell;
        var top=new DockPanel{Margin=new Thickness(0,0,0,12)};AddDock(shell,top,Dock.Top);
        var profiles=new ComboBox{ItemsSource=new[]{"Default","Study","Work","Private"},SelectedItem=temporary?"Private":lib.WebProfile,Width=125};
        if(profiles.SelectedIndex<0)profiles.SelectedIndex=0;
        profiles.IsEnabled=!temporary;
        var tabs=new TabControl{Name="Sites",Background=Brush("Surface"),BorderBrush=Brush("Line")};
        var open=new Dictionary<TabItem,Playback>();
        var note=Note("Choose a profile before opening a new tab. Check the site address before signing in.");
        note.Margin=new Thickness(2,10,2,0);AddDock(shell,note,Dock.Bottom);
        Action<string> newTab=null;
        newTab=initial=>{
            string profile=(string)profiles.SelectedItem;bool save=profile!="Private";
            if(save){lib.WebProfile=profile;Save();}
            var tab=new TabItem{Header=profile+"   /   New tab",Foreground=System.Windows.Media.Brushes.Black};
            var body=new DockPanel{Margin=new Thickness(10)};tab.Content=body;tabs.Items.Add(tab);tabs.SelectedItem=tab;
            var row=new DockPanel{Margin=new Thickness(0,0,0,8)};AddDock(body,row,Dock.Top);
            var address=new TextBox{Text=initial,MaxLength=16000,VerticalContentAlignment=VerticalAlignment.Center,ToolTip="Enter a site or lesson address",Padding=new Thickness(8,4,8,4)};
            var content=new Grid{Background=Brush("Field")};
            var hint=Note("Enter a page URL above and press Enter.",true);hint.HorizontalAlignment=HorizontalAlignment.Center;content.Children.Add(hint);
            var side=new StackPanel{Width=220,Margin=new Thickness(12,2,0,0)};
            var sideScroll=new ScrollViewer{Content=side,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Width=246};AddDock(body,sideScroll,Dock.Right);
            body.Children.Add(content);
            var list=new ListBox{Height=145,Margin=new Thickness(0,8,0,8),Background=Brush("Field"),Foreground=Brush("Ink"),BorderBrush=Brush("Line")};
            if(!lib.Bookmarks.ContainsKey(profile)&&save)lib.Bookmarks[profile]=new List<string>();
            var saved=save?lib.Bookmarks[profile]:new List<string>();list.ItemsSource=saved;
            var info=new TextBlock{Text=save?profile+" profile":"Private tab",TextWrapping=TextWrapping.Wrap,Foreground=Brush("Muted"),Margin=new Thickness(0,8,0,12)};
            side.Children.Add(Note("Detected media",true));side.Children.Add(info);
            var candidates=new StackPanel();
            Playback watch=null;Discovery hits=null;string current="";
            bool manuallySelected=false;
            Action draw=()=>{
                candidates.Children.Clear();if(hits==null)return;
                if(!manuallySelected){
                    var single=hits.SingleVideo();
                    foreach(var item in hits.Items)item.Selected=item==single;
                }
                foreach(var item in hits.Items.OrderByDescending(x=>x.Score).Take(32)){
                    var cb=new CheckBox{IsChecked=item.Selected,Content=Note(item.Kind+"  ·  "+new Uri(item.Url).Host),ToolTip=item.Url,Margin=new Thickness(0,6,0,6)};
                    cb.Click+=(s,e)=>{manuallySelected=true;item.Selected=cb.IsChecked==true;};candidates.Children.Add(cb);
                }
            };
            var badge=PlayerTools(win,side,()=>watch,msg=>info.Text=msg,()=>{
                manuallySelected=true;draw();info.Text="Selected. Check the link below and add it to Downloads.";
            });
            var use=ActionButton("Add selected to Downloads",()=>{
                if(hits==null||hits.Protected||!hits.Items.Any(x=>x.Selected)){info.Text="Play the video and select a result first.";return;}
                var selected=hits.Items.Where(x=>x.Selected).ToArray();
                if(page!="Home")Page("Home");
                if(!save){Get<CheckBox>("Private").IsChecked=true;cache.Clear();images.Clear();picks.Clear();}
                if(String.IsNullOrWhiteSpace(OnlineText)&&selected.Length==1&&hits.SingleVideo()==selected[0]){
                    ApplyFound(new List<string>{hits.Source},new[]{hits},false,true);win.Close();return;
                }
                Append(String.Join(Environment.NewLine,selected.Select(x=>x.Url)));
                foreach(var x in selected)selections[x.Url]=x;
                Count();win.Close();
            },"Primary");use.Height=38;side.Children.Add(use);
            side.Children.Add(ActionButton("Review all players",()=>{
                if(hits==null)return;
                manuallySelected=true;var d=MakeReview(win,new[]{hits},false,true);d.apply.Click+=(s,e)=>d.box.Close();d.box.ShowDialog();draw();
            }));
            side.Children.Add(candidates);
            side.Children.Add(new Separator{Margin=new Thickness(0,14,0,14)});
            side.Children.Add(Note("Bookmarks",true));side.Children.Add(list);
            side.Children.Add(ActionButton("Bookmark this page",()=>{
                var link=BookmarkAddress(current);
                if(link!=""&&!saved.Contains(link)){saved.Add(link);list.Items.Refresh();Save();}
            }));
            side.Children.Add(ActionButton("Remove bookmark",()=>{if(list.SelectedItem!=null){saved.Remove((string)list.SelectedItem);list.Items.Refresh();Save();}}));
            var privacy=new TextBlock{TextWrapping=TextWrapping.Wrap,Text=save?"Bookmarks omit query parameters. Double-click one to open it.":"Private bookmarks last for this tab only.",Foreground=Brush("Muted"),Margin=new Thickness(0,10,0,0)};
            side.Children.Add(privacy);
            Func<Task> go=async()=>{
                var url=LinkSpec.Address(address.Text);
                if(url==""){info.Text="Enter one valid HTTP or HTTPS URL.";return;}
                try{
                    if(watch!=null){if(watch.View.CoreWebView2!=null)watch.View.CoreWebView2.Navigate(url);return;}
                    hits=new Discovery(url);
                    watch=new Playback(BrowserRoot(profile),hits,msg=>{info.Text=hits.Items.Count+" found   ·   "+msg;draw();},save){FollowNavigation=true};
                    open[tab]=watch;
                    watch.BlockerStatus+=text=>{badge.Text=text;badge.ToolTip=text;};
                    watch.LocationChanged+=uri=>{
                        manuallySelected=false;current=uri.AbsoluteUri;address.Text=current;address.CaretIndex=0;
                        tab.Header=profile+"   /   "+uri.IdnHost.Substring(0,Math.Min(22,uri.IdnHost.Length));
                        address.Foreground=Brush(uri.Scheme=="https"?"Ink":"Error");
                    };
                    content.Children.Clear();content.Children.Add(watch.View);
                    await watch.Start();
                }catch(Exception e){info.Text="Cannot open this page. "+e.Message;if(watch!=null){watch.Dispose();open.Remove(tab);watch=null;}content.Children.Clear();}
            };
            NavigationBar(row,address,()=>watch,go);
            list.MouseDoubleClick+=async(s,e)=>{if(list.SelectedItem!=null){address.Text=(string)list.SelectedItem;await go();}};
            address.Focus();
        };
        AddDock(top,ActionButton("Close tab",()=>{
            var tab=tabs.SelectedItem as TabItem;if(tab==null)return;
            if(open.ContainsKey(tab)){open[tab].Dispose();open.Remove(tab);}
            tabs.Items.Remove(tab);if(tabs.Items.Count==0)newTab("");
        }),Dock.Right);
        AddDock(top,ActionButton("+ New tab",()=>newTab("")),Dock.Right);
        AddDock(top,profiles,Dock.Right);
        top.Children.Add(Note("Downverse    /    Browser",true));shell.Children.Add(tabs);
        int bad,dup;var urls=Inputs(out bad,out dup);
        newTab(!local&&urls.Count==1?urls[0]:"");
        win.Closed+=(s,e)=>{foreach(var player in open.Values)player.Dispose();open.Clear();};
        return win;
    }
}
}
