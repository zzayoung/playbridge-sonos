package io.github.zzayoung.playbridge;

import android.app.*;
import android.content.*;
import android.content.pm.ServiceInfo;
import android.media.*;
import android.media.projection.*;
import android.os.*;
import java.io.*;
import java.net.*;
import java.nio.charset.StandardCharsets;
import java.util.*;
import java.util.concurrent.*;
import java.util.concurrent.atomic.*;

public class Cast extends Service {
    static volatile boolean active,busy;
    static volatile String rate="",note="";
    static final AtomicReference<String> error=new AtomicReference<>("");
    private volatile boolean done;
    private ServerSocket server;
    private Room room;
    private MediaProjection projection;
    private AudioRecord audio;
    private String url,path,old,meta;
    private boolean paused,flac,resume;
    private Map<String,String> position=Collections.emptyMap();
    private final AtomicLong sent=new AtomicLong();
    private final Map<Socket,BlockingQueue<short[]>> readers=new ConcurrentHashMap<>();
    private final ExecutorService workers=Executors.newCachedThreadPool();

    @Override public IBinder onBind(Intent i){return null;}
    @Override public int onStartCommand(Intent i,int flags,int id){
        if(i==null||"STOP".equals(i.getAction())){
            done=true;if(!active)stopSelf();return START_NOT_STICKY;
        }
        if(active)return START_NOT_STICKY;
        var manager=getSystemService(NotificationManager.class);
        manager.createNotificationChannel(new NotificationChannel("audio",L.t("音频投送"),NotificationManager.IMPORTANCE_LOW));
        var stop=PendingIntent.getService(this,1,new Intent(this,Cast.class).setAction("STOP"),PendingIntent.FLAG_IMMUTABLE);
        var open=PendingIntent.getActivity(this,2,new Intent(this,Main.class),PendingIntent.FLAG_IMMUTABLE);
        var notice=new Notification.Builder(this,"audio").setSmallIcon(R.drawable.bridge).setContentTitle(L.t("PlayBridge 正在投送应用声音"))
            .setContentIntent(open).setOngoing(true).addAction(new Notification.Action.Builder(null,L.t("停止投送"),stop).build()).build();
        startForeground(1,notice,ServiceInfo.FOREGROUND_SERVICE_TYPE_MEDIA_PROJECTION);
        active=busy=true;note=L.t("正在连接音箱…");flac=i.getBooleanExtra("flac",true);resume=i.getBooleanExtra("resume",true);
        new Thread(()->run(i),"Sonos session").start();
        return START_NOT_STICKY;
    }
    @Override public void onDestroy(){done=true;super.onDestroy();}
    private void run(Intent intent) {
        boolean failed=true;
        try{
            room=new Room(intent.getStringExtra("ip"));
            projection=getSystemService(MediaProjectionManager.class).getMediaProjection(Activity.RESULT_OK,intent.getParcelableExtra("consent"));
            projection.registerCallback(new MediaProjection.Callback(){@Override public void onStop(){done=true;}},new Handler(Looper.getMainLooper()));
            var config=new AudioPlaybackCaptureConfiguration.Builder(projection)
                .addMatchingUsage(AudioAttributes.USAGE_MEDIA).addMatchingUsage(AudioAttributes.USAGE_GAME)
                .addMatchingUsage(AudioAttributes.USAGE_UNKNOWN).build();
            var fmt=new AudioFormat.Builder().setEncoding(AudioFormat.ENCODING_PCM_16BIT).setChannelMask(AudioFormat.CHANNEL_IN_STEREO).setSampleRate(48000).build();
            int min=AudioRecord.getMinBufferSize(48000,AudioFormat.CHANNEL_IN_STEREO,AudioFormat.ENCODING_PCM_16BIT);
            audio=new AudioRecord.Builder().setAudioFormat(fmt).setBufferSizeInBytes(Math.max(min*2,19200)).setAudioPlaybackCaptureConfig(config).build();
            audio.startRecording();
            if(audio.getRecordingState()!=AudioRecord.RECORDSTATE_RECORDING)throw new IOException(L.t("未能开始音频采集"));
            try(var route=new DatagramSocket()){
                route.connect(room.host,1400);
                var local=route.getLocalAddress();
                server=new ServerSocket(0,5,local);
                path="/playbridge/"+UUID.randomUUID()+(flac?".flac":".wav");
                url="http://"+local.getHostAddress()+":"+server.getLocalPort()+path;
            }
            workers.execute(this::accept);
            workers.execute(this::record);
            var media=room.av("GetMediaInfo");
            old=media.getOrDefault("CurrentURI","");meta=media.getOrDefault("CurrentURIMetaData","");
            if(old.startsWith("x-rincon:"))throw new IOException(L.t("请选择分组主音箱"));
            String state=room.state();
            if("TRANSITIONING".equals(state))throw new IOException(L.t("音箱正在切歌，请稍后重试"));
            if(done)return;
            if("PLAYING".equals(state)){
                boolean canPause=room.av("GetCurrentTransportActions").getOrDefault("Actions","").contains("Pause");
                room.av(canPause?"Pause":"Stop");paused=true;
                int attempts=0;
                do{
                    Thread.sleep(100);state=room.state();
                }while(++attempts<12&&("PLAYING".equals(state)||"TRANSITIONING".equals(state)));
                if(!"PAUSED_PLAYBACK".equals(state)&&!"STOPPED".equals(state))throw new IOException(L.t("音箱未确认暂停"));
            }
            position=room.av("GetPositionInfo");
            if(done||!room.uri().equals(old))return;
            room.set(url,"");room.play();
            note=L.t("等待音箱接收…");
            long last=SystemClock.elapsedRealtime(),live=last;int tick=0;
            while(!done){
                Thread.sleep(250);
                long now=SystemClock.elapsedRealtime();
                if(now-last<1000)continue;
                long bytes=sent.getAndSet(0);
                rate=String.format(Locale.ROOT,"%.2f",bytes*0.008/(now-last));last=now;
                if(bytes>0){busy=false;failed=false;live=now;}
                if(now-live>8500)throw new IOException(L.t("音箱未持续接收声音，请检查 Wi-Fi 与音箱格式"));
                if(++tick%3==0){
                    try{if(!url.equals(room.uri()))break;}
                    catch(IOException unavailable){ /* Streaming may still be healthy. */ }
                }
            }
        }catch(Exception e){if(!done)error.set(e.getMessage()==null?L.t("投送失败"):e.getMessage());}
        finally{
            done=true;busy=true;
            if(audio!=null){if(audio.getRecordingState()==AudioRecord.RECORDSTATE_RECORDING)audio.stop();}
            if(projection!=null)projection.stop();
            try{
                if(old!=null){
                    String current=room.uri();
                    if(current.equals(url)){
                        if(!"STOPPED".equals(room.state()))room.av("Stop");
                        if(!old.isEmpty()&&!old.contains("/playbridge/")){
                            room.set(old,meta);
                            String n=position.getOrDefault("Track","0");
                            if(old.startsWith("x-rincon-queue:")&&!n.equals("0")){
                                try{room.av("Seek","Unit","TRACK_NR","Target",n);}
                                catch(IOException e){if(!n.equals(room.av("GetPositionInfo").get("Track")))throw e;}
                            }
                            String t=position.getOrDefault("RelTime","");
                            if(t.contains(":"))try{room.av("Seek","Unit","REL_TIME","Target",t);}catch(Exception ignored){}
                            if(paused&&(resume||failed))room.play();
                        }
                    }else if(failed&&paused&&current.equals(old))room.play();
                }
            }catch(Exception e){error.set(L.t("请检查原音源，恢复播放时连接中断。")+e.getClass().getSimpleName());}
            try{if(server!=null)server.close();}catch(IOException ignored){}
            for(Socket client:readers.keySet())try{client.close();}catch(IOException ignored){}
            workers.shutdownNow();
            try{workers.awaitTermination(1500,TimeUnit.MILLISECONDS);}catch(InterruptedException ignored){}
            if(audio!=null)audio.release();
            active=busy=false;rate=note="";stopForeground(STOP_FOREGROUND_REMOVE);stopSelf();
        }
    }

