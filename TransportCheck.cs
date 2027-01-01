using System;
using System.Linq;
using System.Threading;
using System.Net;
using PlayBridge;
class TransportCheck {
    static void Main(){
        var s=new Speaker{Address=IPAddress.Loopback,Local=IPAddress.Loopback};
        var o=Output.List().First(x=>x.Name.StartsWith("CABLE Input"));
        foreach(bool flac in new[]{false,true}){
            var restore=new Previous(s);
            using(var relay=new Relay(s,o,flac)){
                var stop=new ManualResetEvent(false);
                var source=new Thread(()=>o.Capture(stop,(f,q)=>{},true)){IsBackground=true};
                try {
                    relay.Start();relay.Switch(restore);source.Start();
                    int lastDrop=0,lastSent=0;
                    var timer=System.Diagnostics.Stopwatch.StartNew();
                    while(timer.ElapsedMilliseconds<12000){
                        Thread.Sleep(40);
                        if(lastDrop!=relay.Dropped || relay.Sent==lastSent)Console.WriteLine(timer.ElapsedMilliseconds+"ms sent="+relay.Sent+" queue="+relay.Buffered+" drop="+relay.Dropped);
                        lastDrop=relay.Dropped;lastSent=relay.Sent;
                    }
                    Console.WriteLine("mode "+flac+" state "+s.State+" sent "+relay.Sent+" drop "+relay.Dropped+" time "+(relay.LastWrite-relay.FirstWrite));
                    if(relay.Sent<1150 || relay.Error!=null || s.State!="PLAYING")throw new Exception("stream failed");
                } finally {
                    stop.Set(); source.Join();
                    Console.WriteLine(restore.Restore(relay.Url));
                }
            }
        }
        var prev=new Previous(s);
        s.Set("other:source","");s.Play();
        Console.WriteLine(prev.Restore("http://127.0.0.1:51965/playbridge/old.wav"));
        if(s.Uri!="other:source")throw new Exception("overrode a new source");
    }
}
