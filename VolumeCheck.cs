using System;
using System.Reflection;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Net;
using System.Windows.Threading;
using PlayBridge;
class VolumeCheck {
    [STAThread] static int Main(){
        var app=new Application();app.ShutdownMode=ShutdownMode.OnExplicitShutdown;
        int exit=1;
        var instance=Activator.CreateInstance(typeof(Program),true);
        var win=(Window)typeof(Program).GetField("window",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(instance);
        var plus=(Button)win.FindName("Louder");var minus=(Button)win.FindName("Quieter");
        var mute=(Button)win.FindName("Mute");var label=(TextBlock)win.FindName("VolumeText");var bar=(Slider)win.FindName("Volume");
        var rooms=(ComboBox)win.FindName("Rooms");var sources=(ComboBox)win.FindName("Sources");
        var speaker=new Speaker{Address=IPAddress.Loopback,Local=IPAddress.Loopback,Name="模拟客厅",Model="Sonos Play:5"};
        var audio=new Output{Name="测试声卡",Rate=48000,Channels=2,Level=0.3f};
        Action<Button> click=btn=>btn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Action<int,bool> check=(volume,muted)=>{
            if(bar.Value!=volume || label.Text!=volume.ToString() || !mute.IsEnabled ||
                (string)mute.Content!=(muted?"取消静音":"静音") || speaker.Volume!=volume || speaker.Muted!=muted)
                throw new Exception("volume readback failed: "+label.Text+" "+bar.Value+" "+mute.Content);
            Console.WriteLine("volume "+volume+" mute "+muted+" verified");
        };
        app.Startup+=async(a,b)=>{
            try{
                rooms.Items.Add(speaker);rooms.SelectedIndex=0;
                sources.Items.Add(audio);sources.SelectedIndex=0;
                await Task.Delay(1350);
                check(11,false);
                var root=(FrameworkElement)win.Content;
                root.Measure(new Size(1120,770));
                root.Arrange(new Rect(new Point(0,0),root.DesiredSize));
                root.UpdateLayout();
                var bitmap=new RenderTargetBitmap((int)root.ActualWidth,(int)root.ActualHeight,96,96,PixelFormats.Pbgra32);
                bitmap.Render(root);var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bitmap));
                using(var f=File.Create("controls.png"))enc.Save(f);
                click(plus);await Task.Delay(380);check(12,false);
                click(minus);await Task.Delay(380);check(11,false);
                bar.Value=15;bar.Value=18;bar.Value=19;await Task.Delay(480);check(19,false);
                click(mute);await Task.Delay(350);check(19,true);
                click(mute);await Task.Delay(350);check(19,false);
                speaker.Volume=26;speaker.Muted=true;await Task.Delay(2700);check(26,true);
                bar.Value=0;await Task.Delay(350);check(0,true);
                bar.Value=100;await Task.Delay(350);check(100,true);
                exit=0;
            }catch(Exception ex){Console.WriteLine(ex);}
            finally{app.Shutdown();}
        };
        app.Run();return exit;
    }
}
