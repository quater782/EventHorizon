using System;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Globalization;
using System.Threading;

// Standalone, offline Windows Media Foundation export. Never linked into the pet.
// Source pixels come from Preview.Run, not the desktop or a capture device.
internal static unsafe class Video
{
    const int W=1440,H=1080,Bytes=W*H*3/2;
    const string Output="evidence/current/Preview.mp4";
    const string Major="48eba18e-f8c9-4687-bf11-0a74c9f96a8f",Subtype="f7e34c9a-42e8-4714-b74b-cb29d72c35e5";
    const string Size="1652c33d-d6b2-4012-b834-72030849a37d",Rate="c459a2e8-3d2c-4e44-b132-fee5156c7bb0";
    const string Aspect="c6376a1e-8d0a-4027-be45-6d9a0ad39bb6",Interlace="e2724bb8-e676-4806-b4b2-a8d6efb44ccd";
    const string Bitrate="20332624-fb0d-4d9e-bd0d-cbf6786c102e";
    const string Tail="-0000-0010-8000-00aa00389b71";
    static readonly IntPtr Z=IntPtr.Zero;
    [DllImport("mfplat.dll")] static extern int MFStartup(int version,int flags);
    [DllImport("mfplat.dll")] static extern int MFShutdown();
    [DllImport("mfplat.dll")] static extern int MFCreateMediaType(out IntPtr type);
    [DllImport("mfplat.dll")] static extern int MFCreateSample(out IntPtr sample);
    [DllImport("mfplat.dll")] static extern int MFCreateMemoryBuffer(int bytes,out IntPtr buffer);
    [DllImport("mfreadwrite.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int MFCreateSinkWriterFromURL(string url,IntPtr stream,IntPtr attrs,out IntPtr writer);
    [DllImport("mfreadwrite.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int MFCreateSourceReaderFromURL(string url,IntPtr attrs,out IntPtr reader);
    delegate int Basic(IntPtr p);
    delegate int ViaGuid(IntPtr p,ref Guid key,ref Guid value);
    delegate int U32(IntPtr p,ref Guid key,int value);
    delegate int U64(IntPtr p,ref Guid key,long value);
    delegate int AddStream(IntPtr p,IntPtr type,out int index);
    delegate int Input(IntPtr p,int stream,IntPtr type,IntPtr options);
    delegate int Integer(IntPtr p,int value);
    delegate int Clock(IntPtr p,long time);
    delegate int Buffer(IntPtr p,IntPtr buffer);
    delegate int Locked(IntPtr p,out IntPtr addr,out int max,out int length);
    delegate int Write(IntPtr p,int index,IntPtr sample);
    delegate int Read(IntPtr p,int index,int flags,out int stream,out int status,out long time,out IntPtr sample);
    delegate int Contiguous(IntPtr p,out IntPtr buffer);
    static T Method<T>(IntPtr obj,int slot) where T:class
    {
        IntPtr vtable=Marshal.ReadIntPtr(obj);
        return (T)(object)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(vtable,slot*IntPtr.Size),typeof(T));
    }
    static void Check(int hr,string label)
    {
        if(hr<0) throw new InvalidOperationException(label+" HRESULT 0x"+hr.ToString("X8"));
    }
    static void Release(IntPtr obj){ if(obj!=Z) Marshal.Release(obj); }
    static void Set(IntPtr p,string id,string format)
    {
        var k=new Guid(id);var v=new Guid(format+Tail);
        Check(Method<ViaGuid>(p,24)(p,ref k,ref v),id);
    }
    static void Set(IntPtr p,string id,int value)
    {
        var k=new Guid(id);
        Check(Method<U32>(p,21)(p,ref k,value),id);
    }
    static void Pair(IntPtr p,string id,int a,int b)
    {
        var k=new Guid(id);
        Check(Method<U64>(p,22)(p,ref k,((long)a<<32)|(uint)b),id);
    }
    static IntPtr Format(bool h264,bool decode)
    {
        IntPtr p; Check(MFCreateMediaType(out p),"create media type");
        Set(p,Major,"73646976");Set(p,Subtype,h264?"34363248":"3231564e");
        if(!decode)
        {
            Set(p,Interlace,2);Pair(p,Size,W,H);Pair(p,Rate,30,1);Pair(p,Aspect,1,1);
            if(h264) Set(p,Bitrate,11500000);
        }
        return p;
    }
    static long Time(int frame) { return frame*10000000L/30; }
    // Studio range BT.601, 4:2:0. Average each 2x2 cell before subsampling chroma.
    static void ConvertFrame(Bitmap frame,byte* dest)
    {
        BitmapData data=frame.LockBits(new Rectangle(0,0,W,H),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
        try
        {
            byte* uv=dest+W*H;
            for(int y=0;y<H;y+=2)
            {
                byte* row=(byte*)data.Scan0+y*data.Stride;
                byte* luma=dest+y*W;
                for(int x=0;x<W;x+=2)
                {
                    int red=0,green=0,blue=0;
                    for(int j=0;j<2;j++)
                    {
                        byte* c=row+4*x+j*data.Stride;
                        for(int i=0;i<2;i++,c+=4)
                        {
                            red+=c[2];green+=c[1];blue+=c[0];
                            luma[x+i+j*W]=(byte)(16+((66*c[2]+129*c[1]+25*c[0]+128)>>8));
                        }
                    }
                    *uv++=(byte)(128+((-38*red-74*green+112*blue+512)>>10));
                    *uv++=(byte)(128+((112*red-94*green-18*blue+512)>>10));
                }
            }
        }
        finally { frame.UnlockBits(data); }
    }
    static void Submit(IntPtr sink,int index,Bitmap frame,int number)
    {
        IntPtr sample=Z,buf=Z;
        try
        {
            Check(MFCreateMemoryBuffer(Bytes,out buf),"new buffer");
            IntPtr ptr;int max,len;
            Check(Method<Locked>(buf,3)(buf,out ptr,out max,out len),"buffer lock");
            try { ConvertFrame(frame,(byte*)ptr); }
            finally { Check(Method<Basic>(buf,4)(buf),"buffer unlock"); }
            Check(Method<Integer>(buf,6)(buf,Bytes),"buffer length");
            Check(MFCreateSample(out sample),"new sample");
            Check(Method<Buffer>(sample,42)(sample,buf),"attach NV12");
            Check(Method<Clock>(sample,36)(sample,Time(number)),"PTS");
            Check(Method<Clock>(sample,38)(sample,Time(number+1)-Time(number)),"frame duration");
            Check(Method<Write>(sink,6)(sink,index,sample),"write "+number);
        }
        finally { Release(sample);Release(buf); }
    }
    static void Encode(Pet p)
    {
        IntPtr writer=Z,compressed=Z,raw=Z;
        try
        {
            Check(MFCreateSinkWriterFromURL(Path.GetFullPath(Output),Z,Z,out writer),"MP4 sink");
            compressed=Format(true,false);raw=Format(false,false);
            int index;
            Check(Method<AddStream>(writer,3)(writer,compressed,out index),"H.264 output");
            Check(Method<Input>(writer,4)(writer,index,raw,Z),"NV12 input");
            Check(Method<Basic>(writer,5)(writer),"begin");
            using(var picture=new Bitmap(W,H,PixelFormat.Format32bppArgb))
            using(var g=Graphics.FromImage(picture))
            {
                Preview.Run(p,delegate(Bitmap frame,int n)
                {
                    Preview.Camera(g,frame,n,W,H);
                    Submit(writer,index,picture,n);
                });
            }
            Check(Method<Basic>(writer,11)(writer),"finalize MP4");
        }
        finally { Release(raw);Release(compressed);Release(writer); }
    }
    static int Clip(int v) {return v<0?0:v>255?255:v;}
    static void Still(IntPtr sample,int n)
    {
        IntPtr buf;
        Check(Method<Contiguous>(sample,41)(sample,out buf),"decoded buffer");
        try
        {
            IntPtr addr;int max,len;
            Check(Method<Locked>(buf,3)(buf,out addr,out max,out len),"decoder lock");
            try
            {
                if(len<Bytes) throw new InvalidDataException("decoded NV12 "+len);
                int codedHeight=len*2/(3*W);
                if(n==0) File.WriteAllText("evidence/current/decoder.txt","NV12 bytes "+len+" coded height "+codedHeight+" visible height "+H);
                if(codedHeight<H || codedHeight>H+32 || len*2!=codedHeight*3*W) throw new InvalidDataException("unexpected padded NV12 stride "+len);
                byte* src=(byte*)addr;
                using(var image=new Bitmap(W,H,PixelFormat.Format32bppArgb))
                {
                    BitmapData d=image.LockBits(new Rectangle(0,0,W,H),ImageLockMode.WriteOnly,PixelFormat.Format32bppArgb);
                    for(int y=0;y<H;y++)
                    {
                        byte* dst=(byte*)d.Scan0+y*d.Stride;
                        for(int x=0;x<W;x++)
                        {
                            int yi=(src[y*W+x]-16)*298+128;
                            int o=W*codedHeight+(y>>1)*W+(x&~1),u=src[o]-128,v=src[o+1]-128;
                            *dst++=(byte)Clip((yi+516*u)>>8);
                            *dst++=(byte)Clip((yi-100*u-208*v)>>8);
                            *dst++=(byte)Clip((yi+409*v)>>8);
                            *dst++=255;
                        }
                    }
                    image.UnlockBits(d);
                    image.Save("evidence/current/decoded-"+n+".png",ImageFormat.Png);
                }
            }
            finally { Method<Basic>(buf,4)(buf); }
        }
        finally { Release(buf); }
    }
    static void Verify()
    {
        const int firstVideo=-4;
        IntPtr reader=Z,raw=Z;int n=0;long prev=-1;
        try
        {
            Check(MFCreateSourceReaderFromURL(Path.GetFullPath(Output),Z,out reader),"MP4 reader");
            raw=Format(false,true);
            Check(Method<Input>(reader,7)(reader,firstVideo,Z,raw),"decode type");
            for(int i=0;i<Preview.Frames+16;i++)
            {
                int stream,flags;long pts;IntPtr sample;
                Check(Method<Read>(reader,9)(reader,firstVideo,0,out stream,out flags,out pts,out sample),"read");
                if(sample!=Z)
                {
                    try
                    {
                        if(pts<=prev || Math.Abs(pts-Time(n))>20000) throw new InvalidDataException("PTS "+pts+" frame "+n);
                        if(n==0 || n==56 || n==80 || n==98 || n==139 || n==240 || n==311 || n==328 || n==358 || n==397 || n==423 || n==448 || n==479) Still(sample,n);
                        prev=pts; n++;
                    }
                    finally {Release(sample);}
                }
                if((flags&2)!=0) break;
            }
            if(n!=Preview.Frames) throw new InvalidDataException("decoded frames "+n);
            File.WriteAllText("evidence/current/video.txt","H.264 MP4 1440x1080 30 fps; decoded "+n+" frames, increasing PTS, 16.0 s\n"+
               "0.700 s single K, 6.100-8.020 s 12 normal, 8.200-9.760 s 31 fast synthetic presses; camera zoom, 1x clock throughout.\n");
        }
        finally {Release(raw);Release(reader);}
    }
    [MTAThread]
    static int Main(string[] args)
    {
        Thread.CurrentThread.CurrentCulture=CultureInfo.InvariantCulture;
        try
        {
            Directory.CreateDirectory("evidence/current");
            Check(MFStartup(0x20070,0),"Media Foundation");
            try
            {
                if(args.Length==0) using(var p=new Pet()){p.Open(true);Encode(p);}
                Verify();
            }
            finally {MFShutdown();}
            return 0;
        }
        catch(Exception e){File.WriteAllText("evidence/current/video-error.txt",e.ToString());return 1;}
    }
}
