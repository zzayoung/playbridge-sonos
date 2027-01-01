'use strict';
const requests = new Map();
let serial = 0;
function native(op, args = {}) {
  const id = ++serial;
  return new Promise((resolve,reject) => {
    requests.set(id,{resolve,reject});
    const msg = JSON.stringify({id,op,language,...args});
    if (window.Android) Android.send(msg);
    else window.webkit.messageHandlers.bridge.postMessage(msg);
  });
}
window.complete = (id,value,error) => {
  const cb=requests.get(id);
  requests.delete(id);
  if(error) cb.reject(new Error(T(error))); else cb.resolve(value);
};
const xml = s => new DOMParser().parseFromString(s,'application/xml');
const all = (node,tag) => Array.from(node.getElementsByTagNameNS('*',tag));
const value = (node,tag) => {const el=all(node,tag)[0];return el?el.textContent:''};
const escapeXml = s => String(s).replace(/&/g,'&amp;').replace(/</g,'&lt;').replace(/>/g,'&gt;').replace(/"/g,'&quot;');
const didl = item => '<DIDL-Lite xmlns="urn:schemas-upnp-org:metadata-1-0/DIDL-Lite/" xmlns:dc="http://purl.org/dc/elements/1.1/" xmlns:upnp="urn:schemas-upnp-org:metadata-1-0/upnp/" xmlns:r="urn:schemas-rinconnetworks-com:metadata-1-0/">'+item+'</DIDL-Lite>';
const clock = s => [Math.floor(s/3600),Math.floor(s/60)%60,s%60].map(n=>String(n).padStart(2,'0')).join(':');
const seconds = t => Math.floor(t.split(':').reduce((n,v)=>n*60+Number(v),0))||0;
const AV='AVTransport', CD='ContentDirectory', RC='RenderingControl';
class Speaker {
  static async connect(ip) {
    const doc=xml(await native('request',{ip}));
    if(!value(doc,'deviceType').endsWith(':ZonePlayer:1'))throw Error(T('这个 IP 没有返回 Sonos 音箱信息'));
    const room=new Speaker();
    room.ip=ip;room.uuid=value(doc,'UDN').replace('uuid:','');
    room.name=value(doc,'roomName')||ip;
    room.model=value(doc,'modelName');
    return room;
  }
  async call(action,args={},service=AV) {
    const fields=service===AV||service===RC?{InstanceID:0,...args}:args;
    const body=Object.keys(fields).map(k=>'<'+k+'>'+escapeXml(fields[k])+'</'+k+'>').join('');
    const doc=xml(await native('request',{ip:this.ip,service,action,body}));
    if(value(doc,'errorCode')||all(doc,'parsererror').length)throw Error('Sonos '+action+T(' 失败 ')+value(doc,'errorCode'));
    return doc;
  }
  async snapshot() {
    const [p,s,v,m,cap]=await Promise.all([this.call('GetPositionInfo'),this.call('GetTransportInfo'),this.call('GetVolume',{Channel:'Master'},RC),this.call('GetMute',{Channel:'Master'},RC),this.call('GetCurrentTransportActions')]);
    const info=xml(value(p,'TrackMetaData')),url=value(p,'TrackURI');
    return {title:value(info,'title')||(url.includes('/playbridge/')?T('本机投送'):url.startsWith('x-rincon-stream:')?T('线路输入'):'Sonos'),artist:value(info,'creator'),url,
      index:+value(p,'Track'),playing:value(s,'CurrentTransportState')==='PLAYING',
      volume:+value(v,'CurrentVolume'),muted:/^(1|true)$/.test(value(m,'CurrentMute')),
      time:seconds(value(p,'RelTime')),duration:seconds(value(p,'TrackDuration')),actions:value(cap,'Actions')};
  }
  browse(id,offset=0,count=100) {
    return this.call('Browse',{ObjectID:id,BrowseFlag:'BrowseDirectChildren',Filter:'*',StartingIndex:offset,RequestedCount:count,SortCriteria:''},CD);
  }
  async list(parent) {
    const rows=[];
    do{
      const doc=await this.browse(parent,rows.length);
      if(!Number(value(doc,'NumberReturned')))break;
      const items=xml(value(doc,'Result')).documentElement.children;
      if(!items.length)break;
      for(const el of items){
        const res=all(el,'res')[0],url=value(el,'res'),id=el.getAttribute('id');
        const title=value(el,'title'),subtitle=value(el,'creator')||value(el,'description')||value(el,'album');
        const meta=value(el,'resMD')||didl(new XMLSerializer().serializeToString(el));
        rows.push({id,parent,url,meta,title,subtitle,folder:el.localName==='container',index:rows.length+1,update:value(doc,'UpdateID'),
          kind:value(xml(meta),'class')||value(el,'class'),protocol:res?res.getAttribute('protocolInfo')||'':'',
          direct:/^(x-rincon-stream|x-sonos-htastream|x-rincon-mp3radio|x-sonosapi-[^:]+):/.test(url)});
      }
      if(rows.length>=Number(value(doc,'TotalMatches')))break;
    }while(true);
    return rows;
  }
  set(url,meta=''){return this.call('SetAVTransportURI',{CurrentURI:url,CurrentURIMetaData:meta})}
  async enqueue(row,next=false){
    const d=await this.call('AddURIToQueue',{EnqueuedURI:row.url,EnqueuedURIMetaData:row.meta,DesiredFirstTrackNumberEnqueued:0,EnqueueAsNext:next?1:0});
    if(!+value(d,'NumTracksAdded'))throw Error(T('音箱未能添加歌曲'));
    return +value(d,'FirstTrackNumberEnqueued');
  }
  async play(row) {
    if(row.direct)await this.set(row.url,row.meta);
    else{
      const n=row.parent==='Q:0'?row.index:await this.enqueue(row);
      const uri='x-rincon-queue:'+this.uuid+'#0';
      if(value(await this.call('GetMediaInfo'),'CurrentURI')!==uri)await this.set(uri);
      await this.call('Seek',{Unit:'TRACK_NR',Target:n});
    }
    await this.call('Play',{Speed:1});
  }
  move(row,to) {
    const base={UpdateID:row.update};
    if(row.parent==='Q:0')return to?
      this.call('ReorderTracksInQueue',{StartingIndex:row.index-1,NumberOfTracks:1,InsertBefore:to>row.index?to:to-1,...base}):
      this.call('RemoveTrackRangeFromQueue',{...base,StartingIndex:row.index-1,NumberOfTracks:1});
    return this.call('ReorderTracksInSavedQueue',{ObjectID:row.parent,...base,TrackList:row.index-1,NewPositionList:to?to-1:''});
  }
  async addTo(id,row) {
    return this.call('AddURIToSavedQueue',{ObjectID:id,UpdateID:value(await this.browse(id,0,1),'UpdateID'),EnqueuedURI:row.url,EnqueuedURIMetaData:row.meta,AddAtIndex:4294967295});
  }
  favorite(row) {
    const e=escapeXml;
    const item='<item id="'+e(row.id)+'" parentID="'+e(row.parent)+'" restricted="true"><dc:title>'+e(row.title)+'</dc:title><res protocolInfo="'+e(row.protocol)+'">'+e(row.url)+'</res><upnp:class>'+e(row.kind)+'</upnp:class><r:type>instantPlay</r:type><r:description>'+e(row.subtitle)+'</r:description><r:resMD>'+e(row.meta)+'</r:resMD></item>';
    return this.call('CreateObject',{ContainerID:'FV:2',Elements:didl(item)},CD);
  }
}
