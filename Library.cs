using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using System.Text.RegularExpressions;

namespace PlayBridge {
sealed class Entry {
    public string Id,Parent,Url="",Meta="",Kind="",Protocol="",Art,Type="",Update;
    public int Index;
    public string Title {get;set;}
    public string Subtitle {get;set;}
    public string Length {get;set;}
    public string Number {get{return Index>0?Index.ToString("00"):"";}}
    public bool Folder,Shortcut;
    public string OnlineId,Term;
    public int Offset,Total;
    public bool? Liked;
    public bool Current {get;set;}
    public bool Direct {get{return Url.StartsWith("x-rincon-stream:") || Url.StartsWith("x-sonos-htastream:") ||
        Url.StartsWith("x-rincon-mp3radio:") || Url.StartsWith("x-sonosapi-") || Kind.EndsWith("audioBroadcast");}}
    public bool Playable {get{return !string.IsNullOrEmpty(Url) && !Shortcut;}}
    public bool List {get{return Parent=="SQ:";}}
    public bool SavedTrack {get{return Parent!=null && Parent.StartsWith("SQ:") && Parent!="SQ:";}}
    public bool Queue {get{return Parent=="Q:0";}}
    public bool Favorite {get{return Parent=="FV:2";}}
    public override string ToString(){return Title;}
}

sealed class Library {
    readonly Speaker room;
    static readonly XNamespace didl="urn:schemas-upnp-org:metadata-1-0/DIDL-Lite/",
        dc="http://purl.org/dc/elements/1.1/", upnp="urn:schemas-upnp-org:metadata-1-0/upnp/",
        r="urn:schemas-rinconnetworks-com:metadata-1-0/";
    public Library(Speaker speaker){room=speaker;}
    internal static XElement Didl(XElement obj){
        return new XElement(didl+"DIDL-Lite",new XAttribute(XNamespace.Xmlns+"dc",dc),new XAttribute(XNamespace.Xmlns+"upnp",upnp),
            new XAttribute(XNamespace.Xmlns+"r",r),obj);
    }
    public XElement Browse(string id,int offset=0,int count=100) {
        return room.Send("ContentDirectory","Browse","ObjectID",id,"BrowseFlag","BrowseDirectChildren","Filter","*",
            "StartingIndex",offset.ToString(),"RequestedCount",count.ToString(),"SortCriteria","");
    }
    static readonly Dictionary<string,string> categories=new Dictionary<string,string>{
        {"A:ARTIST",Lang.T("参与表演者")},{"A:ALBUMARTIST",Lang.T("艺术家")},{"A:ALBUM",Lang.T("专辑")},{"A:GENRE",Lang.T("流派")},
        {"A:COMPOSER",Lang.T("作曲家")},{"A:TRACKS",Lang.T("全部歌曲")},{"A:PLAYLISTS",Lang.T("导入的播放列表")},
        {"R:0/0",Lang.T("电台")},{"R:0/1",Lang.T("广播节目")}
    };
    public List<Entry> Read(string id) {
        if(id=="sources")return new List<Entry>{
            new Entry{Id="A:",Title=Lang.T("音乐库"),Subtitle=Lang.T("艺术家、专辑、歌曲与导入的歌单"),Folder=true,Length=Lang.T("浏览")},
            new Entry{Id="S:",Title=Lang.T("共享文件夹"),Subtitle=Lang.T("已添加到 Sonos 的音乐目录"),Folder=true,Length=Lang.T("浏览")},
            new Entry{Id="R:0",Title=Lang.T("网络电台"),Subtitle=Lang.T("Sonos 中保存的电台和节目"),Folder=true,Length=Lang.T("浏览")},
            new Entry{Id="AI:",Title=Lang.T("线路输入"),Subtitle=Lang.T("音箱的音频输入接口"),Folder=true,Length=Lang.T("浏览")},
            new Entry{Id="web",Title=Lang.T("在线音乐服务"),Subtitle=Lang.T("在 Sonos 网页播放器中查找更多内容"),Shortcut=true,Length=Lang.T("打开 ↗")}
        };
        var rows=new List<Entry>();
        int offset=0;
        do {
            var page=Browse(id,offset);
            int count=(int)page.Element("NumberReturned");
            if(count==0)break;
            var xml=XElement.Parse((string)page.Element("Result"));
            foreach(var e in xml.Elements()){
                var res=e.Element(didl+"res");
                var t=new Entry{Index=rows.Count+1,Id=(string)e.Attribute("id"),Parent=id,Update=(string)page.Element("UpdateID"),
                    Title=(string)e.Element(dc+"title")??Lang.T("未命名"),Art=(string)e.Element(upnp+"albumArtURI"),
                    Folder=e.Name.LocalName=="container",Kind=(string)e.Element(upnp+"class")??"",
                    Url=(string)res??"",Protocol=res==null?"":(string)res.Attribute("protocolInfo")??"",
                    Meta=(string)e.Element(r+"resMD")??"",Type=(string)e.Element(r+"type")??""};
                string translation;
                if(categories.TryGetValue(t.Id,out translation))t.Title=translation;
                t.Shortcut=t.Favorite && (t.Type=="shortcut" || t.Url=="");
                var artist=(string)e.Element(dc+"creator");var album=(string)e.Element(upnp+"album");
                var description=(string)e.Element(r+"description");
                t.Subtitle=string.Join("  ·  ",new[]{artist,album}.Where(x=>!string.IsNullOrWhiteSpace(x)));
                if(t.Favorite && t.Meta.StartsWith("<")){
                    try {
                        var inner=XElement.Parse(t.Meta);
                        t.Kind=(string)inner.Descendants(upnp+"class").FirstOrDefault()??t.Kind;
                    } catch(System.Xml.XmlException){}
                }
                if(t.Favorite){
                    string type=t.Shortcut?Lang.T("服务目录"):t.Kind.EndsWith("playlistContainer")?Lang.T("歌单"):t.Kind.EndsWith("musicArtist")?Lang.T("艺术家"):
                        t.Kind.EndsWith("musicAlbum")?Lang.T("专辑"):t.Direct?Lang.T("音源"):Lang.T("歌曲");
                    t.Subtitle=string.IsNullOrEmpty(description)?type:type+"  ·  "+description;
                }else if(t.List)t.Subtitle=Lang.T("Sonos 播放列表");
                else if(t.Subtitle=="")t.Subtitle=t.Folder?Lang.T("音乐库"):id=="AI:"?Lang.T("线路输入"):"Sonos";
                TimeSpan length;
                if(res!=null && TimeSpan.TryParse((string)res.Attribute("duration"),out length) && length.TotalSeconds>0)
                    t.Length=NativeTrack.Clock((int)length.TotalSeconds);
                else t.Length=t.Shortcut?Lang.T("目录 ↗"):t.Folder?Lang.T("浏览  ›"):t.Direct?Lang.T("直接播放"):"";
                if(string.IsNullOrWhiteSpace(t.Title))t.Title=Lang.T("未命名歌曲");
                // A queue row has a transient Q:0/N ID. Use the service's track ID
                // when copying it, otherwise Sonos saves an empty title.
                if(t.Meta=="" && t.Url.StartsWith("x-sonos-http:")) {
                    var match=Regex.Match(t.Url,@"^x-sonos-http:(.+)\.[^.?]+\?sid=(\d+)&flags=(\d+)&");
                    if(match.Success) {
                        int service=int.Parse(match.Groups[2].Value)*256+7;
                        string track="1003"+int.Parse(match.Groups[3].Value).ToString("x4")+match.Groups[1].Value;
                        var item=new XElement(didl+"item",new XAttribute("id",track),new XAttribute("parentID","-1"),new XAttribute("restricted","true"),
                            new XElement(dc+"title",t.Title),new XElement(upnp+"class",t.Kind),
                            new XElement(didl+"desc",new XAttribute("id","cdudn"),new XAttribute("nameSpace",r.NamespaceName),
                                "SA_RINCON"+service+"_X_#Svc"+service+"-0-Token"));
                        t.Meta=Didl(item).ToString(SaveOptions.DisableFormatting);
                    }
                }
                if(t.Meta=="" && t.Playable) {
                    var item=new XElement(e);
                    item.Name=didl+"item";
                    item.Elements(upnp+"albumArtURI").Remove();
                    if(item.Element(didl+"desc")==null)item.Add(new XElement(didl+"desc",new XAttribute("id","cdudn"),
                        new XAttribute("nameSpace",r.NamespaceName),"RINCON_AssociatedZPUDN"));
                    t.Meta=Didl(item).ToString(SaveOptions.DisableFormatting);
                }
                rows.Add(t);
            }
            offset+=count;
            if(offset>=(int)page.Element("TotalMatches"))break;
        }while(true);
        return rows;
    }

