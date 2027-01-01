using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Net;
using System.Xml.Linq;
using System.Diagnostics;
using Forms=System.Windows.Forms;

namespace PlayBridge {
sealed partial class Program {
    ListBox rows;
    TextBlock report,heading;
    TextBox find;
    List<Entry> entries=new List<Entry>(),recent=new List<Entry>();
    readonly Stack<Entry> path=new Stack<Entry>();
    readonly DispatcherTimer libraryTimer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(6)};
    Forms.NotifyIcon trayIcon;
    Library library;
    string artPath,mode="NORMAL",sleep="",revision;
    bool fading,loading,changing,checking;
    int pageVersion;
    Point pressed;
    Entry drag;
    string Page {get{return path.Count==0?"Q:0":path.Peek().Id;}}
    bool Free {get{return Target!=null && !busy && !occupied && !changing && relay==null && (song==null || !song.IsBridge);}}
    Entry Selected {get{return (Entry)rows.SelectedItem;}}
    Button B(string name){return Element<Button>(name);}
    void ShowWindow(){
        window.Show();if(window.WindowState==WindowState.Minimized)window.WindowState=WindowState.Normal;
        window.Activate();
    }
    void Tray(){
        var icon=System.Drawing.Icon.ExtractAssociatedIcon(System.Reflection.Assembly.GetExecutingAssembly().Location);
        var menu=new Forms.ContextMenuStrip();
        trayIcon=new Forms.NotifyIcon{Icon=icon,Text="PlayBridge  ·  Sonos",ContextMenuStrip=menu,Visible=true};
        trayIcon.MouseClick+=(s,e)=>{if(e.Button==Forms.MouseButtons.Left)ShowWindow();};
        menu.Items.Add("打开 PlayBridge",null,(s,e)=>ShowWindow());
        var togglePlay=menu.Items.Add("播放 / 暂停",null,async(s,e)=>await ReadSong(song.State=="PLAYING"?"Pause":"Play"));
        var next=menu.Items.Add("下一首",null,async(s,e)=>await ReadSong("Next"));
        var stop=menu.Items.Add("停止电脑投送",null,async(s,e)=>{if(relay!=null && !busy)await End("");});
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("退出 PlayBridge",null,(s,e)=>{exit=true;window.Close();});
        menu.Opening+=(s,e)=>{
            togglePlay.Enabled=Free && song!=null && toggle.IsEnabled;
            togglePlay.Text=song!=null && song.State=="PLAYING"?"暂停 Sonos":"播放 Sonos";
            next.Enabled=Free && B("Next").IsEnabled;
            stop.Enabled=relay!=null && !busy;
        };
        window.Closed+=(s,e)=>{trayIcon.Visible=false;trayIcon.Dispose();menu.Dispose();icon.Dispose();};
    }
    Entry RowAt(RoutedEventArgs e){var hit=ItemsControl.ContainerFromElement(rows,e.OriginalSource as DependencyObject) as ListBoxItem;return hit==null?null:hit.DataContext as Entry;}
    void InitPlayer(){
        rows=Element<ListBox>("Rows");report=Element<TextBlock>("Report");
        heading=Element<TextBlock>("Heading");find=Element<TextBox>("Find");
        B("Tray").Click+=(s,e)=>window.Hide();
        B("Quit").Click+=(s,e)=>{exit=true;window.Close();};
        B("Groups").Click+=(s,e)=>Groups();
        foreach(RadioButton tab in Element<StackPanel>("Sections").Children){
            tab.Checked+=async(s,e)=>{
                var button=(RadioButton)s;
                path.Clear();path.Push(new Entry{Id=(string)button.Tag,Title=(string)button.Content});
                find.Clear();await LoadPage();
            };
        }
        B("Back").Click+=async(s,e)=>{if(path.Count>1)path.Pop();find.Clear();await LoadPage();};
        B("Reload").Click+=async(s,e)=>await LoadPage();
        B("Locate").Click+=(s,e)=>{find.Clear();var item=entries.FirstOrDefault(x=>x.Current);
            if(item!=null){rows.SelectedItem=item;rows.ScrollIntoView(item);}else report.Text="当前音源没有使用队列。";};
        find.TextChanged+=(s,e)=>FilterRows();
        find.KeyDown+=async(s,e)=>{if(e.Key==System.Windows.Input.Key.Enter)await Search();else if(e.Key==System.Windows.Input.Key.Escape)find.Clear();};
        B("SearchGo").Click+=async(s,e)=>await Search();
        rows.SelectionChanged+=(s,e)=>EnablePlayer();
        rows.MouseDoubleClick+=async(s,e)=>{if(ItemsControl.ContainerFromElement(rows,e.OriginalSource as DependencyObject)!=null)await OpenRow();};
        rows.PreviewMouseRightButtonDown+=(s,e)=>{
            var hit=ItemsControl.ContainerFromElement(rows,e.OriginalSource as DependencyObject) as ListBoxItem;
            if(hit!=null){hit.IsSelected=true;More(null);e.Handled=true;}
        };
        rows.KeyDown+=async(s,e)=>{
            if(e.Key==System.Windows.Input.Key.Enter){e.Handled=true;await OpenRow();}
            if(e.Key==System.Windows.Input.Key.Delete && Free && Selected!=null)await Remove(Selected);
        };
        rows.AllowDrop=true;
        rows.PreviewMouseLeftButtonDown+=(s,e)=>{
            pressed=e.GetPosition(rows);
            drag=RowAt(e);
        };
        rows.PreviewMouseMove+=(s,e)=>{
            if(e.LeftButton!=MouseButtonState.Pressed || drag==null || !Free || loading || !(drag.Queue || drag.SavedTrack) || Page!=drag.Parent)return;
            if(Math.Abs(e.GetPosition(rows).Y-pressed.Y)<SystemParameters.MinimumVerticalDragDistance)return;
            var item=drag;drag=null;DragDrop.DoDragDrop(rows,item,DragDropEffects.Move);
        };
        rows.Drop+=async(s,e)=>{
            var to=RowAt(e);
            var from=e.Data.GetData(typeof(Entry)) as Entry;
            if(Free && from!=null && to!=null && to!=from && from.Parent==to.Parent && entries.Contains(from))
                await Run(()=>library.Move(from,to.Index),"已调整顺序",to.Index);
        };
        B("Open").Click+=async(s,e)=>await OpenRow();
        B("Mark").Click+=async(s,e)=>await Mark(Selected);
        B("More").Click+=(s,e)=>More(B("More"));
        B("PlayNext").Click+=async(s,e)=>await Add(Selected,true);
        B("Enqueue").Click+=async(s,e)=>await Add(Selected,false);
        B("Up").Click+=async(s,e)=>await Move(-1);
        B("Down").Click+=async(s,e)=>await Move(1);
        B("Save").Click+=async(s,e)=>await Create(null,Page=="Q:0");
        B("Clear").Click+=async(s,e)=>{
            var room=Target;if(Ask("清空播放队列？","将移除队列中的所有歌曲，队列播放也会停止。保存的歌单不会被删除。"))
                await Run(()=>room.Call("RemoveAllTracksFromQueue"),"队列已清空");
        };
        B("Shuffle").Click+=async(s,e)=>await SetMode(true);
        B("Repeat").Click+=async(s,e)=>await SetMode(false);
        B("Fade").Click+=async(s,e)=>{var room=Target;await Run(()=>room.Call("SetCrossfadeMode","CrossfadeMode",fading?"0":"1"),"已更新淡入淡出");};
        B("Sleep").Click+=(s,e)=>{
            var menu=new ContextMenu();
            foreach(int n in new[]{0,15,30,45,60,90,120}){
                int minutes=n;
                Option(menu,n==0?"取消定时":n+" 分钟后停止",async()=>{
                    var room=Target;
                    string when=minutes==0?"":TimeSpan.FromMinutes(minutes).ToString(@"h\:mm\:ss");
                    await Run(()=>room.Call("ConfigureSleepTimer","NewSleepTimerDuration",when),minutes==0?"已取消定时":"定时已生效");
                });
            }
            Popup(menu,B("Sleep"));
        };
        libraryTimer.Tick+=async(s,e)=>await SyncPlayer();
        window.Closed+=(s,e)=>libraryTimer.Stop();
        ResetLibrary();
    }

