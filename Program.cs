using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using System.IO;
using System.Net;
using System.Reflection;
using System.Diagnostics;

[assembly: AssemblyTitle("PlayBridge")]
[assembly: AssemblyProduct("PlayBridge")]
[assembly: AssemblyDescription("Wi-Fi audio and playback control for Sonos")]
[assembly: AssemblyVersion("1.1.0.0")]
[assembly: AssemblyFileVersion("1.1.0.0")]
[assembly: AssemblyInformationalVersion("1.1.0")]

namespace PlayBridge {
sealed partial class Program {
    static Program active;
    readonly Window window;
    readonly Button start,test,refresh,firewall;
    readonly ComboBox rooms,sources;
    readonly RadioButton flac,wav;
    readonly CheckBox fast;
    readonly TextBlock info,hint,stats,state;
    readonly Border bar,level;
    readonly DockPanel manual;
    readonly VolumeControl pcVolume;
    readonly Slider seek;
    readonly TextBlock elapsed;
    readonly Button toggle;
    readonly System.Windows.Controls.Primitives.UniformGrid songButtons;
    readonly CheckBox resume;
    readonly DispatcherTimer songTimer=new DispatcherTimer(){Interval=TimeSpan.FromMilliseconds(1600)};
    readonly DispatcherTimer seeking=new DispatcherTimer(){Interval=TimeSpan.FromMilliseconds(250)};
    bool occupied,updatingSeek,readingSong;
    int songRequest;
    NativeTrack song;
    readonly DispatcherTimer meter=new DispatcherTimer(){Interval=TimeSpan.FromMilliseconds(90)};
    Relay relay; Previous previous;
    bool busy,exit,soundCheck;
    string warning="";
    int nextCheck;
    bool polling;
    Speaker Target {get{return (Speaker)rooms.SelectedItem;}}
    Output Device {get{return (Output)sources.SelectedItem;}}
    bool Flac {get{return flac.IsChecked==true;}}
    T Element<T>(string id) where T:FrameworkElement {return (T)window.FindName(id);}

    [STAThread] public static int Main(string[] args) {
#if BENCH
        if(args.Length>=3 && args[0]=="--bench")return Checks.Run(args);
#endif
        if(args.Length>=2 && args[0]=="--test")return Checks.Run(args);
        if(args.Length==2 && args[0]=="--grant"){
            try {return Firewall.Grant(Speaker.Probe(IPAddress.Parse(args[1])).Address)?0:1;}
            catch(Exception){return 2;}
        }
        var app=new Application();
        try {
            var gui=active=new Program();
#if PREVIEW
            return app.Run(gui.window);
#else
            bool first;
            using(var show=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\PlayBridge.ModePlayer",out first)){
                if(!first){show.Set();return 0;}
                var listener=ThreadPool.RegisterWaitForSingleObject(show,(s,t)=>active.window.Dispatcher.BeginInvoke(new Action(active.ShowWindow)),null,-1,false);
                try {gui.Tray();return app.Run(gui.window);}
                finally {listener.Unregister(null);}
            }
#endif
        } catch(Exception e) {
#if PREVIEW
            File.WriteAllText("preview-error.txt",e.ToString());
#else
            MessageBox.Show(e.GetBaseException().Message,"PlayBridge");
#endif
            return 1;
        }
    }

