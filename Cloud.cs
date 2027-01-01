using System;
using System.Text;
using System.Linq;
using System.Net;
using System.Xml.Linq;
using System.IO;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;

namespace PlayBridge {
sealed partial class Cloud {
    const string Endpoint="https://netease.sonoschina.com/server/SonosAPI.php";
    static readonly XNamespace ns="http://www.sonos.com/Services/1.1", soap="http://schemas.xmlsoap.org/soap/envelope/";
    readonly string home;
    readonly string sessionPath;
    readonly byte[] purpose;
    XElement login;
    public bool Authorized { get {return login!=null;} }
    public Cloud(Speaker speaker,string file){
        var catalog=XElement.Parse((string)speaker.Send("MusicServices","ListAvailableServices").Element("AvailableServiceDescriptorList"));
        var service=catalog.Elements("Service").FirstOrDefault(s=>(string)s.Attribute("Id")=="165" && (string)s.Attribute("SecureUri")==Endpoint);
        if(service==null)throw new Exception(Lang.T("该 Sonos 系统没有提供可识别的网易云音乐服务。"));
        home=(string)speaker.Send("DeviceProperties","GetHouseholdID").Element("CurrentHouseholdID");
        if(string.IsNullOrWhiteSpace(home))throw new Exception(Lang.T("未能取得 Sonos 家庭标识。"));
        purpose=Encoding.UTF8.GetBytes("PlayBridge.Netease.v1-"+home);
        sessionPath=file;
        if(File.Exists(file))login=ReadPrivate(file);
    }
    public void Store(string path,XElement x){
        byte[] data=Encoding.UTF8.GetBytes(x.ToString(SaveOptions.DisableFormatting));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
        File.WriteAllBytes(path,ProtectedData.Protect(data,purpose,DataProtectionScope.CurrentUser));
    }
    public XElement ReadPrivate(string path){
        return XElement.Parse(Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(path),purpose,DataProtectionScope.CurrentUser)));
    }
    public static string Value(XElement doc,string key){
        return (string)doc.Descendants().FirstOrDefault(x=>x.Name.LocalName==key)??"";
    }
    public XElement Request(string action,params string[] args){
        var op=new XElement(ns+action);
        for(int i=0;i<args.Length;i+=2)op.Add(new XElement(ns+args[i],args[i+1]));
        var credentials=new XElement(ns+"credentials");
        if(login!=null && action!="getAppLink" && action!="getDeviceAuthToken")credentials.Add(login);
        var doc=new XElement(soap+"Envelope",new XAttribute(XNamespace.Xmlns+"s",soap),
            new XElement(soap+"Header",credentials),new XElement(soap+"Body",op));
        byte[] bytes=Encoding.UTF8.GetBytes(doc.ToString(SaveOptions.DisableFormatting));
        ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
        var req=(HttpWebRequest)WebRequest.Create(Endpoint);
        req.Method="POST";req.Timeout=req.ReadWriteTimeout=12000;
        req.AllowAutoRedirect=false;req.UserAgent="PlayBridge/1.1";
        req.Headers["Accept-Language"]="zh-CN";
        req.ContentType="text/xml; charset=utf-8";
        req.Headers["SOAPACTION"]="\""+ns+"#"+action+"\"";
        req.ContentLength=bytes.Length;req.ServicePoint.Expect100Continue=false;
        using(var output=req.GetRequestStream())output.Write(bytes,0,bytes.Length);
        WebResponse result;
        try{result=req.GetResponse();}catch(WebException e){if(e.Response==null)throw;result=e.Response;}
        using(result)using(var stream=result.GetResponseStream()){
            var envelope=XElement.Load(stream);
            var fault=Value(envelope,"faultcode");
            if(fault!=""){
                if(fault.Contains("NOT_LINKED_RETRY") || fault.Contains("NotLinked") || fault.Contains("Pending"))throw new InvalidOperationException(Lang.T("等待扫码确认"));
                throw new Exception(Lang.T("网易云服务返回错误 ")+(System.Text.RegularExpressions.Regex.IsMatch(fault,@"^[a-zA-Z0-9_.:-]{1,60}$")?fault:""));
            }
            var response=envelope.Descendants().FirstOrDefault(x=>x.Name.LocalName==action+"Result");
            if(response==null)throw new Exception(Lang.T("无法识别该服务的回复。"));
            return response;
        }
    }
    public XElement Start(){
        return Request("getAppLink","householdId",home,"hardware","Windows x64","osVersion",Environment.OSVersion.VersionString,"sonosAppName","PlayBridge");
    }
    public Func<bool> Confirmed;
    public BitmapImage QrImage(XElement link){
        var page=new Uri(Value(link,"regUrl"));
        var cookies=new CookieContainer();
        Func<Uri,string> html=url=>{
            if(url.Scheme!="https" || url.Host!="netease.sonoschina.com")throw new Exception(Lang.T("无法核实网易云授权页地址。"));
            var req=(HttpWebRequest)WebRequest.Create(url);
            req.AllowAutoRedirect=false;req.Timeout=req.ReadWriteTimeout=9000;req.CookieContainer=cookies;
            using(var r=req.GetResponse())using(var sr=new StreamReader(r.GetResponseStream()))return sr.ReadToEnd();
        };
        var target=Regex.Match(html(page),@"var\s+url\s*=\s*['""](showQrcode\.php\?[^'""]+)['""]");
        if(!target.Success)throw new Exception(Lang.T("官方授权页未提供扫码入口。"));
        string qrPage=html(new Uri(page,WebUtility.HtmlDecode(target.Groups[1].Value)));
        var checkUrl=Regex.Match(qrPage,@"var\s+getUrl\s*=\s*['""](https://netease\.sonoschina\.com/oauth/judgeReturnToken\.php\?[^'""]+)['""]");
        if(checkUrl.Success){
            var statusUrl=new Uri(WebUtility.HtmlDecode(checkUrl.Groups[1].Value));
            Confirmed=()=>html(statusUrl).Trim()=="ok";
        }
        var png=Regex.Match(qrPage,@"data:image/png;base64,([a-zA-Z0-9+/=]+)");
        if(!png.Success)throw new Exception(Lang.T("未取得官方二维码，请刷新授权。"));
        using(var input=new MemoryStream(Convert.FromBase64String(png.Groups[1].Value))){
            var qr=new BitmapImage();qr.BeginInit();qr.CacheOption=BitmapCacheOption.OnLoad;
            qr.StreamSource=input;qr.EndInit();qr.Freeze();return qr;
        }
    }
    public void Finish(XElement link){
        var response=Request("getDeviceAuthToken","householdId",home,"linkCode",Value(link,"linkCode"),"linkDeviceId",Value(link,"linkDeviceId"));
        var token=Value(response,"authToken");
        if(string.IsNullOrWhiteSpace(token))throw new InvalidOperationException(Lang.T("等待扫码确认"));
        var current=new XElement(ns+"loginToken",new XElement(ns+"token",token),new XElement(ns+"key",Value(response,"privateKey")),new XElement(ns+"householdId",home));
        login=current;
        try{
            var mine=Request("getMetadata","id","MYMUSIC","index","0","count","10");
            var created=mine.Elements().FirstOrDefault(x=>Value(x,"title")=="创建歌单");
            if(created==null)throw new Exception(Lang.T("无法验证网易云账号。"));
            var check=Request("getMetadata","id",Value(created,"id"),"index","0","count","1");
            if(Value(check,"total")=="-1")throw new InvalidOperationException(Lang.T("尚未得到有效的账号授权。"));
            Store(sessionPath,current);
        }catch{login=null;throw;}
    }
}
}
