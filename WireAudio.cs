using System;
using System.IO;
using System.Text;

namespace PlayBridge {
// One block is 10 ms. FLAC uses verbatim subframes, so quiet passages have
// the same network rate as loud ones. No perceptual codec or DSP is involved.
sealed class WireAudio {
    public readonly int Rate, Frames;
    public readonly bool Flac;
    public WireAudio(int rate,bool flac) {Rate=rate; Frames=rate/100; Flac=flac;}
    public byte[] Header() {
        if (!Flac) {
            const int len=0x7ffff000;
            using(var m=new MemoryStream()) using(var w=new BinaryWriter(m)) {
                w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(len+36);
                w.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); w.Write(16);
                w.Write((short)1); w.Write((short)2); w.Write(Rate); w.Write(Rate*4);
                w.Write((short)4); w.Write((short)16); w.Write(Encoding.ASCII.GetBytes("data")); w.Write(len);
                return m.ToArray();
            }
        }
        var info=new byte[42];
        Encoding.ASCII.GetBytes("fLaC").CopyTo(info,0);
        info[4]=128; info[7]=34;
        info[8]=info[10]=(byte)(Frames>>8); info[9]=info[11]=(byte)Frames;
        // STREAMINFO: sample rate, channels - 1, depth - 1, unknown total samples.
        long packed=((long)Rate<<44)|(1L<<41)|(23L<<36);
        for(int i=0;i<8;i++) info[18+i]=(byte)(packed>>(56-i*8));
        return info;
    }

    static readonly ushort[] crc16=new ushort[256];
    static WireAudio(){
        for(int i=0;i<256;i++){
            int x=i<<8;
            for(int j=0;j<8;j++) x=((x&0x8000)!=0 ? (x<<1)^0x8005 : x<<1)&65535;
            crc16[i]=(ushort)x;
        }
    }
    public int Encode(float[] samples, int number, byte[] b) {
        int k=0;
        if (!Flac) {
            foreach(float v in samples) {
                int p=(int)Math.Round(v*32768.0);
                if(p>32767)p=32767; else if(p< -32768)p= -32768;
                b[k++]=(byte)p; b[k++]=(byte)(p>>8);
            }
            return k;
        }
        b[k++]=0xff; b[k++]=0xf8; b[k++]=(byte)(Rate==48000?0x7a:0x79); b[k++]=0x1c;
        // Fixed-block frame numbers have a UTF-8-like representation (RFC 9639).
        if(number<128) b[k++]=(byte)number;
        else {
            int width=number<2048?2:number<65536?3:number<2097152?4:number<67108864?5:6;
            b[k++]=(byte)((0xff<<(8-width)) | (number>>(6*(width-1))));
            for(int i=width-2;i>=0;i--) b[k++]=(byte)(128|((number>>(6*i))&63));
        }
        b[k++]=(byte)((Frames-1)>>8); b[k++]=(byte)(Frames-1);
        byte crc=0;
        for(int i=0;i<k;i++) {
            crc^=b[i];
            for(int j=0;j<8;j++) crc=(byte)(((crc&128)!=0)?(crc<<1)^7:crc<<1);
        }
        b[k++]=crc;
        for(int channel=0;channel<2;channel++){
            b[k++]=2;
            for(int i=channel;i<samples.Length;i+=2){
                int p=(int)Math.Round(samples[i]*8388608.0);
                if(p>8388607)p=8388607; else if(p< -8388608)p= -8388608;
                b[k++]=(byte)(p>>16); b[k++]=(byte)(p>>8); b[k++]=(byte)p;
            }
        }
        ushort check=0;
        for(int i=0;i<k;i++) check=(ushort)((check<<8)^crc16[(check>>8)^b[i]]);
        b[k++]=(byte)(check>>8); b[k++]=(byte)check;
        return k;
    }
}
}
