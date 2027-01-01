using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
namespace PlayBridge {
sealed partial class Cloud {
    public static string Error(Exception e){
        if(e is System.Net.WebException)return Lang.T("请检查网络连接。");
        if(e is System.Security.Cryptography.CryptographicException)return Lang.T("本地授权与当前 Windows 用户或 Sonos 家庭不符，请重新授权。");
        if(e.GetType()==typeof(Exception))return e.Message;
        return Lang.T("未能完成请求，请检查网易云授权。");
    }
    public const int PageSize=40;
    string serial;
    public List<Entry> List(Entry page,Library local){
        string key=page.Id.Substring(3);
        string[] paging={"index",page.Offset.ToString(),"count",PageSize.ToString()};
        var doc=page.Term!=null?Request("search",new[]{"id",key,"term",page.Term}.Concat(paging).ToArray()):
            Request("getMetadata",new[]{"id",key}.Concat(paging).ToArray());
        int.TryParse(Value(doc,"total"),out page.Total);
        if(page.Total<0)throw new Exception(Lang.T("该目录暂时不可用，请确认音乐服务授权。"));
        var rows=new List<Entry>();
        foreach(var el in doc.Elements().Where(e=>e.Name.LocalName=="mediaMetadata" || e.Name.LocalName=="mediaCollection")){
            string id=Value(el,"id"),kind=Value(el,"itemType"),mime=Value(el,"mimeType");
            if(id=="")continue;
            var t=new Entry{Title=Value(el,"title"),Id="nc:"+id,Parent=page.Id,Index=rows.Count+page.Offset+1,
                Art=Value(el,"albumArtURI"),Folder=el.Name.LocalName=="mediaCollection",OnlineId=id,Type=kind};
            t.Subtitle=string.Join("  ·  ",new[]{Value(el,"artist"),Value(el,"album")}.Where(x=>x!=""));
            if(t.Subtitle=="")t.Subtitle=kind=="playlist"?Lang.T("网易云歌单"):kind=="album"?Lang.T("专辑"):kind=="artist"?Lang.T("歌手"):Lang.T("网易云音乐");
            if(t.Folder)t.Length=Lang.T("打开  ›");
            else {
                int seconds;
                if(int.TryParse(Value(el,"duration"),out seconds))t.Length=NativeTrack.Clock(seconds);
                var favorite=Value(el,"isFavorite");
                if(favorite=="true" || favorite=="1")t.Liked=true;
                else if(favorite=="false" || favorite=="0")t.Liked=false;
                if(serial==null){
                    var saved=local.Read("Q:0").Concat(local.Read("FV:2"));
                    serial=saved.Select(x=>Regex.Match(x.Url,@"[?&]sid=165&[^#]*?\bsn=(\d+)")).Where(x=>x.Success).Select(x=>x.Groups[1].Value).FirstOrDefault()??"";
                }
                if(kind=="track" && serial!="" && Value(el,"canPlay")!="false"){
                    string media=Uri.EscapeDataString(id);
                    string extension=mime.IndexOf("flac",StringComparison.OrdinalIgnoreCase)>=0?"flac":"mp3";
                    t.Url="x-sonos-http:"+media+"."+extension+"?sid=165&flags=8232&sn="+serial;
                    t.Kind="object.item.audioItem.musicTrack";t.Protocol="sonos.com-http:*:"+mime+":*";
                    XNamespace d="urn:schemas-upnp-org:metadata-1-0/DIDL-Lite/",dc="http://purl.org/dc/elements/1.1/",up="urn:schemas-upnp-org:metadata-1-0/upnp/";
                    t.Meta=Library.Didl(new XElement(d+"item",new XAttribute("id","10032028"+media),new XAttribute("parentID","-1"),
                        new XAttribute("restricted","true"),new XElement(dc+"title",t.Title),new XElement(up+"class",t.Kind),
                        new XElement(d+"desc",new XAttribute("id","cdudn"),new XAttribute("nameSpace","urn:schemas-rinconnetworks-com:metadata-1-0/"),
                            "SA_RINCON42247_X_#Svc42247-0-Token"))).ToString(SaveOptions.DisableFormatting);
                }
            }
            rows.Add(t);
        }
        return rows;
    }
}

sealed partial class Program {
    static readonly string CloudPath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"PlayBridge","NetEase.dat");
    bool Online {get{return Page.StartsWith("nc:");}}
    bool SavedCloud {get{return Page=="nc:saved" || (Online && (cloud==null || !cloud.Authorized));}}
    Cloud cloud;
    bool linking,cancelQR;
    void OnlineControls(Entry row){
        bool ready=cloud!=null && cloud.Authorized;
        var online=Online;
        Element<DockPanel>("CloudPanel").Visibility=online?Visibility.Visible:Visibility.Collapsed;
        Element<StackPanel>("CloudPage").Visibility=online && ready && path.Peek().Total>Cloud.PageSize?Visibility.Visible:Visibility.Collapsed;
        B("PageNext").IsEnabled=!loading && online && path.Peek().Offset+Cloud.PageSize<path.Peek().Total;
        B("PagePrev").IsEnabled=!loading && online && path.Peek().Offset>0;
        B("CloudLink").Content=linking?Lang.T("等待确认…"):ready?Lang.T("退出授权"):Lang.T("扫码授权 · 实验");
        B("CloudLink").IsEnabled=Target!=null && !loading && !linking;
        B("CloudHome").IsEnabled=B("CloudExplore").IsEnabled=ready && !loading && !linking;
        B("CloudSaved").IsEnabled=!loading && !linking;
        Element<ComboBox>("CloudKind").IsEnabled=ready && !linking;
        B("Heart").Visibility=online && row!=null && row.Liked.HasValue?Visibility.Visible:Visibility.Collapsed;
        B("Heart").Content=row!=null && row.Liked==true?Lang.T("取消红心"):Lang.T("加红心");
        B("Heart").IsEnabled=ready && Free && !loading;
        B("Mark").Content=online?Lang.T("收藏到 Sonos"):Lang.T("收藏");
        B("SearchGo").ToolTip=find.ToolTip=online?(ready?Lang.T("在网易云音乐中在线搜索"):Lang.T("筛选音箱中的网易云收藏")):Lang.T("搜索本地队列、歌单、收藏和音乐库");
        Element<TextBlock>("SearchHint").Text=online?(ready?Lang.T("在线搜索网易云"):Lang.T("筛选网易云收藏")):Lang.T("搜索歌曲、歌单");
    }
    void SetupCloud(){
        B("CancelQR").Click+=(s,e)=>{cancelQR=true;};
        B("CloudSaved").Click+=async(s,e)=>{
            path.Clear();path.Push(new Entry{Id="nc:saved",Title=Lang.T("音箱收藏")});find.Clear();await LoadPage();
        };
        B("CloudHome").Click+=async(s,e)=>{
            path.Clear();path.Push(new Entry{Id="nc:MYMUSIC",Title=Lang.T("我的音乐")});find.Clear();await LoadPage();
        };
        B("CloudExplore").Click+=async(s,e)=>{
            path.Clear();path.Push(new Entry{Id="nc:root",Title=Lang.T("发现音乐")});find.Clear();await LoadPage();
        };
        B("PageNext").Click+=async(s,e)=>{path.Peek().Offset+=Cloud.PageSize;await LoadPage();};
        B("PagePrev").Click+=async(s,e)=>{path.Peek().Offset-=Cloud.PageSize;await LoadPage();};
        B("Heart").Click+=async(s,e)=>{
            var row=Selected;var client=cloud;
            if(row==null || !row.Liked.HasValue || client==null)return;
            string verb=row.Liked.Value?Lang.T("取消红心"):Lang.T("加红心");
            if(!Ask(Lang.T("网易云音乐 · ")+verb,Lang.T("要在网易云音乐账号中为「")+row.Title+"」"+verb+Lang.T("吗？")))return;
            await Run(()=>client.Request("rateItem","id",row.OnlineId,"rating",row.Liked.Value?"3":"2"),Lang.T("网易云已接收请求"));
        };
        B("CloudLink").Click+=async(s,e)=>{
            if(cloud!=null && cloud.Authorized){
                if(!Ask(Lang.T("移除本机授权？"),Lang.T("只清除 PlayBridge 的本地网易云授权，音箱保留原有绑定。")))return;
                try{File.Delete(CloudPath);}catch(IOException){report.Text=Lang.T("无法删除本机授权，请稍后再试。");return;}
                cloud=null;
                path.Clear();path.Push(new Entry{Id="nc:MYMUSIC",Title=Lang.T("我的音乐")});find.Clear();await LoadPage();return;
            }
            var room=Target;cancelQR=false;linking=true;Status();FilterRows();
            var qr=Element<Image>("Qr");var status=Element<TextBlock>("QrState");
            var panel=Element<Border>("QrBox");
            panel.Visibility=Visibility.Visible;status.Text=Lang.T("正在获取官方二维码…");
            Element<StackPanel>("Sections").IsEnabled=false;
            report.Text=Lang.T("请在手机上确认与音箱绑定的是同一账号。");
            try{
                var client=cloud??await Task.Run(()=>new Cloud(room,CloudPath));
                var link=await Task.Run(()=>client.Start());
                qr.Source=await Task.Run(()=>client.QrImage(link));
                var clock=Stopwatch.StartNew();
                bool confirmed=false;
                while(clock.Elapsed.TotalSeconds<90){
                    for(int i=0;i<3;i++){
                    status.Text=(confirmed?Lang.T("正在核对授权"):Lang.T("等待手机确认"))+"  ·  "+Math.Max(0,90-(int)clock.Elapsed.TotalSeconds)+Lang.T(" 秒后停止等待");
                        await Task.Delay(1000);
                        if(cancelQR){report.Text=Lang.T("已取消等待。");return;}
                    }
                    if(Target!=room || exit || cancelQR)return;
                    if(!confirmed && client.Confirmed!=null){
                        var verify=Task.Run(client.Confirmed);
                        if(await Task.WhenAny(verify,Task.Delay(12000))!=verify)throw new Exception(Lang.T("授权服务连接超时，请重新扫码。"));
                        confirmed=await verify;
                        if(!confirmed)continue;
                        status.Text=Lang.T("正在向网易云验证歌单读取权限…");
                    }
                    if(cancelQR){report.Text=Lang.T("已取消等待。");return;}
                    try{await Task.Run(()=>client.Finish(link));break;}
                    catch(InvalidOperationException){continue;}
                }
                if(!client.Authorized)throw new Exception(Lang.T("未取得有效的歌单读取权限，请点「扫码授权」换新码。"));
                cloud=client;
                if(Online){path.Clear();path.Push(new Entry{Id="nc:MYMUSIC",Title=Lang.T("我的音乐")});find.Clear();await LoadPage();}
            }catch(Exception ex){if(Online)report.Text=Cloud.Error(ex);}
            finally{linking=false;Status();panel.Visibility=Visibility.Collapsed;qr.Source=null;FilterRows();}
        };
    }
}
}