    void ResetLibrary(){
        pageVersion++;loading=false;revision=null;entries.Clear();recent.Clear();artPath=null;
        library=Target==null?null:new Library(Target);
        path.Clear();path.Push(new Entry{Id="Q:0",Title="播放队列"});
        Element<RadioButton>("TabQueue").IsChecked=true;find.Clear();rows.ItemsSource=null;
        report.Text="";EnablePlayer();
    }
    void EnablePlayer(){
        var row=Selected;
        bool active=Free && !loading;
        B("Groups").IsEnabled=Free;
        Element<System.Windows.Controls.Primitives.UniformGrid>("Modes").IsEnabled=Free && song!=null;
        Element<StackPanel>("Sections").IsEnabled=Target!=null && !changing;
        bool editing=row!=null && (row.Queue || row.SavedTrack) && Page==row.Parent;
        bool add=row!=null && row.Playable && !row.Queue && !row.Direct;
        B("Open").Content=row!=null && row.Folder?"打开":row!=null && row.Shortcut?"打开服务 ↗":"播放";
        B("Open").IsEnabled=row!=null && !loading && !changing && (row.Folder || row.Shortcut || (active && row.Playable));
        foreach(var name in new[]{"Up","Down","Mark","PlayNext","Enqueue"}){
            bool show=name=="Mark"?row!=null && row.Playable && !row.Favorite:
                name=="Up" || name=="Down"?editing:add;
            B(name).Visibility=show?Visibility.Visible:Visibility.Collapsed;
            B(name).IsEnabled=active && show && (name!="Up" || row.Index>1) && (name!="Down" || row.Index<entries.Count);
        }
        B("More").IsEnabled=active && row!=null;
        B("Save").Visibility=Page=="Q:0" || Page=="SQ:"?Visibility.Visible:Visibility.Collapsed;
        B("Save").Content=Page=="Q:0"?"保存队列":"＋ 新建歌单";
        B("Save").IsEnabled=active && (entries.Count>0 || Page=="SQ:");
        B("Clear").Visibility=B("Locate").Visibility=Page=="Q:0"?Visibility.Visible:Visibility.Collapsed;
        B("Clear").IsEnabled=active && entries.Count>0;
        B("Back").Visibility=path.Count>1?Visibility.Visible:Visibility.Collapsed;
        B("Back").IsEnabled=B("Reload").IsEnabled=B("SearchGo").IsEnabled=!changing && Target!=null;
    }
    async void UpdatePlayer(NativeTrack track){
        var artist=Element<TextBlock>("Artist");
        artist.Text=track==null?"":string.Join("  ·  ",new[]{track.Artist,track.Album}.Where(x=>!string.IsNullOrWhiteSpace(x)));
        if(track!=null && artist.Text=="")artist.Text=Target==null?"":Target.Name;
        var hit=track==null?null:entries.FirstOrDefault(x=>x.Queue && x.Index.ToString()==track.Track && x.Url==track.Resource);
        if(hit!=null && Page=="Q:0" && entries.All(x=>!x.Current) && !rows.IsKeyboardFocusWithin && find.Text==""){
            rows.SelectedItem=hit;rows.ScrollIntoView(hit);
        }
        if(track!=null && track.State=="PLAYING" && !track.IsBridge && track.Resource!="" && (recent.Count==0 || recent[0].Url!=track.Resource || (hit!=null && recent[0].Meta==""))){
            var past=hit==null?new Entry{Title=track.Title,Subtitle=artist.Text,Url=track.Resource,Kind="object.item.audioItem.musicTrack",Meta="",Id="-1"}:
                new Entry{Title=hit.Title,Subtitle=hit.Subtitle,Url=hit.Url,Kind=hit.Kind,Meta=hit.Meta,Id=hit.Id,Protocol=hit.Protocol,Art=hit.Art};
            past.Parent="history";
            if(track.Resource.StartsWith("x-rincon-stream:"))past.Title="线路输入";
            recent.RemoveAll(x=>x.Url==past.Url);recent.Insert(0,past);
            if(recent.Count>50)recent.RemoveAt(50);
            if(Page=="history"){entries=recent.ToList();FilterRows();}
        }
        bool changed=false;
        foreach(var row in entries){
            bool current=row==hit;
            if(row.Current!=current){row.Current=current;changed=true;}
        }
        if(changed)rows.Items.Refresh();
        EnablePlayer();
        string nextArt=track==null?null:track.Art??(hit==null?null:hit.Art);
        if(artPath==nextArt)return;
        artPath=nextArt;
        var cover=Element<Image>("Cover");cover.Source=null;
        if(string.IsNullOrEmpty(nextArt) || !nextArt.StartsWith("/getaa?") || Target==null)return;
        string url="http://"+Target.Address+":1400"+nextArt;
        try{
            var source=await Task.Run(()=>{
                var request=(HttpWebRequest)WebRequest.Create(url);
                request.Proxy=null;request.Timeout=3000;request.ReadWriteTimeout=3000;request.AllowAutoRedirect=false;
                using(var response=request.GetResponse())
                using(var stream=response.GetResponseStream()){
                    var bitmap=new BitmapImage();bitmap.BeginInit();bitmap.CacheOption=BitmapCacheOption.OnLoad;
                    bitmap.DecodePixelWidth=160;bitmap.StreamSource=stream;bitmap.EndInit();bitmap.Freeze();return bitmap;
                }
            });
            if(artPath==nextArt)cover.Source=source;
        }catch(Exception){ /* The speaker does not always have artwork. */ }
    }

