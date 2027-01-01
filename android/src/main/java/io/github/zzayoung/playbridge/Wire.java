package io.github.zzayoung.playbridge;

import java.nio.*;

// The capture source is 16-bit stereo at 48 kHz. Keep the original sample depth.
final class Wire {
    final boolean flac;
    private int number;
    private final ByteBuffer frame=ByteBuffer.allocate(2048);
    private static final int[] crc=new int[256];
    static{
        for(int i=0;i<256;i++){
            int x=i<<8;
            for(int j=0;j<8;j++)x=((x<<1)^((x&32768)!=0?0x8005:0))&65535;
            crc[i]=x;
        }
    }
    Wire(boolean flac){this.flac=flac;}
    byte[] header(){
        if(!flac)return ByteBuffer.allocate(44).order(ByteOrder.LITTLE_ENDIAN)
            .putInt(0x46464952).putInt(0x7ffff024).putInt(0x45564157).putInt(0x20746d66)
            .putInt(16).putShort((short)1).putShort((short)2).putInt(48000).putInt(192000)
            .putShort((short)4).putShort((short)16).putInt(0x61746164).putInt(0x7ffff000).array();
        var b=ByteBuffer.allocate(42);
        b.putInt(0x664c6143).putInt(0x80000022).putShort((short)480).putShort((short)480);
        b.position(18);b.putLong((48000L<<44)|(1L<<41)|(15L<<36));return b.array();
    }
    ByteBuffer encode(short[] samples){
        frame.clear();
        if(!flac){
            frame.order(ByteOrder.LITTLE_ENDIAN);
            for(short sample:samples)frame.putShort(sample);
            return frame;
        }
        frame.putInt(0xfff87a18);
        int n=number++;
        if(n<128)frame.put((byte)n);
        else{
            int width=n<2048?2:n<65536?3:n<2097152?4:n<67108864?5:6;
            frame.put((byte)((255<<(8-width))|(n>>(6*(width-1)))));
            for(int i=width-2;i>=0;i--)frame.put((byte)(128|((n>>(i*6))&63)));
        }
        frame.putShort((short)479);
        int h=0;
        for(int i=0;i<frame.position();i++){
            h^=frame.get(i)&255;
            for(int j=0;j<8;j++)h=((h<<1)^((h&128)!=0?7:0))&255;
        }
        frame.put((byte)h);
        for(int ch=0;ch<2;ch++){
            frame.put((byte)2);
            for(int i=ch;i<samples.length;i+=2)frame.putShort(samples[i]);
        }
        int sum=0;
        for(int i=0;i<frame.position();i++)sum=((sum<<8)^crc[(sum>>8)^(frame.get(i)&255)])&65535;
        frame.putShort((short)sum);
        return frame;
    }
}
