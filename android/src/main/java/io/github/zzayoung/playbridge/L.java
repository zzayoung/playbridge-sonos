package io.github.zzayoung.playbridge;
import android.content.Context;
import java.io.*;
import java.util.Arrays;
import org.json.*;

final class L {
    private static volatile int index=-1;
    private static JSONObject catalog;
    static void load(Context context){
        try(var in=context.getAssets().open("strings.js");var buf=new ByteArrayOutputStream()){
            byte[] bytes=new byte[8192];int n;
            while((n=in.read(bytes))>0)buf.write(bytes,0,n);
            String js=buf.toString("UTF-8");
            catalog=new JSONObject(js.substring(js.indexOf('{'),js.lastIndexOf('}')+1));
        }catch(IOException|JSONException e){throw new IllegalStateException(e);}
    }
    static void set(String id){
        index=Arrays.asList("zh-TW","en","ja","ko","de","fr","es","pt-BR").indexOf(id);
    }
    static String t(String key){
        var row=catalog.optJSONArray(key);
        return index<0||row==null?key:row.optString(index,key);
    }
}