    void FilterRows(int select=0){
        string q=find.Text.Trim();
        Element<TextBlock>("SearchHint").Visibility=q==""?Visibility.Visible:Visibility.Collapsed;
        var result=q==""?entries:entries.Where(x=>(x.Title+" "+x.Subtitle).IndexOf(q,StringComparison.CurrentCultureIgnoreCase)>=0).ToList();
        var last=Selected;
        rows.ItemsSource=result;
        rows.SelectedItem=result.FirstOrDefault(x=>select>0?x.Index==select:last!=null && x.Id==last.Id && x.Parent==last.Parent)
            ??result.FirstOrDefault(x=>x.Current)??result.FirstOrDefault();
        if(Selected!=null && (select>0 || last==null))rows.ScrollIntoView(Selected);
        var empty=Element<TextBlock>("Empty");empty.Visibility=result.Count==0?Visibility.Visible:Visibility.Collapsed;
        empty.Text=loading?"正在读取…":q!=""?"未找到匹配项":Page=="history"?"最近播放的歌曲会显示在这里":Page=="Q:0"?"队列为空，可从收藏夹或歌单添加":"暂无内容";
        Element<TextBlock>("Count").Text=loading?"读取中":result.Count+(Page=="Q:0" || Page.StartsWith("SQ:") && Page!="SQ:"?" 首":" 项");
        EnablePlayer();
    }
    async Task Search(){
        if(find.Text.Trim()=="" || library==null || changing)return;
        if(Page=="search")path.Pop();
        path.Push(new Entry{Id="search",Title="搜索结果"});await LoadPage();
    }
    async Task LoadPage(int select=0){
        var lib=library;if(lib==null)return;
        int version=++pageVersion;string id=Page;
        loading=true;heading.Text=path.Peek().Title;heading.ToolTip=heading.Text;
        report.Text="";EnablePlayer();
        Element<TextBlock>("Count").Text="读取中…";
        try{
            List<Entry> result;
            if(id=="history")result=recent.ToList();
            else result=await Task.Run(()=>{
                if(id!="search")return lib.Read(id);
                var all=lib.Read("Q:0");
                all.AddRange(lib.Read("FV:2"));
                foreach(var list in lib.Read("SQ:")){
                    all.Add(list);
                    var tracks=lib.Read(list.Id);
                    foreach(var t in tracks)t.Subtitle=list.Title+"  ·  "+t.Subtitle;
                    all.AddRange(tracks);
                }
                all.AddRange(lib.Read("A:TRACKS"));
                return all;
            });
            if(version!=pageVersion)return;
            entries=result;revision=result.Count>0?result[0].Update:null;
            if(song!=null)UpdatePlayer(song);
            report.Text=occupied || relay!=null?"投送中可浏览曲库。停止投送后可切换音源。":
                id=="history"?"仅保留本次运行中听过的最近 50 项。":
                id=="FV:2"?"服务目录在 Sonos 网页播放器中查找。可用性取决于服务授权。":
                id=="search"?"搜索范围包括队列、歌单、收藏和音乐库。":
                id=="Q:0"?"双击播放  ·  拖动调整顺序  ·  右键查看更多操作":
                id=="SQ:"?"双击打开歌单。可从「更多」中播放整张歌单。":"双击打开或播放，右键查看更多操作。";
        }catch(Exception ex){
            if(version!=pageVersion)return;
            entries=new List<Entry>();report.Text="读取失败，请刷新。"+ex.Message;
        }finally{
            if(version==pageVersion){loading=false;FilterRows(select);}
        }
        if(modeRoom!=Target)await SyncPlayer();
    }
    Speaker modeRoom;
    async Task SyncPlayer(){
        if(checking || !Free || loading || library==null)return;
        var room=Target;var lib=library;string id=Page;checking=true;
        try{
            var settings=await Task.Run(()=>{
                var transport=room.Call("GetTransportSettings");
                var fade=room.Call("GetCrossfadeMode");
                var timer=room.Call("GetRemainingSleepTimerDuration");
                var versionInfo=(id=="Q:0" || id.StartsWith("SQ:") || id=="FV:2")?lib.Browse(id,0,1):null;
                return new{Mode=(string)transport.Element("PlayMode"),Fade=(bool)fade.Element("CrossfadeMode"),
                    Sleep=(string)timer.Element("RemainingSleepTimerDuration"),Stamp=versionInfo};
            });
            if(room!=Target || !Free)return;
            modeRoom=room;mode=settings.Mode;fading=settings.Fade;sleep=settings.Sleep;
            B("Shuffle").Content=mode.StartsWith("SHUFFLE")?"随机  ✓":"随机";
            B("Repeat").Content=mode.EndsWith("ONE")?"单曲循环":mode=="SHUFFLE" || mode=="REPEAT_ALL"?"列表循环":"顺序播放";
            B("Fade").Content=fading?"淡入淡出 ✓":"淡入淡出";
            TimeSpan left;
            B("Sleep").Content=TimeSpan.TryParse(sleep,out left)?Math.Ceiling(left.TotalMinutes)+" 分钟":"定时关闭";
            var stamp=settings.Stamp;
            if(id==Page && stamp!=null && !loading && (entries.Count!=(int)stamp.Element("TotalMatches") ||
                entries.Count>0 && revision!=(string)stamp.Element("UpdateID")))await LoadPage();
        }catch(Exception){ /* Unsupported modes do not disable library browsing. */ }
        finally{checking=false;}
    }
    async Task SetMode(bool shuffle){
        bool random=mode.StartsWith("SHUFFLE");
        int loop=mode.EndsWith("ONE")?2:mode=="SHUFFLE" || mode=="REPEAT_ALL"?1:0;
        if(shuffle)random=!random;else loop=(loop+1)%3;
        var value=(random?new[]{"SHUFFLE_NOREPEAT","SHUFFLE","SHUFFLE_REPEAT_ONE"}:new[]{"NORMAL","REPEAT_ALL","REPEAT_ONE"})[loop];
        var room=Target;
        await Run(()=>room.Call("SetPlayMode","NewPlayMode",value),"已更新播放模式");
    }
    async Task Run(Action action,string done,int select=0){
        if(!Free || loading)return;
        changing=true;Lock(true);report.Text="正在处理…";
        string message=done;
        try{await Task.Run(action);}
        catch(Exception ex){message="操作未完成。"+ex.Message;}
        finally{changing=false;Lock(false);}
        if(exit)return;
        await Task.WhenAll(ReadSong(),LoadPage(select));
        await SyncPlayer();report.Text=message;report.ToolTip=message;
    }

