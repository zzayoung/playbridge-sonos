package io.github.zzayoung.playbridge;

import java.io.*;
import java.net.*;
import java.nio.charset.StandardCharsets;
import java.util.*;
import org.xmlpull.v1.XmlPullParser;
import android.util.Xml;

final class Room {
    final InetAddress host;
    static boolean local(InetAddress ip){return ip instanceof Inet4Address && ip.isSiteLocalAddress();}
    Room(String ip) throws IOException {
        if(!ip.matches("\\d{1,3}(\\.\\d{1,3}){3}"))throw new IOException(L.t("请输入音箱的局域网 IPv4 地址"));
        host=InetAddress.getByName(ip);
        if(!local(host))throw new IOException(L.t("仅支持局域网 IPv4"));
    }
    static Set<String> discover() throws IOException {
        var ips=new LinkedHashSet<String>();
        try(var s=new DatagramSocket()){
            s.setSoTimeout(300);
            byte[] msg=("M-SEARCH * HTTP/1.1\r\nHOST: 239.255.255.250:1900\r\nMAN: \"ssdp:discover\"\r\nMX: 1\r\nST: urn:schemas-upnp-org:device:ZonePlayer:1\r\n\r\n").getBytes(StandardCharsets.US_ASCII);
            for(int n=0;n<2&&ips.isEmpty();n++){
                s.send(new DatagramPacket(msg,msg.length,InetAddress.getByName("239.255.255.250"),1900));
                long end=System.currentTimeMillis()+1250;
                var packet=new DatagramPacket(new byte[4096],4096);
                while(System.currentTimeMillis()<end){
                    try {
                        packet.setLength(4096);s.receive(packet);
                        if(local(packet.getAddress())&&new String(packet.getData(),0,packet.getLength(),StandardCharsets.US_ASCII).contains("ZonePlayer"))
                            ips.add(packet.getAddress().getHostAddress());
                    } catch(SocketTimeoutException timeout){}
                }
            }
        }
        return ips;
    }
    String request(String service,String action,String body) throws IOException {
        String path;
        switch(service){
            case "":path="/xml/device_description.xml";break;
            case "AVTransport":case "RenderingControl":path="/MediaRenderer/"+service+"/Control";break;
            case "ContentDirectory":path="/MediaServer/ContentDirectory/Control";break;
            case "ZoneGroupTopology":path="/ZoneGroupTopology/Control";break;
            default:throw new IOException(L.t("没有此服务"));
        }
        var c=(HttpURLConnection)new URL("http",host.getHostAddress(),1400,path).openConnection(Proxy.NO_PROXY);

        c.setInstanceFollowRedirects(false);c.setConnectTimeout(3500);c.setReadTimeout(7000);c.setUseCaches(false);
        try{
            if(!service.isEmpty()){
                String k="urn:schemas-upnp-org:service:"+service+":1";
                String doc="<s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\" s:encodingStyle=\"http://schemas.xmlsoap.org/soap/encoding/\"><s:Body><u:"+action+" xmlns:u=\""+k+"\">"+body+"</u:"+action+"></s:Body></s:Envelope>";
                c.setDoOutput(true);c.setRequestMethod("POST");
                c.setRequestProperty("Content-Type","text/xml; charset=\"utf-8\"");
                c.setRequestProperty("SOAPACTION","\""+k+"#"+action+"\"");
                byte[] data=doc.getBytes(StandardCharsets.UTF_8);c.setFixedLengthStreamingMode(data.length);
                try(OutputStream out=c.getOutputStream()){out.write(data);}
            }
            if(c.getResponseCode()!=200)throw new IOException("Sonos "+action+L.t(" 失败 (")+c.getResponseCode()+")");
            try(var in=c.getInputStream();var buf=new ByteArrayOutputStream()){
                byte[] block=new byte[16384];int n;
                while((n=in.read(block))!=-1)buf.write(block,0,n);
                return buf.toString("UTF-8");
            }
        }finally{c.disconnect();}
    }
    Map<String,String> av(String action,String...args) throws Exception {
        StringBuilder body=new StringBuilder("<InstanceID>0</InstanceID>");
        for(int i=0;i<args.length;i+=2){
            String v=args[i+1].replace("&","&amp;").replace("<","&lt;").replace(">","&gt;");
            body.append("<").append(args[i]).append(">").append(v).append("</").append(args[i]).append(">");
        }
        var p=Xml.newPullParser();
        String response;
        try{response=request("AVTransport",action,body.toString());}
        catch(IOException e){
            // A receiver can apply a transport change but close before sending its reply.
            // Read back the result before deciding whether restoration can continue.
            switch(action){
                case "GetTransportInfo":case "GetMediaInfo":case "GetPositionInfo":
                case "Seek":
                    var p0=av("GetPositionInfo");
                    if(args[3].equals(p0.get("TRACK_NR".equals(args[1])?"Track":"RelTime")))return Collections.emptyMap();
                    response=request("AVTransport",action,body.toString());break;
                case "GetCurrentTransportActions":
                    response=request("AVTransport",action,body.toString());break;
                case "SetAVTransportURI":if(args[1].equals(uri()))return Collections.emptyMap();throw e;
                case "Stop":if("STOPPED".equals(state()))return Collections.emptyMap();throw e;
                case "Pause":if("PAUSED_PLAYBACK".equals(state()))return Collections.emptyMap();throw e;
                case "Play":if("PLAYING".equals(state()))return Collections.emptyMap();throw e;
                default:throw e;
            }
        }
        p.setInput(new StringReader(response));
        Map<String,String> fields=new HashMap<>();
        while(p.next()!=XmlPullParser.END_DOCUMENT){
            if(p.getEventType()==XmlPullParser.START_TAG && p.getDepth()==4){
                String key=p.getName();fields.put(key,p.nextText());
            }
        }
        return fields;
    }
    void set(String uri,String meta) throws Exception {av("SetAVTransportURI","CurrentURI",uri,"CurrentURIMetaData",meta);}
    String uri() throws Exception {return av("GetMediaInfo").getOrDefault("CurrentURI","");}
    String state() throws Exception {return av("GetTransportInfo").get("CurrentTransportState");}
    void play() throws Exception {av("Play","Speed","1");}
}