    Program(){
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml"))
            window=Lang.Layout(stream);
        var language=Element<ComboBox>("Language");
        language.ItemsSource=Lang.Names;language.SelectedIndex=Lang.Index;
        language.SelectionChanged+=(sender,ev)=>{
            if(language.SelectedIndex==Lang.Index)return;
            try{Lang.Choose(language.SelectedIndex);}
            catch(Exception ex){MessageBox.Show(window,ex.Message,"PlayBridge");language.SelectedIndex=Lang.Index;return;}
            var next=new Program();
            active=next;
            if(trayIcon!=null)next.Tray();
            Application.Current.MainWindow=next.window;
            next.window.Show();exit=true;window.Close();
        };
        start=Element<Button>("Start"); test=Element<Button>("Test");
        refresh=Element<Button>("Refresh"); firewall=Element<Button>("Firewall");
        rooms=Element<ComboBox>("Rooms"); sources=Element<ComboBox>("Sources");
        flac=Element<RadioButton>("Flac"); wav=Element<RadioButton>("Wav");
        fast=Element<CheckBox>("Fast");
        info=Element<TextBlock>("Info"); hint=Element<TextBlock>("Hint");
        stats=Element<TextBlock>("Stats"); state=Element<TextBlock>("State");
        manual=Element<DockPanel>("Manual");
        window.MaxHeight=SystemParameters.WorkArea.Height-10;
        window.MaxWidth=SystemParameters.WorkArea.Width;
        var roomVolume=new VolumeControl(this,"");
        pcVolume=new VolumeControl(this,"PC");
        seek=Element<Slider>("Seek"); elapsed=Element<TextBlock>("Elapsed");
        toggle=Element<Button>("Toggle");resume=Element<CheckBox>("Resume");
        songButtons=Element<System.Windows.Controls.Primitives.UniformGrid>("SongButtons");
        Element<Button>("Prev").Click+=async(a,b)=>await ReadSong("Previous");
        Element<Button>("Next").Click+=async(a,b)=>await ReadSong("Next");
        Element<Button>("Halt").Click+=async(a,b)=>await ReadSong("Stop");
        toggle.Click+=async(a,b)=>await ReadSong(song.State=="PLAYING"?"Pause":"Play");
        songTimer.Tick+=async(a,b)=>await ReadSong();
        seek.ValueChanged+=(a,b)=>{
            if(updatingSeek || !seek.IsEnabled)return;
            elapsed.Text=NativeTrack.Clock((int)b.NewValue);
            seeking.Stop();seeking.Start();
        };
        seeking.Tick+=async(a,b)=>{
            if(seek.IsMouseCaptureWithin)return;
            seeking.Stop();
            if(seek.IsEnabled)await ReadSong("Seek");
        };
        InitPlayer();InitPages();ShowSong(null);
        level=Element<Border>("Level"); bar=Element<Border>("Bar");
        Element<Button>("Settings").Click+=(a,b)=>Process.Start(new ProcessStartInfo("ms-settings:sound"){UseShellExecute=true});
        refresh.Click+=async(a,b)=>await Scan();
        Element<Button>("Add").Click+=async(a,b)=>await Scan(Element<TextBox>("Address").Text.Trim());
        sources.SelectionChanged+=(a,b)=>{
            if(Device==null || Device.Id==null)pcVolume.Bind(null);else pcVolume.Bind(Device.Adjust);
            Describe();
        };
        flac.Checked+=(a,b)=>Describe(); wav.Checked+=(a,b)=>Describe();
        try{if(File.Exists(lastRoomFile))preferredRoom=File.ReadAllText(lastRoomFile);}catch(IOException){}catch(UnauthorizedAccessException){}
        rooms.SelectionChanged+=async(a,b)=>{
            ResetLibrary();
            seeking.Stop();ShowSong(null);songRequest++;readingSong=false;
            if(Target==null)roomVolume.Bind(null);else roomVolume.Bind(Target.Adjust);
            occupied=Target!=null && PortInUse();
            if(Target!=null && Target.Uuid!=null && Target.Uuid.StartsWith("RINCON_") && Target.Uuid!=preferredRoom){
                preferredRoom=Target.Uuid;
                try{
                    Directory.CreateDirectory(Path.GetDirectoryName(lastRoomFile));
                    File.WriteAllText(lastRoomFile,preferredRoom);
                }catch(IOException){}catch(UnauthorizedAccessException){}
            }
            if(!busy && Target!=null){
                var room=Target; Lock(true);
                warning=await Task.Run(()=>Firewall.Status(room.Address));
                Lock(false);Describe();await Task.WhenAll(ReadSong(),LoadPage());
            }
        };
        start.Click+=async(a,b)=>{if(relay!=null)await End("");else await Begin(false);};
        test.Click+=async(a,b)=>await Begin(true);
        firewall.Click+=async(a,b)=>await Authorize();
        meter.Tick+=async(a,b)=>await Update();
        window.Closing+=async(a,b)=>{
            if(trayIcon!=null && !exit){b.Cancel=true;window.Hide();return;}
            if(busy || relay!=null) {
                b.Cancel=true;exit=true;
                if(!busy)await End("");
            }
        };
        window.Closed+=(a,b)=>{songTimer.Stop();seeking.Stop();};
        window.Loaded+=async(a,b)=>{
            if(libraryTimer.IsEnabled || busy || relay!=null)return;
            await Scan();songTimer.Start();libraryTimer.Start();
#if PREVIEW
            window.UpdateLayout();
            var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap((int)window.ActualWidth,(int)window.ActualHeight,96,96,PixelFormats.Pbgra32);
            bitmap.Render((Visual)window.Content);
            var enc=new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
            using(var f=File.Create("preview.png"))enc.Save(f);
            window.Close();
#endif
        };
    }

// Same UI and write coalescing for the PC endpoint and for the Sonos room.
    sealed class VolumeControl {
        readonly Grid row;
        readonly Slider slider;
        readonly TextBlock text;
        readonly Button mute;
        readonly DispatcherTimer timer=new DispatcherTimer();
        readonly Program owner;
        Func<int?,bool?,VolumeState> change;
        bool refreshing,running,muted;
        int? desired;
        bool? desiredMute;
        public VolumeControl(Program parent,string prefix) {
            owner=parent;
            row=parent.Element<Grid>(prefix+"VolumeRow");
            slider=parent.Element<Slider>(prefix+"Volume");
            text=parent.Element<TextBlock>(prefix+"VolumeText");
            mute=parent.Element<Button>(prefix+"Mute");
            parent.Element<Button>(prefix+"Quieter").Click+=(a,b)=>slider.Value-=1;
            parent.Element<Button>(prefix+"Louder").Click+=(a,b)=>slider.Value+=1;
            slider.ValueChanged+=(a,b)=>{
                if(refreshing)return;
                desired=(int)b.NewValue; text.Text=desired.ToString();
                Schedule(130);
            };
            mute.Click+=(a,b)=>{desiredMute=!muted;mute.IsEnabled=false;Schedule(1);};
            timer.Tick+=async(a,b)=>await Sync();
            parent.window.Closed+=(a,b)=>Bind(null);
        }
        public void Bind(Func<int?,bool?,VolumeState> handler) {
            timer.Stop();change=handler;desired=null;desiredMute=null;
            row.IsEnabled=false;text.Text="—";mute.Content=Lang.T("静音");
            if(change!=null)Schedule(10);
        }
        void Schedule(int ms) {
            timer.Stop();timer.Interval=TimeSpan.FromMilliseconds(ms);timer.Start();
        }
        async Task Sync() {
            timer.Stop();
            var request=change;
            if(request==null || running)return;
            running=true;
            int? v=desired;bool? m=desiredMute;
            desired=null;desiredMute=null;
            try {
                var result=await Task.Run(()=>request(v,m));
                if(request!=change)return;
                if(!desired.HasValue){
                    refreshing=true;slider.Value=result.Value;refreshing=false;
                    text.Text=result.Value.ToString();
                }
                muted=result.Muted;
                mute.Content=muted?Lang.T("取消静音"):Lang.T("静音");
                mute.IsEnabled=!desiredMute.HasValue;
                row.IsEnabled=true;row.ToolTip=null;
            } catch(Exception ex) {
                if(request==change){
                    text.Text="—";row.IsEnabled=false;row.ToolTip=ex.Message;
                    if(v.HasValue || m.HasValue)owner.info.Text=Lang.T("调节音量失败。")+ex.Message;
                }
            } finally {
                running=false;
                if(change!=null)Schedule((request!=change || desired.HasValue || desiredMute.HasValue)?100:1900);
            }
        }
    }

