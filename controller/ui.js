'use strict';
const $=id=>document.getElementById(id);
const buttons=(selector,fn)=>document.querySelectorAll(selector).forEach(b=>b.onclick=()=>run(()=>fn(b)));
const show=(id,on)=>$(id).hidden=!on;
let room,rooms=[],page='home',path=[],rows=[],recent=[],track,platform,casting=false,waiting=false,polling=false,loading=0,adjusting=false;
const message=t=>{$('message').textContent=t;show('message',!!t)};
async function run(fn){
  if(waiting)return;
  waiting=true;message('');
  try{await fn()}catch(e){message(e.message)}finally{waiting=false}
}
function button(label,fn){
  const b=document.createElement('button');
  b.textContent=label;b.onclick=fn;return b;
}
function ask(question,choices,initial=null) {
  return new Promise(resolve=>{
    function close(v){show('mask',false);resolve(v)}
    $('question').textContent=question;
    show('answer',initial!==null);
    $('answer').value=initial||'';
    $('options').textContent='';
    for(const [label,v] of choices)$('options').append(button(label,()=>close(initial===null?v:$('answer').value.trim())));
    $('cancel').onclick=()=>close(null);show('mask',true);
    if(initial!==null)$('answer').focus();
  });
}
const ok=q=>ask(q,[[T('确定'),true]]);
const textInput=(q,t='')=>ask(q,[[T('确定'),true]],t);
function updateCast(s){
  casting=!!s.active;
  for(const id of ['scan','room','add','group','format','resume'])$(id).disabled=casting;
  $('start').disabled=(!room&&!casting)||!!s.busy;
  $('start').textContent=s.busy?T('正在连接…'):casting?T('停止投送'):platform==='ios'?T('打开系统广播'):T('开始投送');
  show('stop',casting&&page!=='cast');
  $('detail').textContent=T(s.note||'');
  if(s.error)message(T(s.error));
  $('state').textContent=casting?(s.rate?s.rate+' Mbps':T('投送中')):!room?T('未连接'):track&&track.playing?T('正在播放'):T('已连接');
    for(const id of ['group','save','clear','shuffle','repeat','fade','sleep','refresh'])$(id).disabled=!room||casting;
  $('target').textContent=room?room.name+' · '+room.model:T('请先选择音箱');
}
async function poll(){
  if(polling||document.hidden)return;
  polling=true;
  try{
    const s=await native('status');updateCast(s);
    const r=room;if(!r)return;
    if(s.busy)return;
    const t=await r.snapshot();if(room!==r)return;
    track=t;
    if(!adjusting){$('volume').value=t.volume;$('level').textContent=t.volume}
    $('mute').textContent=t.muted?T('取消静音'):T('静音');
    $('volume').disabled=$('mute').disabled=false;
    if(!casting)$('state').textContent=t.playing?T('正在播放'):T('已连接');
    $('song').textContent=t.title;$('artist').textContent=t.artist||room.name;
    if(!$('seek').matches(':active')){
      $('seek').max=t.duration;$('seek').value=t.time;
      $('elapsed').textContent=clock(t.time).slice(t.duration>=3600?0:3);
      $('length').textContent=clock(t.duration).slice(t.duration>=3600?0:3);
    }
    show('progress',t.duration>0);
    $('seek').disabled=casting||!t.actions.includes('Seek');
    $('play').textContent=t.playing?T('暂停'):T('播放');$('play').dataset.action=t.playing?'Pause':'Play';
    for(const b of document.querySelectorAll('[data-action]'))b.disabled=casting||!t.actions.includes(b.dataset.action);
    if(t.playing&&t.url&&!t.url.includes('/playbridge/')&&(!recent.length||recent[0].url!==t.url)){
      const hit=rows.find(a=>a.url===t.url);
      recent=[hit||{...t,subtitle:t.artist,meta:'',direct:t.url.startsWith('x-rincon-stream:')},...recent.filter(a=>a.url!==t.url)].slice(0,50);
    }
    for(const b of $('rows').children)b.classList.toggle('current',b.dataset.url===t.url&&Number(b.dataset.n)===t.index);
  }catch(e){if(!casting)$('state').textContent=T('连接重试中')}finally{polling=false}
}
async function find(ip) {
  $('state').textContent=T('正在搜索…');
  const last=localStorage.getItem('speaker');
  const found=ip?[ip]:await native('discover');
  if(last&&!ip&&!found.includes(last))found.unshift(last);
  const list=(await Promise.all(found.map(a=>Speaker.connect(a).catch(()=>null)))).filter(Boolean);
  if(!list.length){$('state').textContent=room?T('已连接'):T('未连接');throw Error(T('未找到音箱，请检查本地网络权限，或输入音箱的局域网 IPv4 地址。'))}
  rooms=list;$('room').textContent='';
  for(const r of list)$('room').add(new Option(r.name+' · '+r.model,r.ip));
  await select(list.find(r=>r.ip===last)||list[0]);
}
async function select(r){
  $('room').value=r.ip;room=r;localStorage.setItem('speaker',r.ip);
  track=null;recent=[];rows=[];$('rows').textContent='';$('song').textContent=r.name;$('artist').textContent='';
  $('volume').disabled=$('mute').disabled=true;
  await poll();await navigate(page);
}
async function navigate(next){
  page=next;
  show('home',page==='home');show('nav',page!=='home');show('cast',page==='cast');
  show('music',!['cast','home'].includes(page));show('tabs',page==='sonos');
  show('stop',casting&&page!=='cast');window.scrollTo(0,0);
  if(page==='home')return;
  $('title').textContent=document.querySelector('#cards [data-mode="'+page+'"] strong').textContent;
  if(page==='cast')return;
  if(!room){message(T('请先选择音箱，或输入音箱 IP'));}
  const base=page==='cloud'?['cloud',T('网易云 · 音箱收藏')]:page==='line'?['AI:',T('线路输入')]:['Q:0',T('播放队列')];
  path=[base];await loadList();
  if(room)await playbackModes();
}
async function loadList(){
  const id=path[path.length-1][0],r=room,version=++loading;
  $('filter').value='';$('heading').textContent=path[path.length-1][1];
  show('back',path.length>1);show('save',id==='Q:0'||id==='SQ:');show('clear',id==='Q:0');
  $('save').textContent=id==='Q:0'?T('保存队列'):T('新建歌单');
  for(const b of document.querySelectorAll('[data-id]'))b.classList.toggle('active',b.dataset.id===path[0][0]);
  $('rows').textContent=r?T('正在读取…'):T('请先选择音箱');rows=[];
  if(!r)return;
  try{
    const data=id==='sources'?[['A:',T('音乐库')],['S:',T('共享文件夹')],['R:0',T('电台')]].map(([id,title])=>({id,title,folder:true})):
      id==='recent'?recent.slice():id==='cloud'?(await r.list('FV:2')).filter(a=>/[?&]sid=165(&|$)/.test(a.url)):await r.list(id);
    if(r!==room||version!==loading)return;
    rows=data;render();
  }catch(e){$('rows').textContent=T('读取失败，请刷新');throw e}
}
function render(){
  const q=$('filter').value.trim().toLowerCase();$('rows').textContent='';
  const frag=document.createDocumentFragment();
  for(const a of rows){
    if(!(a.title+' '+a.subtitle).toLowerCase().includes(q))continue;
    const div=document.createElement('div');div.className='row';div.dataset.url=a.url||'';div.dataset.n=a.index||0;
    const open=button(a.title||a.id,()=>run(async()=>{
      if(a.folder){path.push([a.id,a.title]);await loadList();return}
      if(!a.url)throw Error(T('该服务目录需要在 Sonos 中打开'));
      if(casting)throw Error(T('请先停止投送'));
      await room.play(a);await poll();
    }));
    if(a.subtitle){const small=document.createElement('small');small.textContent=a.subtitle;open.append(small)}
    div.append(open);
    if(a.parent){const more=button('•••',()=>run(()=>actions(a)));more.setAttribute('aria-label',a.title+T(' 更多'));div.append(more)}
    frag.append(div);
  }
  if(!frag.childNodes.length){const p=document.createElement('p');p.textContent=q?T('没有匹配项'):page==='line'?T('音箱未报告可用输入'):page==='cloud'?T('音箱中没有网易云收藏'):T('暂无内容');frag.append(p)}
  $('rows').append(frag);
}

