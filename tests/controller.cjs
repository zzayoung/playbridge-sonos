// Run with Node 20+, playwright-core installed and CHROME set to a Chromium binary.
const {chromium}=require('playwright-core');
const assert=require('node:assert/strict');
const {pathToFileURL}=require('node:url');
const {resolve}=require('node:path');
(async()=>{
 const browser=await chromium.launch({executablePath:process.env.CHROME});
 try{
  for(const locale of ['zh-CN','zh-TW','en','ja','ko','fr','es','de','pt-BR'])for(const [platform,width,height] of [['android',360,740],['ios',390,844],['mac',1100,730]]){
   const page=await browser.newPage({locale,viewport:{width,height}});
   const errors=[];
   page.on('pageerror',e=>errors.push(e.message));
   await page.addInitScript(platform=>{
     window.writes=[];
     const reply=(s)=>{
       const {id,op,action}=JSON.parse(s);
       const data={
         GetVolume:'<CurrentVolume>17</CurrentVolume>',GetMute:'<CurrentMute>0</CurrentMute>',
         GetPositionInfo:'<Track>2</Track><RelTime>0:00:42</RelTime><TrackDuration>0:03:59</TrackDuration><TrackMetaData>&lt;item&gt;&lt;title&gt;沿途风景&lt;/title&gt;&lt;/item&gt;</TrackMetaData>',
         GetTransportInfo:'<CurrentTransportState>PLAYING</CurrentTransportState>',
         GetCurrentTransportActions:'<Actions>Previous,Next,Seek,Pause,Stop</Actions>',
         GetTransportSettings:'<PlayMode>NORMAL</PlayMode>', GetCrossfadeMode:'<CrossfadeMode>0</CrossfadeMode>',
         Browse:'<NumberReturned>1</NumberReturned><TotalMatches>1</TotalMatches><Result>&lt;DIDL-Lite&gt;&lt;item id="song"&gt;&lt;title&gt;测试单曲&lt;/title&gt;&lt;res&gt;test?sid=165&amp;amp;sn=1&lt;/res&gt;&lt;/item&gt;&lt;/DIDL-Lite&gt;</Result>'
       };
       if(action&&!data[action]||op==='start'||op==='stop')writes.push(action||op);
       const out=op==='platform'?platform:op==='discover'?['192.168.0.2']:op==='status'?{active:false}:
        '<reply>'+(action?data[action]||'':'<deviceType>urn:schemas-upnp-org:device:ZonePlayer:1</deviceType><roomName>Studio</roomName><modelName>Sonos Play:5</modelName><UDN>uuid:Mock</UDN>')+'</reply>';
       setTimeout(()=>complete(id,out,''),1);
     };
     if(platform==='android')window.Android={send:reply};else window.webkit={messageHandlers:{bridge:{postMessage:reply}}};
   },platform);
   page.setDefaultTimeout(3500);
   await page.goto(pathToFileURL(resolve(__dirname,'../controller/index.html')).href);
   await page.waitForFunction(()=>document.querySelector('#level').textContent==='17'&&!waiting);
   assert.equal(await page.getAttribute('html','lang'),locale);for(const key of ['cast','sonos','cloud','line']){
    await page.click('#cards [data-mode="'+key+'"]');
    await page.waitForFunction(()=>!waiting);
    assert(await page.locator(key==='cast'?'#cast':'#music').isVisible());
    assert(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth));
    if(key!=='cast')assert.match(await page.innerText('#rows'),/测试单曲/);
    await page.click('[data-mode=home]');
   }
   assert.deepEqual(await page.evaluate(()=>writes),[]);
   await page.click('[data-mode=sonos]');await page.waitForFunction(()=>!waiting);
   await page.click('#play');await page.waitForFunction(()=>!waiting);
   assert.deepEqual(await page.evaluate(()=>writes),['Pause']);
   assert.deepEqual(errors,[]);console.log('PASS',locale,platform,width,'volume, four pages, no write on navigation, explicit pause');
   await page.close();
  }
 }finally{await browser.close()}
})().catch(e=>{console.error(e);process.exitCode=1})