    async Task OpenRow(){
        var row=Selected;if(row==null || loading || changing)return;
        if(row.Folder){path.Push(row);find.Clear();await LoadPage();return;}
        if(row.Shortcut){
            if(row.Id!="web" && !Ask("打开 Sonos 网页播放器？","「"+row.Title+"」是服务目录，没有可直接播放的地址。请在网页播放器中搜索该名称。"))return;
            Process.Start(new ProcessStartInfo("https://play.sonos.com/"){UseShellExecute=true});return;
        }
        if(Free && row.Playable)await Run(()=>library.Play(row,false),row.Queue || row.Direct?"已请求播放":"已加入队列并请求播放");
    }
    async Task Move(int delta){
        var row=Selected;int position=row.Index+delta;
        await Run(()=>library.Move(row,position),"顺序已更新",position);
    }
    async Task Add(Entry row,bool next){
        await Run(()=>library.Enqueue(row,next),next?"已设为下一首播放":"已追加到播放队列");
    }
    async Task Remove(Entry row){
        if(row==null || !(row.Queue || row.SavedTrack || row.List || row.Favorite))return;
        var verb=row.List?"删除整个 Sonos 播放列表":row.Favorite?"从 Sonos 收藏夹移除":row.Queue?"从队列移除":"从歌单移除";
        if(!Ask(verb+"？","「"+row.Title+"」"+(row.List?"及其所有条目将从 Sonos 中删除。":"")))return;
        await Run(()=>{if(row.List || row.Favorite)library.Delete(row.Id);else library.Move(row,0);},"已移除");
    }
    async Task Mark(Entry row){
        string title=Input("添加到 Sonos 收藏夹",row.Title);
        if(title!=null)await Run(()=>library.Favorite(row,title),"已添加到 Sonos 收藏夹");
    }
    async Task Create(Entry seed,bool save){
        string title=Input(save?"保存队列为 Sonos 播放列表":"新建 Sonos 播放列表","");
        if(title==null)return;
        await Run(()=>{
            if(library.Read("SQ:").Any(x=>string.Equals(x.Title,title,StringComparison.CurrentCultureIgnoreCase)))throw new Exception("已有同名歌单，请换个名称。");
            library.Create(title,seed,save);
        },"已创建「"+title+"」");
    }
    bool Ask(string title,string message){
        return MessageBox.Show(window,message,title,MessageBoxButton.OKCancel,MessageBoxImage.Question,MessageBoxResult.Cancel)==MessageBoxResult.OK;
    }
    string Input(string title,string value){
        var panel=new StackPanel{Margin=new Thickness(18)};
        var edit=new TextBox{Text=value,MaxLength=120,Padding=new Thickness(9,7,9,7),FontSize=15};
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,14,0,0)};
        var cancel=new Button{IsCancel=true,Content="取消",Padding=new Thickness(16,7,16,7)};
        var ok=new Button{IsDefault=true,Content="确定",Background=Brushes.Teal,Foreground=Brushes.White,Padding=new Thickness(18,7,18,7)};
        buttons.Children.Add(cancel);buttons.Children.Add(ok);panel.Children.Add(edit);panel.Children.Add(buttons);
        var dialog=new Window{Owner=window,Title=title,WindowStartupLocation=WindowStartupLocation.CenterOwner,Width=404,
            SizeToContent=SizeToContent.Height,Content=panel,ResizeMode=ResizeMode.NoResize,ShowInTaskbar=false,FontFamily=window.FontFamily,FontSize=14};
        ok.Click+=(s,e)=>{if(!string.IsNullOrWhiteSpace(edit.Text))dialog.DialogResult=true;};
        dialog.Loaded+=(s,e)=>{edit.Focus();edit.SelectAll();};
        return dialog.ShowDialog()==true?edit.Text.Trim():null;
    }
    static void Option(ItemsControl menu,string label,Func<Task> action){
        var item=new MenuItem{Header=label.Replace("_","__")};
        item.Click+=async(s,e)=>await action();menu.Items.Add(item);
    }
    static void Popup(ContextMenu menu,Button origin){
        menu.PlacementTarget=origin;
        menu.Placement=origin==null?System.Windows.Controls.Primitives.PlacementMode.MousePoint:System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen=true;
    }
    void More(Button origin){
        var row=Selected;if(row==null || !Free || loading)return;
        var menu=new ContextMenu();
        if(row.Folder || row.Shortcut)Option(menu,row.Folder?"打开":"打开 Sonos 网页播放器",OpenRow);
        if(row.Playable){
            Option(menu,row.List?"播放整张歌单":"立即播放",()=>Run(()=>library.Play(row,false),"已请求播放"));
            if(!row.Direct && !row.Queue){
                Option(menu,"下一首播放",()=>Add(row,true));
                Option(menu,"加入播放队列",()=>Add(row,false));
                Option(menu,"替换队列并播放…",async()=>{
                    if(Ask("替换播放队列？","将用「"+row.Title+"」替换现有队列并播放。"))await Run(()=>library.Play(row,true),"已替换队列并请求播放");
                });
            }
            if(!row.Direct && !row.Folder){
                var sub=new MenuItem{Header="添加到播放列表"};menu.Items.Add(sub);
                sub.Items.Add(new MenuItem{Header="正在读取…",IsEnabled=false});
                sub.SubmenuOpened+=async(s,e)=>{
                    try{
                        var all=await Task.Run(()=>library.Read("SQ:"));sub.Items.Clear();
                        Option(sub,"＋ 新建歌单…",()=>Create(row,false));
                        foreach(var dest in all){
                            var list=dest;
                            Option(sub,list.Title,()=>Run(()=>library.AddToList(list.Id,row),"已添加到「"+list.Title+"」"));
                        }
                    }catch(Exception ex){report.Text=ex.Message;}
                };
            }
            if(!row.Favorite)Option(menu,"添加到收藏夹…",()=>Mark(row));
        }
        if(row.List || row.Favorite){
            Option(menu,"重命名…",async()=>{
                string title=Input("重命名",row.Title);
                if(title!=null && title!=row.Title)await Run(()=>library.Rename(row,title),"已重命名");
            });
        }
        if(row.Queue || row.List || row.Favorite || row.SavedTrack){
            menu.Items.Add(new Separator());
            Option(menu,row.List?"删除歌单…":row.Favorite?"取消收藏…":"移除歌曲…",()=>Remove(row));
        }
        if(menu.Items.Count>0)Popup(menu,origin);
    }
    async void Groups(){
        var room=Target;
        try{
            var doc=await Task.Run(()=>XElement.Parse((string)room.Send("ZoneGroupTopology","GetZoneGroupState").Element("ZoneGroupState")));
            if(Target!=room || !Free)return;
            var groups=doc.Descendants("ZoneGroup").ToList();
            var member=doc.Descendants("ZoneGroupMember").First(x=>(string)x.Attribute("UUID")==room.Uuid);
            var current=member.Parent;
            var menu=new ContextMenu();
            foreach(var group in groups){
                var key=(string)group.Attribute("Coordinator");
                string names=string.Join("、",group.Elements("ZoneGroupMember").Where(x=>(string)x.Attribute("Invisible")!="1").Select(x=>(string)x.Attribute("ZoneName")));
                if(group==current)menu.Items.Add(new MenuItem{Header=names+"  ✓",IsEnabled=false});
                else Option(menu,"加入 "+names,async()=>{
                    if(Ask("同步播放？",room.Name+" 将切换到 "+names+" 的音源。"))await Run(()=>room.Set("x-rincon:"+key,""),"已请求加入。请选择主音箱控制播放。");
                });
            }
            if(current.Elements("ZoneGroupMember").Count()>1)
                Option(menu,"退出分组",async()=>{if(Ask("退出分组？",room.Name+" 将独立播放。"))await Run(()=>room.Call("BecomeCoordinatorOfStandaloneGroup"),"已请求退出分组");});
            if(menu.Items.Count==1)report.Text="当前只发现一个可播放房间。";
            Popup(menu,B("Groups"));
        }catch(Exception ex){report.Text="无法读取房间。"+ex.Message;}
    }
}
}
