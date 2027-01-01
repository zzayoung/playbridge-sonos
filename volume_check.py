from http.server import BaseHTTPRequestHandler,ThreadingHTTPServer
import threading,subprocess,xml.etree.ElementTree as E
volume=11
mute=0
changes=[]
class Fake(BaseHTTPRequestHandler):
    def log_message(self,*a):pass
    def do_POST(self):
        global volume,mute
        if self.path!='/MediaRenderer/RenderingControl/Control':
            self.rfile.read(int(self.headers["Content-Length"]));self.send_error(503);return
        assert self.path=='/MediaRenderer/RenderingControl/Control'
        soap='{http://schemas.xmlsoap.org/soap/envelope/}'
        op=E.fromstring(self.rfile.read(int(self.headers['Content-Length']))).find(soap+'Body')[0]
        action=op.tag.split('}')[1]
        assert self.headers['SOAPACTION']=='"urn:schemas-upnp-org:service:RenderingControl:1#'+action+'"'
        assert op.findtext('InstanceID')=='0' and op.findtext('Channel')=='Master'
        env=E.Element(soap+'Envelope')
        reply=E.SubElement(E.SubElement(env,soap+'Body'),op.tag+'Response')
        if action=='GetMute':E.SubElement(reply,'CurrentMute').text=str(mute)
        elif action=='GetVolume':E.SubElement(reply,'CurrentVolume').text=str(volume)
        elif action=='SetVolume':
            volume=int(op.findtext('DesiredVolume')); changes.append(('v',volume))
        elif action=='SetMute':
            mute=int(op.findtext('DesiredMute'));changes.append(('m',mute))
        else:raise AssertionError(action)
        data=E.tostring(env)
        self.send_response(200);self.send_header("Content-Length",str(len(data)));self.end_headers();self.wfile.write(data)
with ThreadingHTTPServer(('127.0.0.1',1400),Fake) as server:
    threading.Thread(target=server.serve_forever,daemon=True).start()
    subprocess.run(['.\\VolumeCheck.exe'],check=True,timeout=20)
    server.shutdown()
print('writes',changes)
assert changes==[('v',12),('v',11),('v',19),('m',1),('m',0),('v',26),('m',1),('v',0),('v',100)]
