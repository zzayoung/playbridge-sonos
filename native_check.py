import subprocess, threading, http.server, xml.etree.ElementTree as ET
uri,track,seconds,state="x-rincon-queue:Mock#0",3,52,"PLAYING"
mode,fade,sleep="NORMAL",0,""
titles=["清晨列车","潮汐来信","山间电台","远光灯","河岸漫步","雨落工作室","冬日长街","淡蓝色的岛","在云上","回到港口"]
artists=["晨光乐团","北岸三重奏","青山乐队","林间客","长河","白塔工作室","木棉","山岚","渡口","晚风"]
def browse(op):
    container=op.findtext("ObjectID")
    names={"Q:0":titles,"SQ:":["周末清晨","夜间散步"],"SQ:1":titles[:4],"SQ:2":titles[4:],"FV:2":["收藏单曲","音乐服务目录"]}.get(container,[])
    start,count=int(op.findtext("StartingIndex")),int(op.findtext("RequestedCount"))
    d=ET.Element("DIDL-Lite",{"xmlns":"urn:schemas-upnp-org:metadata-1-0/DIDL-Lite/","xmlns:dc":"http://purl.org/dc/elements/1.1/","xmlns:upnp":"urn:schemas-upnp-org:metadata-1-0/upnp/","xmlns:r":"urn:schemas-rinconnetworks-com:metadata-1-0/"})
    for i,title in enumerate(names[start:start+count],start+1):
        item=ET.SubElement(d,"container" if container=="SQ:" else "item",id=container+("" if container=="SQ:" else "/")+str(i),parentID=container,restricted="true")
        ET.SubElement(item,"dc:title").text=title
        ET.SubElement(item,"dc:creator").text=artists[i-1]
        ET.SubElement(item,"upnp:class").text="object.item.audioItem.musicTrack"
        if container=="FV:2" and i==2: ET.SubElement(item,"r:type").text="shortcut"
        else: ET.SubElement(item,"res",duration="0:0%d:%02d"%(3+i%3,i*11%60),protocolInfo="x-file-cifs:*:audio/flac:*").text="x-file-cifs://demo/"+str(i)+".flac"
    return {"TotalMatches":len(names),"UpdateID":7,"NumberReturned":len(d),"Result":ET.tostring(d,encoding="unicode")}
def clock():
    return "0:%02d:%02d"%(seconds//60,seconds%60)
class Mock(http.server.BaseHTTPRequestHandler):
    def log_message(self,*args): pass
    def do_POST(self):
        global uri,track,seconds,state,mode,fade,sleep
        msg=ET.fromstring(self.rfile.read(int(self.headers['Content-Length'])))
        op=msg.find('{*}Body')[0]
        action=op.tag.split('}')[1]
        args={}
        if action=='Browse':
            assert op.find('InstanceID') is None
            args=browse(op)
        elif action=='GetTransportSettings':args={'PlayMode':mode}
        elif action=='SetPlayMode':mode=op.findtext('NewPlayMode')
        elif action=='GetCrossfadeMode':args={'CrossfadeMode':fade}
        elif action=='SetCrossfadeMode':fade=int(op.findtext('CrossfadeMode'))
        elif action=='GetRemainingSleepTimerDuration':args={'RemainingSleepTimerDuration':sleep}
        elif action=='ConfigureSleepTimer':sleep=op.findtext('NewSleepTimerDuration')
        elif action=='AddURIToQueue':
            assert op.findtext('EnqueuedURI').startswith("x-file-cifs:")
            args={'FirstTrackNumberEnqueued':11,'NumTracksAdded':1}
        elif action=='GetVolume':args={'CurrentVolume':17}
        elif action=='GetMute':args={'CurrentMute':0}
        elif action=='GetMediaInfo':args={'CurrentURI':uri}
        elif action=='GetTransportInfo':args={'CurrentTransportState':state}
        elif action=='GetCurrentTransportActions':args={'Actions':'Set, Stop, Pause, Play, X_DLNA_SeekTime, Next, Previous'}
        elif action=='GetPositionInfo':
            args={'Track':track,'TrackDuration':'0:04:00','RelTime':clock(),'TrackURI':'x-file-cifs://demo/'+str(track)+'.flac' if uri.startswith('x-rincon-queue') else uri,'TrackMetaData':'<DIDL-Lite><item><title>山间电台</title><creator>青山乐队</creator><album>沿途风景</album></item></DIDL-Lite>'}
        elif action=='SetAVTransportURI':
            new=op.findtext("CurrentURI")
            if new.startswith(('http://','fail:')):
                assert state!='PLAYING', "takeover without pause"
            if new=="fail:before":self.send_error(503);return
            uri=new;state='STOPPED';track=1;seconds=0
        elif action=='Play':
            if uri=='fail:after': self.send_error(503);return
            state='PLAYING'
        elif action=='Pause':
            assert state=='PLAYING'
            state='PAUSED_PLAYBACK';seconds+=1
        elif action=='Previous':track-=1
        elif action=='Next':track+=1
        elif action=='Stop':state='STOPPED'
        elif action=='Seek':
            if op.findtext('Unit')=='REL_TIME':
                h,m,s=map(int,op.findtext('Target').split(':'));seconds=h*3600+m*60+s
            else:track=int(op.findtext('Target'))
        else:raise AssertionError(action)
        soap='{http://schemas.xmlsoap.org/soap/envelope/}'
        env=ET.Element(soap+'Envelope')
        response=ET.SubElement(ET.SubElement(env,soap+'Body'),op.tag+'Response')
        for k,v in args.items():ET.SubElement(response,k).text=str(v)
        data=ET.tostring(env)
        self.send_response(200);self.send_header('Content-Length',str(len(data)));self.end_headers();self.wfile.write(data)
with http.server.ThreadingHTTPServer(('127.0.0.1',1400),Mock) as server:
    threading.Thread(target=server.serve_forever,daemon=True).start()
    subprocess.run(['.\\NativeCheck.exe'],timeout=25,check=True)
    server.shutdown()