    void ShowSong(NativeTrack track) {
        song=track;Status();
        UpdatePlayer(track);
        bool taken=relay!=null;
        bool enabled=track!=null && !taken && !busy && !occupied && !track.IsBridge;
        songButtons.IsEnabled=enabled;
        seek.IsEnabled=enabled && track.CanSeek;
        Element<Grid>("SeekRow").Visibility=track!=null && track.Duration>0?Visibility.Visible:Visibility.Collapsed;
        var label=Element<TextBlock>("Song");
        var status=Element<TextBlock>("SongState");
        if(track==null){
            label.Text=Lang.T("Sonos 原音源");label.ToolTip=null;status.Text="";return;
        }
        label.Text=track.Resource.StartsWith("x-rincon-stream:")?Lang.T("线路输入"):track.Title;
        label.ToolTip=label.Text;
        status.Text=taken?(previous!=null && previous.StoppedInstead?Lang.T("原音源已停止"):previous!=null && previous.WasPlaying?Lang.T("原音源已暂停"):Lang.T("原音源未播放")):
            track.IsBridge?Lang.T("电脑投送"):track.State=="PLAYING"?Lang.T("Sonos 正在播放"):track.State=="PAUSED_PLAYBACK"?Lang.T("已暂停"):track.State=="TRANSITIONING"?Lang.T("切换中"):Lang.T("未播放");
        toggle.Content=track.State=="PLAYING" && !taken?Lang.T("暂停"):Lang.T("播放");
        toggle.IsEnabled=track.Can(track.State=="PLAYING"?"Pause":"Play");
        Element<Button>("Prev").IsEnabled=track.Can("Previous");
        Element<Button>("Next").IsEnabled=track.Can("Next");
        Element<Button>("Halt").IsEnabled=track.Can("Stop");
        if(!seeking.IsEnabled && !seek.IsMouseCaptureWithin){
            updatingSeek=true;
            seek.Maximum=Math.Max(1,track.Duration);seek.Value=track.Seconds;
            elapsed.Text=NativeTrack.Clock(track.Seconds);
            Element<TextBlock>("Duration").Text=NativeTrack.Clock(track.Duration);
            updatingSeek=false;
        }
    }