async function actions(a){
  const options=[],queue=a.parent==='Q:0',list=a.parent==='SQ:',fav=a.parent==='FV:2';
  if(a.url&&!casting){
    if(a.folder)options.push([T('播放'),'play']);
    if(!queue&&!a.direct)options.push([T('下一首播'),'next'],[T('加入队列'),'add']);
    if(!a.direct&&!list)options.push([T('添加到歌单'),'save']);
    if(!fav)options.push([T('收藏到 Sonos'),'fav']);
  }
  if(queue||a.parent.startsWith('SQ:')&&!list){
    if(a.index>1)options.push([T('上移'),'up']);
    if(a.index<rows.length)options.push([T('下移'),'down']);
    options.push([T('移除'),'remove']);
  }
  if(list||fav)options.push([T('重命名'),'rename'],[T('删除'),'delete']);
  if(!options.length)throw Error(T('暂无可用操作'));
  switch(await ask(a.title,options)){
    case 'play':await room.play(a);break;
    case 'next':await room.enqueue(a,true);break;
    case 'add':await room.enqueue(a);break;
    case 'fav':await room.favorite(a);break;
    case 'save':{
      const list=await ask(T('选择歌单'),(await room.list('SQ:')).map(l=>[l.title,l.id]));
      if(list)await room.addTo(list,a);break;
    }
    case 'up':await room.move(a,a.index-1);break;
    case 'down':await room.move(a,a.index+1);break;
    case 'remove':if(await ok(T('移除')+' “'+a.title+'”?'))await room.move(a,0);break;
    case 'delete':if(await ok(T('删除')+' “'+a.title+'”?'))await room.call('DestroyObject',{ObjectID:a.id},CD);break;
    case 'rename':{
      const name=await textInput(T('重命名'),a.title);
      const tag=t=>'<dc:title>'+escapeXml(t)+'</dc:title>';
      if(name)await room.call('UpdateObject',{ObjectID:a.id,CurrentTagValue:tag(a.title),NewTagValue:tag(name)},CD);break;
    }
    default:return;
  }
  await loadList();
}
let mode='NORMAL',fade=false;
async function playbackModes(){
  const r=room;
  const [m,f]=await Promise.all([r.call('GetTransportSettings'),r.call('GetCrossfadeMode')]);
  if(r!==room)return;
  mode=value(m,'PlayMode');fade=value(f,'CrossfadeMode')==='1';
  $('shuffle').textContent=mode.startsWith('SHUFFLE')?T('随机 ✓'):T('随机');
  $('repeat').textContent=mode.endsWith('ONE')?T('单曲循环'):['SHUFFLE','REPEAT_ALL'].includes(mode)?T('列表循环'):T('顺序');
  $('fade').textContent=fade?T('淡入淡出 ✓'):T('淡入淡出');
}
for(const k of ['shuffle','repeat','fade'])$(k).onclick=()=>run(async()=>{
  if(k==='fade')await room.call('SetCrossfadeMode',{CrossfadeMode:fade?0:1});
  else{
    const random=mode.startsWith('SHUFFLE')!==(k==='shuffle');
    const cycle=(mode.endsWith('ONE')?2:['SHUFFLE','REPEAT_ALL'].includes(mode)?1:0)+(k==='repeat'?1:0);
    await room.call('SetPlayMode',{NewPlayMode:(random?['SHUFFLE_NOREPEAT','SHUFFLE','SHUFFLE_REPEAT_ONE']:['NORMAL','REPEAT_ALL','REPEAT_ONE'])[cycle%3]});
  }
  await playbackModes();
});
$('sleep').onclick=()=>run(async()=>{
  const min=await ask(T('定时停止'),[15,30,45,60,90,120,0].map(n=>[n?n+T(' 分钟'):T('关闭定时'),n]));
  if(min!==null){await room.call('ConfigureSleepTimer',{NewSleepTimerDuration:min?clock(min*60):''});$('sleep').textContent=min?min+T(' 分钟'):T('定时')}
});
$('group').onclick=()=>run(async()=>{
  if(!room)throw Error(T('请先连接音箱'));
  const doc=xml(value(await room.call('GetZoneGroupState',{},'ZoneGroupTopology'),'ZoneGroupState'));
  const choices=[];
  for(const g of all(doc,'ZoneGroup')){
    const members=all(g,'ZoneGroupMember').filter(m=>m.getAttribute('Invisible')!=='1');
    if(members.some(m=>m.getAttribute('UUID')===room.uuid)){
      if(members.length>1)choices.push([T('退出分组'),'leave']);
    }else if(members.length)choices.push([T('加入 ')+members.map(m=>m.getAttribute('ZoneName')).join('、'),g.getAttribute('Coordinator')]);
  }
  if(!choices.length)throw Error(T('未发现其他可分组的房间'));
  const target=await ask(T('更改播放分组'),choices);
  if(!target||!await ok(T('分组会改变当前音源，继续？')))return;
  if(target==='leave')await room.call('BecomeCoordinatorOfStandaloneGroup');else await room.set('x-rincon:'+target);
});
$('save').onclick=()=>run(async()=>{
  const queue=path[0][0]==='Q:0',name=await textInput(T('歌单名称'));
  if(!name)return;
  if(queue)await room.call('SaveQueue',{Title:name,ObjectID:''});
  else await room.call('CreateSavedQueue',{Title:name,EnqueuedURI:'',EnqueuedURIMetaData:''});
  await loadList();
});
$('clear').onclick=()=>run(async()=>{if(await ok(T('清空音箱队列并停止队列播放？'))){await room.call('RemoveAllTracksFromQueue');await loadList()}});
$('refresh').onclick=()=>run(loadList);
$('back').onclick=()=>run(async()=>{path.pop();await loadList()});
$('filter').oninput=render;
buttons('[data-mode]',b=>navigate(b.dataset.mode));
buttons('[data-id]',b=>{path=[[b.dataset.id,b.textContent]];return loadList()});
buttons('[data-action]',async b=>{const cmd=b.dataset.action;await room.call(cmd,cmd==='Play'?{Speed:1}:{});await poll()});
$('volume').oninput=()=>{adjusting=true;$('level').textContent=$('volume').value};
$('volume').onchange=async()=>{
  try{await room.call('SetVolume',{Channel:'Master',DesiredVolume:$('volume').value},RC)}catch(e){message(e.message)}finally{adjusting=false;await poll()}
};
$('seek').onchange=()=>run(()=>room.call('Seek',{Unit:'REL_TIME',Target:clock(+$('seek').value)}));
$('mute').onclick=()=>run(async()=>{await room.call('SetMute',{Channel:'Master',DesiredMute:track.muted?0:1},RC);await poll()});
$('room').onchange=()=>run(()=>select(rooms[$('room').selectedIndex]));
$('scan').onclick=()=>run(()=>find());
$('add').onclick=()=>run(async()=>{const ip=await textInput(T('音箱的局域网 IPv4 地址'));if(ip)await find(ip)});
$('start').onclick=$('stop').onclick=()=>run(async()=>{
  if(!casting&&track&&track.playing&&track.url.includes('/playbridge/')&&!await ok(T('已有其他设备在投送。确认接管音箱？')))return;
  if(casting)await native('stop');
  else await native('start',{ip:room.ip,flac:$('format').value==='flac',resume:$('resume').checked});
  await poll();
});
window.goBack=()=>{
  if(!$('mask').hidden)$('cancel').click();
  else if(page!=='home'&&page!=='cast'&&path.length>1)$('back').click();
  else if(page!=='home')run(()=>navigate('home'));
  else return false;
  return true;
};
run(async()=>{
  platform=await native('platform');
  $('castName').textContent=platform==='mac'?T('Mac 投送'):T('手机投送');
  $('hint').textContent={
    android:T('系统会请求录音和投屏权限。仅采集允许共享的媒体与游戏声音，不使用麦克风。部分应用会输出静音。'),
    ios:T('在系统广播中选择 PlayBridge。仅转发 App 音频，不保存屏幕或麦克风内容。部分 App 不允许分享。请在控制中心结束广播。'),
    mac:T('首次使用请允许屏幕与系统音频录制。仅转发本机音频，不保存画面。')
  }[platform];
  if(platform==='android')$('format').options[0].textContent='FLAC · 16 bit';
  await poll();setInterval(poll,2400);
  await find();
});
