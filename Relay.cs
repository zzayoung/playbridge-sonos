using System;
using System.Net;
using System.Net.Sockets;
using System.IO;
using System.Text;
using System.Threading;
using System.Diagnostics;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace PlayBridge {
sealed class Relay : IDisposable {
    public const int Port=51965;
    readonly Speaker target;
    readonly WireAudio wire;
    readonly Output source;
    readonly TcpListener server;
    readonly ManualResetEvent stop=new ManualResetEvent(false);
    // The Sonos reader may open a second GET to inspect tags while playback starts.
    // Each connection needs its own read cursor until the speaker closes the probe.
    readonly Dictionary<TcpClient,Queue<float[]>> readers=new Dictionary<TcpClient,Queue<float[]>>();
    volatile bool clockReady;
    readonly string path;
    readonly Stopwatch clock=Stopwatch.StartNew();
    public readonly string Url;
    public long BytesWritten;
    public volatile int Sent,Dropped,Connections,LastWrite,FirstWrite=-1;
    public volatile float Peak;
    public volatile string Error;
    public Action<bool> TestPulse;
    public Action<int,int> Marker;
    public int DrainMs;
    public int PrebufferMs;
    public bool Quiet;
#if BENCH
    public bool SilenceCapture;
#endif
    public Action<string> Trace;
    public int Now {get{return (int)clock.ElapsedMilliseconds;}}
    public int Buffered {get{lock(readers){int max=0;foreach(var q in readers.Values)if(q!=null)max=Math.Max(max,q.Count);return max*10;}}}
    Thread audio,listener;
    public Relay(Speaker speaker,Output device,bool flac) {
        target=speaker; source=device;
        wire=new WireAudio(device==null?48000:device.Rate,flac);
        if(speaker.Model=="Sonos Play:5"){
            if(flac)DrainMs=360;
            else PrebufferMs=200;
        }
        path="/playbridge/"+Guid.NewGuid().ToString("N")+(flac?".flac":".wav");
        Url="http://"+target.Local+":"+Port+path;
        server=new TcpListener(target.Local,Port);
    }
    public void Start() {
        server.Start();
        if(source!=null) {
            audio=new Thread(delegate(){
                try {
                    source.Capture(stop,(samples,stamp)=>{
#if BENCH
                        if(SilenceCapture)Array.Clear(samples,0,samples.Length);
#endif
                        float max=0;
                        foreach(float v in samples)max=Math.Max(max,Math.Abs(v));
                        Peak=Math.Max(Peak*0.91f,max);
                        clockReady=true;
                        lock(readers) {
                            foreach(var q in readers.Values){
                                if(q==null)continue;
                                if(q.Count>=(PrebufferMs>0?24:8)) {q.Dequeue(); Dropped++;}
                                q.Enqueue(samples);
                            }
                            Monitor.PulseAll(readers);
                        }
                    },false);
                }catch(Exception ex){Error=ex.Message;}
            }){IsBackground=true,Priority=ThreadPriority.AboveNormal};
            audio.Start();
            var wait=Stopwatch.StartNew();
            while(!clockReady && Error==null && wait.ElapsedMilliseconds<1800) Thread.Sleep(10);
            if(!clockReady)throw new Exception(Error??Lang.T("此输出设备未提供音频时钟，请选择其他输出。"));
        }
        listener=new Thread(Listen){IsBackground=true}; listener.Start();
    }
    void Listen() {
        while(!stop.WaitOne(0)) {
            try {
                var client=server.AcceptTcpClient();
                if(!((IPEndPoint)client.Client.RemoteEndPoint).Address.Equals(target.Address)){client.Close();continue;}
                ThreadPool.QueueUserWorkItem(_=>Serve(client));
            } catch(Exception ex){if(!stop.WaitOne(0))Error=ex.Message;break;}
        }
    }
    void Serve(TcpClient c) {
        using(c) try {
            c.NoDelay=true; c.SendTimeout=2000; c.ReceiveTimeout=2000;
            c.SendBufferSize=PrebufferMs>0?65536:16384;
            using(var net=c.GetStream()) {
                string line,range="";
                using(var reader=new StreamReader(net,Encoding.ASCII,false,1024,true)){
                    line=reader.ReadLine();
                    string field;
                    while(!string.IsNullOrEmpty(field=reader.ReadLine()))if(field.StartsWith("Range",StringComparison.OrdinalIgnoreCase))range=field;
                }
                if(Trace!=null)Trace("http "+Now+" "+line.Split(' ')[0]+" "+range+" peer="+((IPEndPoint)c.Client.RemoteEndPoint).Port);
                if(line==null || (!line.StartsWith("GET "+path+" ") && !line.StartsWith("HEAD "+path+" ")))return;
                var headers=Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: "+(wire.Flac?"audio/flac":"audio/wav")+
                    "\r\nCache-Control: no-store\r\nAccept-Ranges: none\r\nConnection: close\r\n\r\n");
                net.Write(headers,0,headers.Length);
                if(line.StartsWith("HEAD "))return;
                var header=wire.Header(); net.Write(header,0,header.Length);
                // For a WAV receiver, send silence up front so a brief network stall
                // can be absorbed at the speaker. Live samples still follow WASAPI.
                if(!wire.Flac && PrebufferMs>0) {
                    var silence=new byte[wire.Rate*4*PrebufferMs/1000];
                    net.Write(silence,0,silence.Length);
                }
                var blocks=new Queue<float[]>();
                lock(readers) {
                    if(stop.WaitOne(0))return;
                    readers.Add(c,DrainMs>0?null:blocks); Connections++;
                }
                int frame=0; var bytes=new byte[4096];
                var timer=Stopwatch.StartNew();
                var signal=new float[wire.Frames*2];
                while(!stop.WaitOne(0)){
                    float[] current;
                    // Let the receiver consume some of its initial silence before
                    // the first live sample. Never skip a block mid-program.
                    if(source==null || (DrainMs>0 && frame<=150)){
                        int wait=frame*10+(frame>=150?DrainMs:0)-(int)timer.ElapsedMilliseconds;
                        if(wait>0 && stop.WaitOne(wait))break;
                    }
                    if(source==null) {
                        for(int j=0;j<wire.Frames;j++) {
                            double t=(double)(frame*wire.Frames+j)/wire.Rate;
                            double u=t<3.0?t-2.0:t-4.0;
                            double env=(!Quiet && u>=0 && u<0.20)?0.18*Math.Pow(Math.Sin(Math.PI*u/0.20),2):0;
                            signal[2*j]=signal[2*j+1]=(float)(env*Math.Sin(2*Math.PI*700*u));
                        }
                        current=signal;
                        if(TestPulse!=null && (frame==200 || frame==220 || frame==400 || frame==420))
                            TestPulse(frame==200 || frame==400);
                    } else if(DrainMs>0 && frame<150) {
                        current=signal;
                    } else {
                        lock(readers){
                            if(DrainMs>0 && frame==150)readers[c]=blocks;
                            if(blocks.Count==0)Monitor.Wait(readers,250);
                            if(stop.WaitOne(0)) break;
                            if(blocks.Count==0) {Error=Lang.T("音频设备没有继续提供数据，请重新连接。");break;}
                            current=blocks.Dequeue();
                        }
                    }
                    int count=wire.Encode(current,frame++,bytes);
                    net.Write(bytes,0,count);
                    Interlocked.Add(ref BytesWritten,count);
                    int mediaMs=(frame-1)*10+PrebufferMs;
                    if(Marker!=null && mediaMs%1000==0)Marker(mediaMs/1000,Now);
                    if(FirstWrite<0)FirstWrite=Now;
                    Sent++; LastWrite=Now;
                }
            }
        }catch(IOException ex){if(Trace!=null)Trace("io "+Now+" "+ex.Message);}catch(ObjectDisposedException){}catch(SocketException){}
        catch(Exception ex){if(!stop.WaitOne(0))Error=ex.Message;}
        finally{lock(readers)readers.Remove(c);}
    }

    public void Switch(Previous original) {
        original.TakeOver(Url);
    }
    public void Dispose() {
        stop.Set(); server.Stop();
        lock(readers) {foreach(var client in readers.Keys) client.Close(); Monitor.PulseAll(readers);}
        if(listener!=null)listener.Join(1000);
        if(audio!=null)audio.Join(1500);
    }
}
}