    async Task ReadSong(string command=null) {
        if(busy || relay!=null || Target==null)return;
        if(occupied){
            if(PortInUse()){Status();return;}
            occupied=false;Lock(false);Describe();report.Text="";
        }
        if(readingSong && command==null)return;
        var room=Target;
        int revision=++songRequest;
        int second=(int)seek.Value;
        if(command!=null){
            seeking.Stop();Lock(true);songButtons.IsEnabled=false;seek.IsEnabled=false;
        }
        readingSong=true;
        try {
            var next=await Task.Run(()=>{
                if(command=="Seek")room.Call("Seek","Unit","REL_TIME","Target",TimeSpan.FromSeconds(second).ToString(@"h\:mm\:ss"));
                else if(command=="Play")room.Play();
                else if(command!=null)room.Call(command);
                return NativeTrack.Read(room);
            });
            if(revision==songRequest && room==Target && relay==null) {
                if(command!=null){Lock(false);info.Text=Lang.T("可独立控制 Sonos，也可投送电脑音频。");}
                if(!busy)ShowSong(next);
            }
        } catch(Exception ex){
            if(room==Target && revision==songRequest && relay==null){
                if(command!=null)report.Text=Lang.T("操作失败。")+ex.Message;
                else {Element<TextBlock>("SongState").Text=Lang.T("正在重试");state.Text=Lang.T("连接重试中");stats.Text=Lang.T("暂时无法读取音箱");}
            }
        } finally {
            if(revision==songRequest)readingSong=false;
            if(command!=null && busy && relay==null){Lock(false);ShowSong(song);}
        }
    }

    bool PortInUse(){
        return System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners()
            .Any(ep=>ep.Port==Relay.Port && ep.Address.Equals(Target.Local));
    }

