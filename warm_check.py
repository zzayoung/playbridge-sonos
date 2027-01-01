import threading, subprocess, http.client, http.server, xml.etree.ElementTree as ET
from urllib.parse import urlparse
import numpy as np
before='x-rincon-queue:TEST#0'
uri=before
track='26'
when='0:01:13'
state='PLAYING'
recv=[]
def download(url):
    parsed=urlparse(url)
    h=http.client.HTTPConnection(parsed.netloc,timeout=4)
    h.request("GET",parsed.path)
    stream=h.getresponse()
    assert stream.status==200
    recv.append((url.split('.')[-1],stream.read()))
    h.close()
class Mock(http.server.BaseHTTPRequestHandler):
    def log_message(self,*args): pass
    def do_POST(self):
        global uri,track,when,state
        msg=ET.fromstring(self.rfile.read(int(self.headers['Content-Length'])))
        op=msg.find('{*}Body')[0]
        action=op.tag.split('}')[1]
        assert op.findtext('InstanceID')=='0'
        args={}
        if action=='GetMediaInfo':args={'CurrentURI':uri}
        elif action=='GetTransportInfo':args={'CurrentTransportState':state}
        elif action=='GetCurrentTransportActions':args={'Actions':'Play, Stop, Pause, Next, Previous, X_DLNA_SeekTime'}
        elif action=='GetPositionInfo':args={'Track':track,'RelTime':when,'TrackDuration':'0:04:00','TrackURI':uri}
        elif action=='Pause':state='PAUSED_PLAYBACK'
        elif action=='SetAVTransportURI':
            if op.findtext('CurrentURI').startswith('http://'):assert state=='PAUSED_PLAYBACK'
            uri=op.findtext('CurrentURI')
            state='STOPPED';track='1';when='0:00:00'
        elif action=='Play':
            state='PLAYING'
            if uri.startswith('http://'):threading.Thread(target=download,args=(uri,)).start()
            if uri==before:assert (track,when)==('26','0:01:13')
        elif action=='Stop':state='STOPPED'
        elif action=='Seek':
            if op.findtext('Unit')=='REL_TIME':when=op.findtext('Target')
            else:track=op.findtext('Target')
        else:raise AssertionError(action)
        soap='{http://schemas.xmlsoap.org/soap/envelope/}'
        env=ET.Element(soap+'Envelope')
        response=ET.SubElement(ET.SubElement(env,soap+'Body'),op.tag+'Response')
        for k,v in args.items():ET.SubElement(response,k).text=v
        data=ET.tostring(env)
        self.send_response(200);self.send_header('Content-Length',str(len(data)));self.end_headers();self.wfile.write(data)
server=http.server.ThreadingHTTPServer(('127.0.0.1',1400),Mock)
threading.Thread(target=server.serve_forever,daemon=True).start()
subprocess.run(['.\\warmcheck.exe'],timeout=42,check=True)
server.shutdown()
assert uri=='other:source' and len(recv)==2
for mode,data in recv:
    p=subprocess.run(['ffmpeg.exe','-loglevel','error','-i','pipe:0','-f','f32le','-'],input=data,stdout=subprocess.PIPE,check=True)
    samples=np.frombuffer(p.stdout,np.float32).reshape(-1,2)
    peak=np.max(np.abs(samples[:,0]))
    start=np.where(np.abs(samples[:,0])>0.0005)[0][0]/48000
    hz=round(np.argmax(np.abs(np.fft.rfft(samples[:,0],n=48000*3)))/3)
    print(mode, "rate=48000 length", len(samples)/48000, "pulse start",start,"peak",peak,"frequency",hz)
    assert abs(start-(2.2 if mode=="wav" else 2))<0.01
    assert abs(peak-0.18)<0.001 and hz==700
print("PASS playback + 200 ms PCM lead-in, unmodified FLAC level, resume")
