using System;
using System.Collections.Generic;
using System.Text;
using System.Net;
using System.Net.Sockets;
using System.Net.NetworkInformation;
using System.Xml.Linq;
using System.Linq;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace PlayBridge {
sealed class Speaker {
    public IPAddress Address, Local;
    public string Name,Model,Uuid;
    public override string ToString() {return Name+"  ·  "+Model;}
    public static bool Home(IPAddress ip) {
        var b=ip.GetAddressBytes();
        return b.Length==4 && (b[0]==10 || (b[0]==172 && b[1]>=16 && b[1]<=31) || (b[0]==192 && b[1]==168));
    }
    public static List<Speaker> Discover() {
        var ips=NetworkInterface.GetAllNetworkInterfaces()
          .Where(n=>n.OperationalStatus==OperationalStatus.Up && n.GetIPProperties().GatewayAddresses.Count>0)
          .SelectMany(n=>n.GetIPProperties().UnicastAddresses).Select(n=>n.Address).Where(Home).Distinct();
        var found=new List<Speaker>();
        Parallel.ForEach(ips, local=>{
            var hits=new HashSet<IPAddress>();
            try {
                using(var udp=new UdpClient(new IPEndPoint(local,0))) {
                    udp.Client.SetSocketOption(SocketOptionLevel.IP,SocketOptionName.MulticastInterface,local.GetAddressBytes());
                    udp.Client.ReceiveTimeout=180;
                    var query=Encoding.ASCII.GetBytes("M-SEARCH * HTTP/1.1\r\nHOST: 239.255.255.250:1900\r\nMAN: \"ssdp:discover\"\r\nMX: 1\r\nST: urn:schemas-upnp-org:device:ZonePlayer:1\r\n\r\n");
                    for(int i=0;i<2 && hits.Count==0;i++){
                        udp.Send(query,query.Length,new IPEndPoint(IPAddress.Parse("239.255.255.250"),1900));
                        var sw=Stopwatch.StartNew();
                        while(sw.ElapsedMilliseconds<1250) {
                            IPEndPoint ep=null;
                            try {
                                var msg=Encoding.ASCII.GetString(udp.Receive(ref ep));
                                if (Home(ep.Address) && msg.IndexOf("ZonePlayer",StringComparison.OrdinalIgnoreCase)>=0) hits.Add(ep.Address);
                            } catch(SocketException ex) {if(ex.SocketErrorCode!=SocketError.TimedOut) break;}
                        }
                    }
                }
            } catch(SocketException) {}
            foreach(var ip in hits) {
                try {var s=Probe(ip); lock(found) if(!found.Any(x=>x.Address.Equals(ip))) found.Add(s);}
                catch(Exception) { /* An SSDP reply can outlive the device. */ }
            }
        });
        return found.OrderBy(x=>x.Name).ToList();
    }
    public static Speaker Probe(IPAddress ip) {
        if(!Home(ip)) throw new Exception(Lang.T("请填写音箱的局域网 IPv4 地址。"));
        var s=new Speaker{Address=ip};
        using(var socket=new Socket(AddressFamily.InterNetwork,SocketType.Dgram,ProtocolType.Udp)){
            socket.Connect(ip,1400); s.Local=((IPEndPoint)socket.LocalEndPoint).Address;
        }
        var req=s.Request("/xml/device_description.xml");
        using(var response=req.GetResponse()) {
            var root=XElement.Load(response.GetResponseStream());
            var ns=root.Name.Namespace;
            var d=root.Element(ns+"device");
            if(d==null || (string)d.Element(ns+"deviceType")!="urn:schemas-upnp-org:device:ZonePlayer:1")
                throw new Exception(Lang.T("这个地址没有返回 Sonos 播放器信息。"));
            s.Name=(string)d.Element(ns+"roomName")??ip.ToString();
            s.Model=(string)d.Element(ns+"modelName");
            s.Uuid=((string)d.Element(ns+"UDN")??"").Replace("uuid:","");
        }
        return s;
    }

    HttpWebRequest Request(string path) {
        var req=(HttpWebRequest)WebRequest.Create("http://"+Address+":1400"+path);
        req.Proxy=null; req.Timeout=2800; req.ReadWriteTimeout=2800; req.AllowAutoRedirect=false;
        req.ServicePoint.Expect100Continue=false; req.ServicePoint.UseNagleAlgorithm=false;
        return req;
    }

    public XElement Call(string action, params string[] values) {
        return Send("AVTransport",action,values);
    }
    public int Volume {
        get {return (int)Send("RenderingControl","GetVolume","Channel","Master").Element("CurrentVolume");}
        set {Send("RenderingControl","SetVolume","Channel","Master","DesiredVolume",value.ToString());}
    }
    public bool Muted {
        get {return (bool)Send("RenderingControl","GetMute","Channel","Master").Element("CurrentMute");}
        set {Send("RenderingControl","SetMute","Channel","Master","DesiredMute",value?"1":"0");}
    }
    public VolumeState Adjust(int? value,bool? mute) {
        if(value.HasValue)Volume=value.Value;
        if(mute.HasValue)Muted=mute.Value;
        return new VolumeState{Value=Volume,Muted=Muted};
    }
    public XElement Send(string controller,string action,params string[] values) {
        string service="urn:schemas-upnp-org:service:"+controller+":1";
        XNamespace soap="http://schemas.xmlsoap.org/soap/envelope/";
        XNamespace av=service;
        var op=new XElement(av+action,new XAttribute(XNamespace.Xmlns+"u",av));
        bool directory=controller=="ContentDirectory", groups=controller=="ZoneGroupTopology";
        if(!directory && !groups)op.Add(new XElement("InstanceID",0));
        for(int i=0;i<values.Length;i+=2)op.Add(new XElement(values[i],values[i+1]));
        var doc=new XElement(soap+"Envelope",new XAttribute(XNamespace.Xmlns+"s",soap),
            new XAttribute(soap+"encodingStyle","http://schemas.xmlsoap.org/soap/encoding/"),new XElement(soap+"Body",op));
        var bytes=Encoding.UTF8.GetBytes(doc.ToString(SaveOptions.DisableFormatting));
        var req=Request((directory?"/MediaServer/":groups?"/":"/MediaRenderer/")+controller+"/Control");
        if(action=="Stop" || action=="SetAVTransportURI" || directory || action.Contains("Queue"))req.Timeout=req.ReadWriteTimeout=10000;
        req.Method="POST"; req.ContentType="text/xml; charset=\"utf-8\""; req.ContentLength=bytes.Length;
        req.Headers.Add("SOAPACTION","\""+service+"#"+action+"\"");
        try {
            using(var body=req.GetRequestStream()) body.Write(bytes,0,bytes.Length);
            using(var r=req.GetResponse()) return XElement.Load(r.GetResponseStream()).Element(soap+"Body").Elements().First();
        } catch(WebException ex) {
            if(ex.Response==null) throw;
            using(var r=ex.Response) {
                var error=XElement.Load(r.GetResponseStream()).Descendants().FirstOrDefault(x=>x.Name.LocalName=="errorCode");
                throw new Exception("Sonos "+action+Lang.T(" 失败 · ")+(error==null?ex.Message:error.Value));
            }
        }
    }
    public void Set(string uri,string meta) { Call("SetAVTransportURI","CurrentURI",uri,"CurrentURIMetaData",meta); }
    public void Play() {Call("Play","Speed","1");}
    public string Uri {get{return (string)Call("GetMediaInfo").Element("CurrentURI")??"";}}
    public string State {get{return (string)Call("GetTransportInfo").Element("CurrentTransportState");}}
}


sealed class NativeTrack {
    public string Title,Artist,State,Track,Position,Art,Resource,Album;
    public int Seconds,Duration;
    public bool IsBridge,CanSeek;
    public string[] Actions;
    public bool Can(string action){return Actions.Contains(action);}
    public static string Clock(int seconds){
        return TimeSpan.FromSeconds(seconds).ToString(seconds>=3600?@"hh\:mm\:ss":@"mm\:ss");
    }
    public static NativeTrack Read(Speaker speaker){
        var p=speaker.Call("GetPositionInfo");
        var t=new NativeTrack{State=speaker.State,Track=(string)p.Element("Track"),Position=(string)p.Element("RelTime")};
        var actions=(string)speaker.Call("GetCurrentTransportActions").Element("Actions")??"";
        t.Actions=actions.Split(new[]{',',' '},StringSplitOptions.RemoveEmptyEntries);
        t.Resource=(string)p.Element("TrackURI")??"";
        t.IsBridge=t.Resource.Contains("/playbridge/");
        TimeSpan span;
        if(TimeSpan.TryParse(t.Position,out span) && span.TotalSeconds>=0)t.Seconds=(int)span.TotalSeconds;
        if(TimeSpan.TryParse((string)p.Element("TrackDuration"),out span) && span.TotalSeconds>0)t.Duration=(int)span.TotalSeconds;
        t.CanSeek=t.Duration>0 && (t.Can("Seek") || t.Can("X_DLNA_SeekTime"));
        string meta=(string)p.Element("TrackMetaData");
        if(!string.IsNullOrEmpty(meta) && meta.TrimStart().StartsWith("<")){
            try {
                var item=XElement.Parse(meta).Descendants().FirstOrDefault(e=>e.Name.LocalName=="item");
                if(item!=null){
                    t.Title=(string)item.Elements().FirstOrDefault(e=>e.Name.LocalName=="title");
                    t.Artist=(string)item.Elements().FirstOrDefault(e=>e.Name.LocalName=="creator");
                    t.Art=(string)item.Elements().FirstOrDefault(e=>e.Name.LocalName=="albumArtURI");
                    t.Album=(string)item.Elements().FirstOrDefault(e=>e.Name.LocalName=="album");
                }
            }catch(System.Xml.XmlException) { /* Transport controls still work without track labels. */ }
        }
        if(string.IsNullOrWhiteSpace(t.Title))t.Title=t.State=="NO_MEDIA_PRESENT"?Lang.T("未选择音源"):
            (t.Track!=null && t.Track!="0"?Lang.T("Sonos  ·  第 ")+t.Track+Lang.T(" 首"):Lang.T("Sonos 原音源"));
        return t;
    }
}

// Keep the selected source in memory. No queue edit or persistent volume change.
sealed class Previous {
    readonly Speaker speaker;
    readonly string uri,meta;
    public NativeTrack Track {get;private set;}
    public bool WasPlaying {get;private set;}
    public bool StoppedInstead {get;private set;}
    bool interrupted,switched;
    public Previous(Speaker target) {
        speaker=target;
        var media=speaker.Call("GetMediaInfo");
        uri=(string)media.Element("CurrentURI")??""; meta=(string)media.Element("CurrentURIMetaData")??"";
        if(uri.StartsWith("x-rincon:", StringComparison.OrdinalIgnoreCase))
            throw new Exception(Lang.T("请选择分组的主音箱，或先在 Sonos 中取消分组。"));
        Track=NativeTrack.Read(target);
    }

    public void TakeOver(string url){
        if(!switched) {
            if(Track.State=="TRANSITIONING")throw new Exception(Lang.T("音箱正在切歌，请稍后重试。"));
            WasPlaying=Track.State=="PLAYING" && !uri.Contains("/playbridge/");
            if(WasPlaying){
                StoppedInstead=!Track.Can("Pause") && Track.Can("Stop");
                speaker.Call(StoppedInstead?"Stop":"Pause");
                interrupted=true;
                var confirmed=speaker.State;
                for(int i=0;i<12 && (confirmed=="PLAYING" || confirmed=="TRANSITIONING");i++){
                    Thread.Sleep(100);confirmed=speaker.State;
                }
                if(confirmed!="PAUSED_PLAYBACK" && confirmed!="STOPPED")
                    throw new Exception(Lang.T("音箱没有确认暂停，未切换音源。"));
                if(confirmed=="PAUSED_PLAYBACK")Track=NativeTrack.Read(speaker);
            }
            if(speaker.Uri!=uri)throw new Exception(Lang.T("音源刚刚改变，已取消接管。"));
        }
        speaker.Set(url,"");
        switched=true;
        speaker.Play();
    }

    public string Restore(string owned,bool resume=true) {
        if(string.IsNullOrEmpty(owned))return "";
        var current=speaker.Uri;
        if(current!=owned) {
            if(!switched && interrupted && current==uri) {
                speaker.Play();
                return Lang.T("已恢复原播放。");
            }
            return Lang.T("音源已切换，保留当前播放。");
        }
        if(speaker.State!="STOPPED") {
            try { speaker.Call("Stop"); }
            catch(WebException ex) {
                if(ex.Status!=WebExceptionStatus.Timeout)throw;
                if(speaker.Uri!=owned)return Lang.T("音源已切换，保留当前播放。");
            }
        }
        if(uri=="" || uri.Contains("/playbridge/"))return Lang.T("已停止投送。");
        speaker.Set(uri,meta);
        bool queue=uri.StartsWith("x-rincon-queue:",StringComparison.OrdinalIgnoreCase);
        if(queue && !string.IsNullOrEmpty(Track.Track) && Track.Track!="0")
            speaker.Call("Seek","Unit","TRACK_NR","Target",Track.Track);
        bool seekFailed=false;
        if((queue || Track.CanSeek) && Track.Seconds>0) {
            try {speaker.Call("Seek","Unit","REL_TIME","Target",Track.Position);}
            catch(Exception) {seekFailed=true;}
        }
        if(WasPlaying && resume)speaker.Play();
        if(seekFailed)return Lang.T("已恢复音源，未能定位到原进度。");
        return WasPlaying && resume?Lang.T("已恢复原播放。"):Lang.T("已切回原音源，未自动播放。");
    }
}
}
