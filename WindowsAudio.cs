using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Diagnostics;

namespace PlayBridge {
[ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class Enumerator {}
[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IDevices {
    void List(int flow, int mask, out ICollection list);
    void Default(int flow, int role, out IDevice device);
    void Find([MarshalAs(UnmanagedType.LPWStr)] string id, out IDevice device);
}
[ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface ICollection {
    void Count(out int count);
    void Item(int index, out IDevice device);
}
[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IDevice {
    void Activate(ref Guid id, int context, IntPtr args, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    void Properties(int mode, out IProperties store);
    void Id([MarshalAs(UnmanagedType.LPWStr)] out string id);
}
[StructLayout(LayoutKind.Sequential)] struct Key { public Guid fmt; public int pid; }
[StructLayout(LayoutKind.Explicit, Size=24)] struct Value { [FieldOffset(8)] public IntPtr str; }
[ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IProperties {
    void Count(); void KeyAt();
    void Get(ref Key key, out Value value);
}
[ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudio {
    void Initialize(int mode, uint flags, long duration, long period, IntPtr format, IntPtr session);
    void Size(out int frames);
    void Latency(out long time);
    void Padding(out int frames);
    void Supported();
    void Format(out IntPtr format);
    void Period(out long def, out long min);
    void Start();
    void Stop();
    void Reset();
    void SetEvent(IntPtr handle);
    void Service(ref Guid id, [MarshalAs(UnmanagedType.IUnknown)] out object service);
}
[ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IRead {
    void Buffer(out IntPtr data,out int frames,out int flags, out long pos,out long qpc);
    void Done(int frames);
    void Next(out int frames);
}
[ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IRender {
    void Buffer(int frames, out IntPtr data);
    void Done(int frames,int flags);
}
[ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMeter { void Peak(out float level); }
[ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IEndpointVolume {
    void Register(); void Unregister(); void ChannelCount(); void SetDb();
    void SetScalar(float level, IntPtr context);
    void GetDb(); void GetScalar(out float level);
    void SetChannelDb(); void SetChannelScalar(); void GetChannelDb(); void GetChannelScalar();
    void SetMute(int mute, IntPtr context);
    void GetMute(out int mute);
}
struct VolumeState {
    public int Value;
    public bool Muted;
}
sealed class Output {
    public string Id,Name;
    public int Rate, Channels;
    public bool Default;
    public float Level;
    public override string ToString(){return Name+(Default?Lang.T("  ·  系统默认"):"");}
    public VolumeState Adjust(int? value,bool? mute) {
        var devices=(IDevices)new Enumerator();
        IDevice device=null;
        object service=null;
        try {
            devices.Find(Id,out device);
            Guid iid=typeof(IEndpointVolume).GUID;
            device.Activate(ref iid,23,IntPtr.Zero,out service);
            var endpoint=(IEndpointVolume)service;
            if(value.HasValue)endpoint.SetScalar(value.Value/100f,IntPtr.Zero);
            if(mute.HasValue)endpoint.SetMute(mute.Value?1:0,IntPtr.Zero);
            float scalar;int muted;
            endpoint.GetScalar(out scalar);endpoint.GetMute(out muted);
            return new VolumeState{Value=(int)Math.Round(scalar*100),Muted=muted!=0};
        } finally {
            if(service!=null)Marshal.ReleaseComObject(service);
            if(device!=null)Marshal.ReleaseComObject(device);
            Marshal.ReleaseComObject(devices);
        }
    }
    [DllImport("ole32.dll")] static extern int PropVariantClear(ref Value var);
    static Guid audioId=typeof(IAudio).GUID, readId=typeof(IRead).GUID, writeId=typeof(IRender).GUID;
    public static List<Output> List() {
        var all=new List<Output>();
        var devices=(IDevices)new Enumerator();
        ICollection list; IDevice def; string current; int count;
        devices.Default(0,1,out def); def.Id(out current);
        devices.List(0,1,out list); list.Count(out count);
        var key=new Key{fmt=new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"),pid=14};
        for (int i=0;i<count;i++) {
            IDevice device; IProperties store; Value name; object audio; IntPtr fmt;
            list.Item(i,out device);
            var item=new Output(); device.Id(out item.Id);
            device.Properties(0,out store); store.Get(ref key,out name);
            item.Name=Marshal.PtrToStringUni(name.str);
            PropVariantClear(ref name);
            item.Default=item.Id==current;
            try {
                device.Activate(ref audioId,23,IntPtr.Zero,out audio);
                ((IAudio)audio).Format(out fmt);
                item.Rate=Marshal.ReadInt32(fmt,4); item.Channels=Marshal.ReadInt16(fmt,2);
                Marshal.FreeCoTaskMem(fmt);
                Marshal.ReleaseComObject(audio);
                try {
                    Guid id=typeof(IMeter).GUID;
                    object meter;
                    device.Activate(ref id,23,IntPtr.Zero,out meter);
                    for(int j=0;j<5;j++) {
                        float level; ((IMeter)meter).Peak(out level);
                        item.Level=Math.Max(item.Level,level);
                        Thread.Sleep(15);
                    }
                    Marshal.ReleaseComObject(meter);
                }catch(COMException){}
                if(item.Default) all.Insert(0,item); else all.Add(item);
            } catch (COMException) { }
            Marshal.ReleaseComObject(device); Marshal.ReleaseComObject(store);
        }
        Marshal.ReleaseComObject(def); Marshal.ReleaseComObject(list); Marshal.ReleaseComObject(devices);
        return all;
    }

    // A silent shared render stream keeps the loopback clock running even when all apps pause.
    public void Capture(WaitHandle stop, Action<float[],long> deliver, bool cableTest) {
        var devices=(IDevices)new Enumerator();
        IDevice device; devices.Find(Id,out device);
        object input,output,reader=null,writer=null;
        device.Activate(ref audioId,23,IntPtr.Zero,out input);
        device.Activate(ref audioId,23,IntPtr.Zero,out output);
        var capture=(IAudio)input; var keep=(IAudio)output;
        IntPtr format; capture.Format(out format);
        using(var ready=new AutoResetEvent(false)) try {
            if (Marshal.ReadInt32(format,4)!=Rate || (Rate!=48000 && Rate!=44100)
                || Marshal.ReadInt16(format,2)!=2 || Marshal.ReadInt16(format,14)!=32
                || (Marshal.ReadInt16(format)!=3 && !(Marshal.ReadInt16(format)==-2 && Marshal.ReadInt32(format,24)==3)))
                throw new Exception(Lang.T("请在 Windows 声音设置中选择 44.1 或 48 kHz、双声道，然后刷新。"));
            if (cableTest && !Name.StartsWith("CABLE Input")) throw new Exception(Lang.T("自测需要 VB-CABLE。"));
            capture.Initialize(0,0x00020000|0x00040000,500000,0,format,IntPtr.Zero);
            capture.SetEvent(ready.SafeWaitHandle.DangerousGetHandle());
            capture.Service(ref readId,out reader);
            keep.Initialize(0,0,600000,0,format,IntPtr.Zero);
            keep.Service(ref writeId,out writer);
            var r=(IRead)reader; var w=(IRender)writer;
            int capacity; keep.Size(out capacity);
            IntPtr dest;
            w.Buffer(capacity,out dest); w.Done(capacity,2);
            var handles=new WaitHandle[]{stop,ready};
            int block=Rate/100, fill=0, testFrame=0;
            var samples=new float[block*2];
            var testBuffer=new float[capacity*2];
            long stamp=0;
            capture.Start(); keep.Start();
            while(WaitHandle.WaitAny(handles,20)!=0) {
                int used; keep.Padding(out used); int n=capacity-used;
                if(n>0) {
                    w.Buffer(n,out dest);
                    if(cableTest) {
                        for(int i=0;i<n;i++,testFrame++) {
                            double t=(double)testFrame/Rate;
                            double gate=(t>0.25 && t<0.75)?0.04:0;
                            testBuffer[i*2]=(float)(gate*Math.Sin(2*Math.PI*750*t));
                            testBuffer[i*2+1]=(float)(gate*Math.Sin(2*Math.PI*1250*t));
                        }
                        Marshal.Copy(testBuffer,0,dest,n*2);
                    }
                    w.Done(n,cableTest?0:2);
                }
                int available;
                r.Next(out available);
                while(available>0) {
                    IntPtr data; int frames,flags; long pos,qpc;
                    r.Buffer(out data,out frames,out flags,out pos,out qpc);
                    for(int off=0;off<frames;) {
                        if(fill==0) stamp=qpc+off*10000000L/Rate;
                        int take=Math.Min(block-fill,frames-off);
                        if((flags&2)!=0) Array.Clear(samples,fill*2,take*2);
                        else Marshal.Copy(IntPtr.Add(data,off*8),samples,fill*2,take*2);
                        fill+=take; off+=take;
                        if(fill==block) {
                            deliver(samples,stamp);
                            fill=0; samples=new float[block*2];
                        }
                    }
                    r.Done(frames);
                    r.Next(out available);
                }
            }
            keep.Stop(); capture.Stop();
        } finally {
            Marshal.FreeCoTaskMem(format);
            if (reader!=null) Marshal.ReleaseComObject(reader);
            if (writer!=null) Marshal.ReleaseComObject(writer);
            Marshal.ReleaseComObject(input); Marshal.ReleaseComObject(output);
            Marshal.ReleaseComObject(device); Marshal.ReleaseComObject(devices);
        }
    }
}
}