    void Lock(bool value){
        busy=value;
        bool idle=!busy && relay==null;
        songButtons.IsEnabled=idle && !occupied && song!=null && !song.IsBridge;
        seek.IsEnabled=songButtons.IsEnabled && song.CanSeek;
        if(!idle)seeking.Stop();
        refresh.IsEnabled=manual.IsEnabled=rooms.IsEnabled=sources.IsEnabled=wav.IsEnabled=flac.IsEnabled=idle;
        fast.IsEnabled=idle && Target!=null && Target.Model=="Sonos Play:5";
        firewall.IsEnabled=test.IsEnabled=idle && Target!=null && !occupied;
        start.IsEnabled=!busy && (relay!=null || (!occupied && Target!=null && Device!=null));
        start.Content=relay==null?Lang.T("开始投送"):Lang.T("停止投送");
        EnablePlayer();Status();
        if(!busy && exit)window.Dispatcher.BeginInvoke(new Action(()=>window.Close()));
    }
    string view="Home";
    readonly string lastRoomFile=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"PlayBridge","room.txt");
    string preferredRoom="";
    int lastSample;
    long lastBytes;
    void InitPages(){
        B("Home").Click+=(s,e)=>ShowPage("Home");
        B("StopCast").Click+=async(s,e)=>{if(relay!=null && !busy)await End("");};
        foreach(string id in new[]{"Cast","Sonos","Cloud","Line"}){
            string key=id;
            B("Choose"+key).Click+=(s,e)=>ShowPage(key);
            Element<RadioButton>("Go"+key).Click+=(s,e)=>ShowPage(key);
        }
    }
    void ShowPage(string key){
        view=key;
        Element<ScrollViewer>("Chooser").Visibility=key=="Home"?Visibility.Visible:Visibility.Collapsed;
        Element<StackPanel>("Navigation").Visibility=key!="Home"?Visibility.Visible:Visibility.Collapsed;
        Element<ScrollViewer>("CastPage").Visibility=key=="Cast"?Visibility.Visible:Visibility.Collapsed;
        bool hasLibrary=key=="Sonos" || key=="Cloud" || key=="Line";
        Element<Grid>("LibraryPage").Visibility=hasLibrary?Visibility.Visible:Visibility.Collapsed;
        Element<StackPanel>("Sections").Visibility=key=="Sonos"?Visibility.Visible:Visibility.Collapsed;
        Element<TextBlock>("LineHelp").Visibility=key=="Line"?Visibility.Visible:Visibility.Collapsed;
        if(key!="Home")Element<RadioButton>("Go"+key).IsChecked=true;
        if(hasLibrary){
            if(key=="Cloud" || key=="Line")Element<RadioButton>("Tab"+key).IsChecked=true;
            else if(Online || Element<RadioButton>("TabLine").IsChecked==true)Element<RadioButton>("TabQueue").IsChecked=true;
        }
        Status();
    }
    void Status(){
        Element<Border>("Bar").Visibility=relay==null?Visibility.Collapsed:Visibility.Visible;
        B("StopCast").Visibility=relay!=null && view!="Cast"?Visibility.Visible:Visibility.Collapsed;
        B("StopCast").IsEnabled=!busy;
        Element<ComboBox>("Language").IsEnabled=relay==null && !linking && !busy;
        Element<TextBlock>("Route").Text=occupied?Lang.T("原窗口正在投送，停止后可在此接管"):
            Target==null?Lang.T("请连接同一局域网中的 Sonos"):relay!=null?(soundCheck?Lang.T("测试音"):Device.Name)+"   →   "+Target.Name:
            song==null?"":song.IsBridge?Lang.T("另一台设备正在投送"):song.Resource.StartsWith("x-rincon-stream:")?Lang.T("线路输入"):song.Artist??"";
        if(relay!=null)return;
        Element<TextBlock>("Rate").Text=Lang.T("发送  —");
        if(!busy && Target!=null) state.Text=occupied?Lang.T("其他窗口投送"):Lang.T("已连接");
        stats.Text=occupied?Lang.T("请在原窗口查看发送速率"):Target==null?Lang.T("等待音箱连接"):
            song==null?Lang.T("已连接至 ")+Target.Name:song.IsBridge?Lang.T("远端投送"):song.State=="PLAYING"?Lang.T("正在播放  ·  ")+song.Title:
            song.State=="PAUSED_PLAYBACK"?Lang.T("已暂停  ·  ")+song.Title:Lang.T("暂未播放");
    }
    void Describe(){
        Status();
        info.Text=occupied?Lang.T("请先在原窗口停止投送。"):warning??Lang.T("已允许音箱接收本机音频。");
        if(Device==null){hint.Text=Lang.T("请先在 Windows 启用输出设备，然后重新搜索。");return;}
        bool cable=Device.Name.StartsWith("CABLE Input");
        hint.Text=cable?Lang.T("将播放器也设为 CABLE Input，即可只听 Sonos。"):Lang.T("选择播放器正在使用的输出。本机也会出声。");
        Element<TextBlock>("Format").Text=(Device.Rate/1000.0).ToString("0.#")+" kHz  ·  "+(Flac?"FLAC 24 bit":"WAV 16 bit")+Lang.T("  ·  立体声");
    }
    async Task Scan(string manualIp=null) {
        Lock(true); state.Text=Lang.T("正在查找音箱");
        warning=Lang.T("正在搜索同一局域网中的 Sonos…");info.Text=warning;
        try {
            string last=Device!=null?Device.Id:null;
            var outputs=await Task.Run(()=>Output.List());
            sources.ItemsSource=outputs;
            sources.SelectedItem=outputs.FirstOrDefault(x=>x.Id==last)??outputs.FirstOrDefault();
            var list=await Task.Run(()=>{
                if(manualIp==null)return Speaker.Discover();
                IPAddress ip;
                if(!IPAddress.TryParse(manualIp,out ip))throw new Exception(Lang.T("请填写正确的 IP 地址。"));
                return new System.Collections.Generic.List<Speaker>{Speaker.Probe(ip)};
            });
            rooms.ItemsSource=list;
            rooms.SelectedItem=list.FirstOrDefault(x=>x.Uuid==preferredRoom)??list.FirstOrDefault(x=>x.Model!=null && x.Model.Contains("Play:5"))??list.FirstOrDefault();
            if(Target==null)throw new Exception(Lang.T("没找到音箱。请确认在同一个路由器下，或输入 Sonos 的 IP。"));
            manual.Visibility=Visibility.Collapsed;
            var ipAddress=Target.Address;
            rooms.ToolTip=ipAddress.ToString();
            warning=await Task.Run(()=>Firewall.Status(ipAddress));
            state.Text=Lang.T("已找到音箱");
        } catch(Exception ex){
            state.Text=Lang.T("请检查连接");warning=info.Text=ex.Message;manual.Visibility=Visibility.Visible;
        }finally{Lock(false);Describe();}
        await Task.WhenAll(ReadSong(),LoadPage());
    }
    async Task<bool> Authorize(){
        var ip=Target.Address;
        if(MessageBox.Show(window,Lang.T("仅允许 ")+Target.Name+"（"+ip+Lang.T("）访问此程序的 TCP 端口 ")+Relay.Port+Lang.T("。将更新本程序的 Windows 防火墙入站规则，随后需要管理员确认。"),Lang.T("允许音箱连接"),MessageBoxButton.OKCancel,MessageBoxImage.Information)!=MessageBoxResult.OK)return false;
        Lock(true);info.Text=Lang.T("正在等待 Windows 管理员确认…");
        try{
            var done=await Task.Run(()=>Firewall.Grant(ip));
            warning=await Task.Run(()=>Firewall.Status(ip));
            if(!done || warning!=null){info.Text=warning??Lang.T("Windows 未能保存授权，请检查防火墙。");return false;}
            Describe(); return true;
        }catch(Exception ex){info.Text=Lang.T("授权没有完成。")+ex.Message;return false;}
        finally{Lock(false);}
    }
    async Task Begin(bool check) {
        if(warning!=null && !(await Authorize()))return;
        if(exit)return;
        var room=Target; var source=check?null:Device; bool lossless=Flac;
        songRequest++;readingSong=false;
        Lock(true); soundCheck=check; state.Text=Lang.T("正在连接");
        info.Text=check?Lang.T("测试音发出时上方亮条会闪动两次，听到声音的时间差就是大致延迟。"):Lang.T("正在等待音箱接收音频…");
        string failure=null;
        try {
            lastSample=0;lastBytes=0;relay=new Relay(room,source,lossless);Status();
            if(room.Model=="Sonos Play:5" && fast.IsChecked==true){
                if(lossless)relay.DrainMs=395;
                else relay.PrebufferMs=0;
            }
            if(check)relay.TestPulse=on=>window.Dispatcher.BeginInvoke(new Action(()=>{
                if(soundCheck && relay!=null)level.Width=on?bar.ActualWidth:0;
            }));
            await Task.Run(()=>{
                relay.Start();
                previous=new Previous(room);
                relay.Switch(previous);
                var timer=Stopwatch.StartNew();
                while(timer.ElapsedMilliseconds<6300) {
                    if(relay.Error!=null)throw new Exception(relay.Error);
                    if(relay.Sent>120 && relay.Now-relay.LastWrite<150 && room.State=="PLAYING"){
                        var pos=room.Call("GetPositionInfo");
                        TimeSpan elapsed;
                        if(TimeSpan.TryParse((string)pos.Element("RelTime"),out elapsed) && elapsed.TotalSeconds>=1)return;
                    }
                    Thread.Sleep(90);
                }
                throw new Exception(relay.Sent==0?Lang.T("音箱未回连。请检查连接授权和局域网。"):Lang.T("音箱未持续播放，请切换格式重试。"));
            });
            ShowSong(previous.Track);
            nextCheck=relay.Now+1800;state.Text=check?Lang.T("正在试听"):Lang.T("正在投送");
            if(!check)info.Text=Lang.T("投送中可分别调节 Windows 和 Sonos 音量。");
            report.Text=Lang.T("投送中可浏览曲库。停止投送后可切换音源。");
            Lock(false);meter.Start();
        }catch(Exception ex){failure=ex.Message;}
        if(failure!=null)await End(failure);
    }
    async Task Update(){
        var current=relay;
        if(current==null || busy)return;
        int now=current.Now;
        if(now-lastSample>=1000){
            long count=Interlocked.Read(ref current.BytesWritten);
            Element<TextBlock>("Rate").Text=Lang.T("发送  ")+((count-lastBytes)*0.008/(now-lastSample)).ToString("0.00")+" Mbps";
            lastSample=now;lastBytes=count;
        }
        double db=20*Math.Log10(Math.Max(0.0001,current.Peak));
        if(!soundCheck)info.Text=db< -75?Lang.T("音源目前没有信号。请检查播放器与上方电脑音源是否一致。"):Lang.T("音箱正在接收电脑音频。");
        if(!soundCheck)level.Width=Math.Max(0,Math.Min(1,(60+db)/60))*bar.ActualWidth;
        stats.Text=(Flac?"FLAC 24 bit":"WAV 16 bit")+"   ·   "+(soundCheck?Lang.T("测试音"):((Device.Rate/1000.0).ToString("0.#")+" kHz"))+
            Lang.T("   ·   待发 ")+current.Buffered+Lang.T(" ms   ·   丢块 ")+current.Dropped+"   ·   "+TimeSpan.FromMilliseconds(current.Now).ToString(@"hh\:mm\:ss");
        if(soundCheck && current.Now-current.FirstWrite>=6550){await End(Lang.T("试听结束。"));return;}
        if(current.Error!=null || current.Now-current.LastWrite>3500){await End(current.Error??Lang.T("音箱已断开。"));return;}
        if(!polling && current.Now>=nextCheck) {
            polling=true;
            var s=Target;
            try {
                var stateNow=await Task.Run(()=>s.Uri==current.Url?s.State:"CHANGED");
                if(current==relay && !busy){
                    if(stateNow=="CHANGED")await End("");
                    else if(stateNow=="STOPPED" || stateNow=="PAUSED_PLAYBACK")await End(Lang.T("音箱已停止播放。"),false);
                }
            }catch(Exception){ /* A single status timeout need not interrupt the audio transport. */ }
            finally {nextCheck=current.Now+2500;polling=false;}
        }
    }
    async Task End(string reason,bool allowResume=true) {
        meter.Stop();Lock(true);state.Text=Lang.T("正在断开");
        var session=relay;relay=null;
        bool play=allowResume && resume.IsChecked==true;
        try {
            string result=await Task.Run(()=>{
                try{return previous==null?"":previous.Restore(session.Url,play);}
                finally {if(session!=null)session.Dispose();}
            });
            Describe();info.Text=reason+result;
        } catch(Exception ex){info.Text=reason+Lang.T("请在 Sonos 检查原播放。")+ex.Message;}
        finally{
            previous=null;state.Text=Lang.T("已停止");level.Width=0;ShowSong(null);Lock(false);
        }
        if(!exit)await Task.WhenAll(ReadSong(),LoadPage());
    }
}
}
