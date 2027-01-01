using System;
using System.IO;
using PlayBridge;
class FormatCheck {
 static void Main() {
  foreach(int rate in new int[]{44100,48000})
  foreach(bool flac in new bool[]{false,true}) {
    string file="check"+rate+(flac?".flac":".wav");
    var w=new WireAudio(rate,flac);
    var s=new float[w.Frames*2];var buf=new byte[4096];
    var rand=new Random(63812);
    using(var f=File.Create(file))
    using(var expected=new BinaryWriter(File.Create(file+".expected"))) {
      var h=w.Header(); f.Write(h,0,h.Length);
      int scale=flac?8388608:32768;
      for(int i=0;i<2130;i++) {
        for(int j=0;j<s.Length;j++) {
          int v=rand.Next(-scale,scale);
          s[j]=(float)v/scale;
          expected.Write((short)v);
          if(flac)expected.Write((byte)(v>>16));
        }
        f.Write(buf,0,w.Encode(s,i,buf));
      }
    }
  }
 }
}
