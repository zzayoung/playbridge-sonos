package io.github.zzayoung.playbridge;

import android.Manifest;
import android.app.*;
import android.content.*;
import android.content.pm.PackageManager;
import android.media.projection.MediaProjectionManager;
import android.net.wifi.WifiManager;
import android.os.*;
import android.webkit.*;
import java.util.concurrent.*;
import org.json.*;

public class Main extends Activity {
    private WebView web;
    private JSONObject pending;
    private final ExecutorService io=Executors.newFixedThreadPool(5);

    @Override public void onCreate(Bundle saved){
        super.onCreate(saved);
        L.load(this);
        web=new WebView(this);
        // Android 10 WebView 74 can lose raster tiles with software GPU drivers.
        if(Build.VERSION.SDK_INT==29)web.setLayerType(android.view.View.LAYER_TYPE_SOFTWARE,null);
        web.setOnApplyWindowInsetsListener((view,insets)->{
            view.setPadding(insets.getSystemWindowInsetLeft(),insets.getSystemWindowInsetTop(),insets.getSystemWindowInsetRight(),insets.getSystemWindowInsetBottom());
            return insets.consumeSystemWindowInsets();
        });
        web.setWebViewClient(new WebViewClient(){
            @Override public boolean shouldOverrideUrlLoading(WebView v,WebResourceRequest r){return !"file:///android_asset/index.html".equals(r.getUrl().toString());}
        });
        var settings=web.getSettings();
        settings.setAllowFileAccess(false);settings.setAllowContentAccess(false);
        settings.setBlockNetworkLoads(true);
        settings.setJavaScriptEnabled(true);settings.setDomStorageEnabled(true);
        web.addJavascriptInterface(this,"Android");
        setContentView(web);web.loadUrl("file:///android_asset/index.html");
    }
    @Override public void onBackPressed(){
        web.evaluateJavascript("window.goBack && goBack()",handled->{if(!"true".equals(handled))moveTaskToBack(true);});
    }
    @Override public void onDestroy(){
        io.shutdownNow();web.destroy();super.onDestroy();
    }
    private void reply(JSONObject m,Object result,String error){
        String args=new JSONArray().put(m.optInt("id")).put(result).put(error).toString();
        runOnUiThread(()->{if(!isDestroyed())web.evaluateJavascript("window.complete.apply(null,"+args+")",null);});
    }
    @JavascriptInterface public void send(String json) {
        io.execute(()->{
            JSONObject m;
            try{m=new JSONObject(json);}catch(JSONException e){return;}
            try{
                switch(m.getString("op")){
                    case "platform":L.set(m.getString("language"));reply(m,"android","");break;
                    case "discover":{
                        var wifi=getApplicationContext().getSystemService(WifiManager.class);
                        var lock=wifi.createMulticastLock("PlayBridge");
                        lock.acquire();
                        try{reply(m,new JSONArray(Room.discover()),"");}finally{lock.release();}
                        break;
                    }
                    case "request":{
                        var room=new Room(m.getString("ip"));
                        reply(m,room.request(m.optString("service"),m.optString("action"),m.optString("body")),"");break;
                    }
                    case "status":
                        reply(m,new JSONObject().put("active",Cast.active).put("busy",Cast.busy).put("rate",Cast.rate).put("note",Cast.note).put("error",Cast.error.getAndSet("")),"");break;
                    case "start":
                        runOnUiThread(()->{
                            pending=m;
                            if(checkSelfPermission(Manifest.permission.RECORD_AUDIO)!=PackageManager.PERMISSION_GRANTED){
                                String[] permissions=Build.VERSION.SDK_INT>=33?new String[]{Manifest.permission.RECORD_AUDIO,Manifest.permission.POST_NOTIFICATIONS}:new String[]{Manifest.permission.RECORD_AUDIO};
                                requestPermissions(permissions,1);
                            }else project();
                        });
                        break;
                    case "stop":
                        startService(new Intent(this,Cast.class).setAction("STOP"));reply(m,true,"");break;
                    default:reply(m,false,L.t("未知操作"));
                }
            }catch(Exception e){reply(m,false,e.getMessage()==null?L.t("连接失败"):e.getMessage());}
        });
    }
    private void project(){
        var manager=getSystemService(MediaProjectionManager.class);
        startActivityForResult(manager.createScreenCaptureIntent(),2);
    }
    @Override public void onRequestPermissionsResult(int code,String[] perms,int[] grants){
        if(code==1 && pending!=null){
            if(grants.length>0&&grants[0]==PackageManager.PERMISSION_GRANTED)project();
            else {reply(pending,false,L.t("未获音频采集权限"));pending=null;}
        }
    }
    @Override protected void onActivityResult(int code,int result,Intent data){
        if(code!=2||pending==null)return;
        if(result==RESULT_OK&&data!=null){
            startForegroundService(new Intent(this,Cast.class).putExtra("consent",data).putExtra("ip",pending.optString("ip"))
                .putExtra("flac",pending.optBoolean("flac")).putExtra("resume",pending.optBoolean("resume")));
            reply(pending,true,"");
        }else reply(pending,false,L.t("已取消系统授权"));
        pending=null;
    }
}
