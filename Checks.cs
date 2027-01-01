using System;
using System.Threading;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Linq;
using System.Collections.Concurrent;
namespace PlayBridge {
static class Checks {
    [DllImport("winmm.dll")] static extern int timeBeginPeriod(int ms);
    [DllImport("winmm.dll")] static extern int timeEndPeriod(int ms);
    public static int Run(string[] args) {
        using(var log=new StreamWriter(args[0]=="--test"?"PlayBridge-test.txt":"bench.txt",false,Encoding.UTF8)){
            log.AutoFlush=true;
            Action<string> say=x=>{lock(log)log.WriteLine(DateTime.Now.ToString("HH:mm:ss.fff")+" "+x);};
            try {
                var s=Speaker.Probe(IPAddress.Parse(args[1]));
                var original=new Previous(s);
                var pos=s.Call("GetPositionInfo");
                say("before "+s.State+" "+s.Uri.Split(':')[0]+" "+(string)pos.Element("Track")+" "+(string)pos.Element("RelTime"));
                var plans=args.Skip(2).ToArray();
                if(args[0]=="--test")plans=args.Length==3 && args[2]=="silent"?new[]{"flac-0-3-silent"}:
                    new[]{"wav","flac"}.Where(x=>args.Length==2 || x==args[2]).Select(x=>x+"-0-6-tone").ToArray();
                int result=0;
                Relay current=null;
                string owned=null;
                timeBeginPeriod(1);
                try {
                    for(int i=0;i<plans.Length;i++) {
                        var plan=plans[i].Split('-');
                        bool flac=plan[0]=="flac";
                        var marks=new ConcurrentDictionary<int,int>();
                        var starts=new ConcurrentQueue<int>();
                        bool live=plan.Length>3 && (plan[3]=="live" || plan[3]=="masked");
                        var cable=live?Output.List().First(x=>plan[3]=="masked"?x.Default:x.Name.StartsWith("CABLE Input")):null;
                        current=new Relay(s,cable,flac);
                        #if BENCH
                        current.SilenceCapture=live && plan[3]=="masked";
#endif
                        if(args[0]!="--test"){current.DrainMs=int.Parse(plan[1]);current.PrebufferMs=0;}
                        current.Quiet=plan.Length<4 || plan[3]!="tone";
                        int goal=int.Parse(plan[2]);
                        var r=current;
                        r.Trace=say;
                        r.Marker=(sec,ms)=>{marks[sec]=ms;if(sec==0)starts.Enqueue(ms);};
                        say("plan "+plans[i]);
                        r.Start();owned=r.Url;r.Switch(original);
                        if(i==0)say("at takeover: native="+original.Track.State+" track="+original.Track.Track+" time="+original.Track.Position+" stoppedInstead="+original.StoppedInstead+" bridge="+(s.Uri==owned));
                        int prevMoment=-1,prev=-1,readAt=0;
                        bool testSent=false;
                        float peak=0;
                        while(r.Now<goal*1000+4800) {
                            if(r.Now>1600 && r.Now-r.LastWrite>1100)break;
                            if(live && !testSent && r.Now>2100 && r.Peak<0.00001 && plan.Length>4){
                                var signal=new Thread(()=>{using(var done=new ManualResetEvent(false)){int count=0;cable.Capture(done,(f,q)=>{if(++count>110)done.Set();},true);}}){IsBackground=true};
                                signal.Start();testSent=true;
                            }
                            peak=Math.Max(peak,r.Peak);
                            int lo=r.Now;
                            var p=s.Call("GetPositionInfo");
                            int hi=r.Now;
                            TimeSpan t;
                            if(TimeSpan.TryParse((string)p.Element("RelTime"),out t)) {
                                int sec=(int)t.TotalSeconds;
                                if(sec!=prev) {
                                    int mark;
                                    if(sec>0 && prev==sec-1 && marks.TryGetValue(sec,out mark))
                                        say("edge "+sec+" sent="+mark+" low="+(prevMoment-mark)+" high="+(hi-mark)+" mid="+((prevMoment+hi)/2-mark)+" dt="+(hi-readAt));
                                    else say("seen "+sec+" at="+hi+" sent="+r.Sent+" state="+s.State);
                                    prev=sec;
                                    if(sec>=goal)break;
                                    if(sec>0 && hi-lo<150)Thread.Sleep(670);
                                } else if(sec==0 && hi<800)Thread.Sleep(150);
                            }
                            readAt=hi;prevMoment=lo;
                            Thread.Sleep(10);
                        }
                        var state=s.State;
                        say("end "+plans[i]+" state="+state+" starts="+string.Join(",",starts.ToArray())+" t="+r.Now+" frames="+r.Sent+" progress="+prev+" drops="+r.Dropped+" peak="+peak+" err="+r.Error);
                        if(prev<goal || state!="PLAYING")result=1;
                        if(i<plans.Length-1) {
                            if(s.Uri!=owned){say("source changed");return 4;}
                            if(state!="STOPPED")s.Call("Stop");
                            Thread.Sleep(400);
                            r.Dispose();current=null;
                        }
                    }
                } finally {
                    try{ say(original.Restore(owned)); }
                    finally{if(current!=null)current.Dispose();timeEndPeriod(1);}
                    Thread.Sleep(1400);
                    var p=s.Call("GetPositionInfo");
                    say("after "+s.State+" "+s.Uri.Split(':')[0]+" "+(string)p.Element("Track")+" "+(string)p.Element("RelTime"));
                }
                return result;
            }catch(Exception ex){say(ex.ToString());return 3;}
        }
    }
}
}
