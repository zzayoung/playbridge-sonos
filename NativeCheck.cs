using System;
using System.Net;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using PlayBridge;
class NativeCheck {
    static void Require(bool ok,string text){if(!ok)throw new Exception(text);}
    [STAThread] static int Main(){
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        var instance=Activator.CreateInstance(typeof(Program),true);
        var flags=BindingFlags.Instance|BindingFlags.NonPublic;
        var w=(Window)typeof(Program).GetField("window",flags).GetValue(instance);
        var s=new Speaker{Address=IPAddress.Loopback,Local=IPAddress.Loopback,Uuid="Mock",Name="书房",Model="Sonos Play:5"};
        var rooms=(ComboBox)w.FindName("Rooms");var outputs=(ComboBox)w.FindName("Sources");
        Action<string> click=id=>{
            var b=(Button)w.FindName(id);
            Require(b.IsEnabled,"disabled "+id);
            b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        };
        var result=1;
        app.Startup+=async(o,e)=>{
            try {
                outputs.Items.Add(new Output{Name="CABLE Input (VB-Audio Virtual Cable)",Rate=48000,Channels=2});outputs.SelectedIndex=0;
                rooms.Items.Add(s);rooms.SelectedIndex=0;
                var pc=typeof(Program).GetField("pcVolume",flags).GetValue(instance);
                int level=54,writes=0;bool muted=false;
                Func<int?,bool?,VolumeState> endpoint=(v,m)=>{
                    if(v.HasValue || m.HasValue)writes++;
                    level=v??level;muted=m??muted;
                    return new VolumeState{Value=level,Muted=muted};
                };
                pc.GetType().GetMethod("Bind").Invoke(pc,new object[]{endpoint});
                await Task.Delay(1450);
                Require(writes==0 && ((Slider)w.FindName("PCVolume")).Value==54,"initial Windows value");
                var rows=(ListBox)w.FindName("Rows");
                Require(rows.Items.Count==10,"queue load");
                var root=(FrameworkElement)w.Content;
                Action<string,int,int> snapshot=(name,width,height)=>{
                    root.Measure(new Size(width,height));root.Arrange(new Rect(0,0,width,height));root.UpdateLayout();
                    var bmp=new System.Windows.Media.Imaging.RenderTargetBitmap(width,height,96,96,System.Windows.Media.PixelFormats.Pbgra32);
                    bmp.Render(root);var png=new System.Windows.Media.Imaging.PngBitmapEncoder();
                    png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
                    using(var file=System.IO.File.Create(name+".png"))png.Save(file);
                };
                Require(((ScrollViewer)w.FindName("Chooser")).Visibility==Visibility.Visible,"home");
                snapshot("home",1120,740);
                foreach(string key in new[]{"Cast","Cloud","Line","Sonos"}){
                    click("Choose"+key);await Task.Delay(360);
                    Require(((FrameworkElement)w.FindName(key=="Cast"?"CastPage":"LibraryPage")).Visibility==Visibility.Visible,"page");
                    snapshot(key,1120,740);snapshot(key+"Small",955,540);
                    if(key!="Sonos")click("Home");
                }
                Require(writes==0 && rows.Items.Count==10,"mode switch");
                ((RadioButton)w.FindName("TabLists")).IsChecked=true;await Task.Delay(300);
                Require(rows.Items.Count==2,"playlists");click("Open");await Task.Delay(300);Require(rows.Items.Count==4,"playlist tracks");
                ((RadioButton)w.FindName("TabFav")).IsChecked=true;await Task.Delay(300);
                Require(rows.Items.Count==2 && ((Entry)rows.Items[1]).Shortcut,"favorite types");
                ((TextBox)w.FindName("Find")).Text="山间";click("SearchGo");await Task.Delay(450);
                Require(rows.Items.Count>=2,"cross-library search");
                ((RadioButton)w.FindName("TabQueue")).IsChecked=true;await Task.Delay(300);
                click("Shuffle");await Task.Delay(400);click("Repeat");await Task.Delay(400);click("Fade");await Task.Delay(400);
                Require((string)s.Call("GetTransportSettings").Element("PlayMode")=="SHUFFLE" && (bool)s.Call("GetCrossfadeMode").Element("CrossfadeMode"),"modes");
                var lib=new Library(s);
                Require(lib.Enqueue(lib.Read("FV:2")[0],true)==11,"next");
                lib.PlayAt(3);Require(NativeTrack.Read(s).Track=="3","play position");
                Console.WriteLine("PASS queue, playlist navigation, favorite types, search, modes, next and play");
                click("PCLouder");await Task.Delay(320);Require(level==55 && s.Volume==17,"isolated Windows volume");
                click("PCMute");await Task.Delay(240);Require(muted && !s.Muted,"isolated Windows mute");
                click("PCMute");await Task.Delay(240);Require(!muted,"unmute");
                ((Slider)w.FindName("PCVolume")).Value=43;await Task.Delay(310);Require(level==43,"slider");
                click("PCQuieter");await Task.Delay(310);Require(level==42,"minus");
                Console.WriteLine("PASS independent Windows volume, slider and mute");
                Require(((TextBlock)w.FindName("Song")).Text.Contains("山间电台"),"title");
                click("Toggle");await Task.Delay(320);Require(s.State=="PAUSED_PLAYBACK","pause");
                click("Toggle");await Task.Delay(320);Require(s.State=="PLAYING","play");
                click("Next");await Task.Delay(320);Require(NativeTrack.Read(s).Track=="4","next");
                click("Prev");await Task.Delay(320);Require(NativeTrack.Read(s).Track=="3","prev");
                ((Slider)w.FindName("Seek")).Value=73;await Task.Delay(550);Require(NativeTrack.Read(s).Seconds==73,"seek");
                click("Halt");await Task.Delay(320);Require(s.State=="STOPPED","stop");
                click("Toggle");await Task.Delay(320);Require(s.State=="PLAYING","resume");
                Console.WriteLine("PASS play, pause, stop, previous, next, seek");
                const string owned="http://127.0.0.1:51965/playbridge/mock.flac";
                var old=new Previous(s);old.TakeOver(owned);
                Require(old.Track.State=="PAUSED_PLAYBACK" && old.Track.Seconds==74,"position after pause");
                old.Restore(owned);Require(s.State=="PLAYING" && NativeTrack.Read(s).Seconds==74,"auto resume");
                old=new Previous(s);old.TakeOver(owned);old.Restore(owned,false);
                Require(s.State!="PLAYING" && NativeTrack.Read(s).Seconds==75,"resume off");
                s.Play();s.Call("Pause");old=new Previous(s);old.TakeOver(owned);old.Restore(owned);
                Require(s.State!="PLAYING" && NativeTrack.Read(s).Seconds==76,"already paused");
                s.Play();old=new Previous(s);
                bool failed=false;
                try {old.TakeOver("fail:before");}catch(Exception){failed=true;}
                old.Restore("fail:before");Require(failed && s.State=="PLAYING","failure before switch");
                old=new Previous(s);failed=false;
                try {old.TakeOver("fail:after");}catch(Exception){failed=true;}
                old.Restore("fail:after");Require(failed && s.Uri.StartsWith("x-rincon-queue:") && s.State=="PLAYING","failure after switch");
                old=new Previous(s);old.TakeOver(owned);
                s.Set("other:source","");s.Play();old.Restore(owned);
                Require(s.Uri=="other:source","changed from phone");
                Console.WriteLine("PASS pause before switch, auto-resume, opt-out, paused source, both rollback paths and external source");
                result=0;
            }catch(Exception ex){Console.WriteLine(ex);}
            finally{app.Shutdown();}
        };
        app.Run();return result;
    }
}