    public void PlayAt(int number){
        string queue="x-rincon-queue:"+room.Uuid+"#0";
        if(room.Uri!=queue)room.Set(queue,"");
        room.Call("Seek","Unit","TRACK_NR","Target",number.ToString());room.Play();
    }
    public int Enqueue(Entry entry,bool next){
        var response=room.Call("AddURIToQueue","EnqueuedURI",entry.Url,"EnqueuedURIMetaData",entry.Meta,
            "DesiredFirstTrackNumberEnqueued","0","EnqueueAsNext",next?"1":"0");
        if((int)response.Element("NumTracksAdded")<1)throw new Exception(Lang.T("音箱未能添加歌曲，请检查对应音乐服务。"));
        return (int)response.Element("FirstTrackNumberEnqueued");
    }
    public void Play(Entry entry,bool replace) {
        if(entry.Queue){PlayAt(entry.Index);return;}
        if(entry.Direct){room.Set(entry.Url,entry.Meta);room.Play();return;}
        // Append successfully before removing the previous queue.
        int first=Enqueue(entry,false);
        if(replace && first>1){
            var update=(string)Browse("Q:0",0,1).Element("UpdateID");
            room.Call("RemoveTrackRangeFromQueue","UpdateID",update,"StartingIndex","0","NumberOfTracks",(first-1).ToString());
            first=1;
        }
        PlayAt(first);
    }
    public void Move(Entry row,int target){
        // Target is the final one-based row. Zero removes it.
        if(row.Queue){
            if(target==0)room.Call("RemoveTrackRangeFromQueue","UpdateID",row.Update,
                "StartingIndex",(row.Index-1).ToString(),"NumberOfTracks","1");
            else room.Call("ReorderTracksInQueue","StartingIndex",(row.Index-1).ToString(),"NumberOfTracks","1",
                "InsertBefore",(target>row.Index?target:target-1).ToString(),"UpdateID",row.Update);
        } else if(row.SavedTrack)
            room.Call("ReorderTracksInSavedQueue","ObjectID",row.Parent,"UpdateID",row.Update,"TrackList",(row.Index-1).ToString(),
                "NewPositionList",target==0?"":(target-1).ToString());
    }
    public string Create(string name,Entry seed,bool saveQueue) {
        var response=saveQueue?room.Call("SaveQueue","Title",name,"ObjectID",""):
            room.Call("CreateSavedQueue","Title",name,"EnqueuedURI",seed==null?"":seed.Url,"EnqueuedURIMetaData",seed==null?"":seed.Meta);
        return (string)response.Element("AssignedObjectID");
    }
    public void AddToList(string id,Entry entry) {
        var update=(string)Browse(id,0,1).Element("UpdateID");
        room.Call("AddURIToSavedQueue","ObjectID",id,"UpdateID",update,"EnqueuedURI",entry.Url,"EnqueuedURIMetaData",entry.Meta,"AddAtIndex","4294967295");
    }
    public void Rename(Entry row,string name) {
        room.Send("ContentDirectory","UpdateObject","ObjectID",row.Id,
            "CurrentTagValue","<dc:title>"+System.Security.SecurityElement.Escape(row.Title)+"</dc:title>",
            "NewTagValue","<dc:title>"+System.Security.SecurityElement.Escape(name)+"</dc:title>");
    }
    public string Favorite(Entry row,string name) {
        var obj=new XElement(didl+"item",new XAttribute("id",row.Id),new XAttribute("parentID",row.Parent),new XAttribute("restricted","true"),
            new XElement(dc+"title",name),new XElement(didl+"res",new XAttribute("protocolInfo",row.Protocol),row.Url),
            new XElement(upnp+"class",row.Kind),new XElement(r+"type","instantPlay"),
            new XElement(r+"description",row.List?Lang.T("Sonos 播放列表"):row.Subtitle),new XElement(r+"resMD",row.Meta));
        if(!string.IsNullOrEmpty(row.Art))obj.Add(new XElement(upnp+"albumArtURI",row.Art));
        return (string)room.Send("ContentDirectory","CreateObject","ContainerID","FV:2","Elements",Didl(obj).ToString(SaveOptions.DisableFormatting)).Element("ObjectID");
    }
    public void Delete(string id){room.Send("ContentDirectory","DestroyObject","ObjectID",id);}
}
}