    private void record(){
        android.os.Process.setThreadPriority(android.os.Process.THREAD_PRIORITY_AUDIO);
        long lastSignal=SystemClock.elapsedRealtime();
        while(!done){
            var block=new short[960];
            int offset=0;
            while(offset<block.length&&!done){
                int n=audio.read(block,offset,block.length-offset,AudioRecord.READ_BLOCKING);
                if(n<=0){
                    if(!done)error.set(L.t("音频采集已中断"));
                    done=true;return;
                }
                offset+=n;
            }
            long now=SystemClock.elapsedRealtime();
            for(short v:block)if(Math.abs((int)v)>5){lastSignal=now;break;}
            if(!busy)note=now-lastSignal>3500?L.t("没有音频信号，请检查播放应用是否允许共享"):L.t("48 kHz · 立体声");
            for(var q:readers.values()){
                if(!q.offer(block)){q.poll();q.offer(block);}
            }
        }
    }
    private void accept(){
        while(!done)try{
            var client=server.accept();
            if(room.host.equals(client.getInetAddress()))workers.execute(()->serve(client));
            else client.close();
        }catch(IOException e){return;}
    }
    private void serve(Socket client){
        try(Socket c=client){
            c.setSoTimeout(3000);c.setTcpNoDelay(true);
            var in=new BufferedReader(new InputStreamReader(c.getInputStream(),StandardCharsets.US_ASCII));
            String line=in.readLine();
            if(line==null||!(line.startsWith("GET "+path+" ")||line.startsWith("HEAD "+path+" ")))return;
            String header;
            while((header=in.readLine())!=null&&!header.isEmpty()){}
            var out=c.getOutputStream();
            out.write(("HTTP/1.1 200 OK\r\nContent-Type: audio/"+(flac?"flac":"wav")+"\r\nCache-Control: no-store\r\nAccept-Ranges: none\r\nConnection: close\r\n\r\n").getBytes(StandardCharsets.US_ASCII));
            if(line.startsWith("HEAD "))return;
            var wire=new Wire(flac);
            out.write(wire.header());
            if(!flac)out.write(new byte[38400]);
            var q=new ArrayBlockingQueue<short[]>(flac?10:24);
            readers.put(c,q);
            while(!done){
                short[] block=q.poll(1,TimeUnit.SECONDS);
                if(block==null)continue;
                var frame=wire.encode(block);
                out.write(frame.array(),0,frame.position());
                sent.addAndGet(frame.position());
            }
        }catch(IOException|InterruptedException ignored){
            // A short probe and a persistent audio connection can overlap.
        }finally{readers.remove(client);}
    }
}
