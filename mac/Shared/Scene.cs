using System.Runtime.CompilerServices;
using System;
using System.IO;
using System.IO.Compression;
using System.Collections.Generic;
using System.Reflection;

// All buffers are top-down premultiplied BGRA, matching UpdateLayeredWindow.
internal sealed unsafe partial class Scene
{
    internal sealed class Cap
    {
        public int X,Y,W,H;
        public uint[] Pixels,Refracted;
        public bool Accent;
        public double ResetUntil;
    }
    struct Flight
    {
        public Cap Key;
        public double Start;
        public int Frames,Stages,Lane;
        public double LastAge,Offset,Drop;
        public double Bend,JoinX,JoinY,GuideX,GuideY,StartX,StartY,Rise,Join;
    }
    internal const double Duration = 4550;
    const double Reset = 152;
    internal int Width,Height,Cx,Cy,Radius;
    internal readonly Cap[] Map = new Cap[768];
    readonly uint[] hollow, idle;
    readonly List<Cap> keys = new List<Cap>(104);
    readonly List<Flight> flights = new List<Flight>(224);
    internal bool Active { get { return flights.Count != 0 || escaping; } }
    internal bool Paused,Hidden;
    internal const int CompactHeight=304;
    internal int DisplayHeight { get {return Hidden?CompactHeight:Height;} }
    internal int Hover;
    internal Probe Test; // null in the desktop path
    static uint[] ReadPixels(BinaryReader reader,int n)
    {
        var pixels=new uint[n];
        byte[] bytes=reader.ReadBytes(n*4);
        if(bytes.Length!=4*n) throw new InvalidDataException();
        Buffer.BlockCopy(bytes,0,pixels,0,bytes.Length);
        return pixels;
    }
    public Scene()
    {
        using(Stream stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("scene"))
        using(var reader=new BinaryReader(new DeflateStream(stream,CompressionMode.Decompress)))
        {
            Width=reader.ReadInt32(); Height=reader.ReadInt32();
            Cx=reader.ReadInt32(); Cy=reader.ReadInt32(); Radius=reader.ReadInt32();
            int count=reader.ReadInt32();
            hollow=ReadPixels(reader,Width*Height);
            idle=(uint[])hollow.Clone();
            fixed(uint* target=idle)
            for(int i=0;i<count;i++)
            {
                int code=reader.ReadInt32();
                var k=new Cap { X=reader.ReadInt32(),Y=reader.ReadInt32(),
                                W=reader.ReadInt32(),H=reader.ReadInt32() };
                k.Pixels=ReadPixels(reader,k.W*k.H);
                k.Refracted=new uint[k.Pixels.Length];
                for(int j=0;j<k.Pixels.Length;j++)
                    k.Refracted[j]=Illuminate(k.Pixels[j],j/k.W,k.H,164);
                uint face=k.Pixels[(k.H/3)*k.W+k.W/3];
                k.Accent=(face>>16&255)>(face&255)+30;
                Map[code]=k; keys.Add(k);
                Stamp(target,k,0,256);
            }
            int extra=reader.ReadInt32();
            for(int i=0;i<extra;i++)
            {
                int slot=reader.ReadInt32();
                Map[slot]=Map[reader.ReadInt32()];
            }
            hero=new Cap {W=reader.ReadInt32(),H=reader.ReadInt32()};
            hero.Pixels=ReadPixels(reader,hero.W*hero.H);
            ReadDisk(reader);
            Camera(DefaultPitch,DefaultRoll,0);
        }
    }
    // Codes are taken from RAWKEYBOARD, never from WM_CHAR or the IME.
    internal static int Position(int scan,int flags,int vk)
    {
        if((flags&1)!=0 || scan==0xff || vk==255) return -1;
        if((flags&4)!=0 || vk==0x13) return 0x245;
        if(vk==0x2c) return 0x137; // Print Screen, including Alt+SysRq
        if(vk==0x90) return 69;
        if(vk==3 && scan==70) return 0x245; // Ctrl+Break
        if(scan<1 || scan>127) return -1;
        if((flags&2)!=0) return scan|256;
        return scan;
    }
    public void Make(int scan,int flags,int vk,double now)
    {
        if(Paused) return;
        int slot=Position(scan,flags&~1,vk);
        if(slot<0) return;
        Cap k=Map[slot];
        if(k==null) return;
        if((flags&1)!=0) { down[slot]=false; return; }
        if(!down[slot]) Pulse(now);
        down[slot]=true;
        LaunchCap(k,now);
    }
    void LaunchCap(Cap k,double now)
    {
        Tug(k,now);
        k.ResetUntil=now+Reset;
        // Each make gets its own clock, even during socket recovery.
        var flight=new Flight {Key=k,Start=now};
        Prepare(ref flight);
        flights.Add(flight);
        if(Test!=null) Test.Begin(flights.Count);
    }
    internal void Clear()
    {
        flights.Clear();
        previousPaint=double.NaN;
        ResetSpeed();
        ResetContact();
        foreach(Cap k in keys) k.ResetUntil=0;
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static uint Scale(uint p,uint n)
    {
        return (((p&0xff00ff)*n>>8)&0xff00ff)|(((p>>8&0xff00ff)*n)&0xff00ff00);
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static uint Mix(uint a,uint b,uint n)
    {
        uint m=256-n;
        return ((((a&0xff00ff)*m+(b&0xff00ff)*n)>>8)&0xff00ff) |
            ((((a>>8&0xff00ff)*m+(b>>8&0xff00ff)*n))&0xff00ff00);
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static uint Over(uint bg,uint fg)
    {
        uint a=fg>>24;
        if(a==255) return fg;
        return (fg+Scale(bg,256-a-(a>>7))) | (bg>=0xff000000 ? 0xff000000u : 0u);
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static double Ease(double t)
    {
        return t<=0?0:t>=1?1:t*t*(3-2*t);
    }
    void Stamp(uint* dst,Cap k,int dy,uint opacity)
    {
        for(int y=0;y<k.H;y++)
        {
            uint* p=dst+(k.Y+y+dy)*Width+k.X;
            for(int x=0;x<k.W;x++)
            {
                uint fg=k.Pixels[y*k.W+x];
                if(fg!=0) p[x]=Over(p[x],Scale(fg,opacity));
            }
        }
    }
    internal int KeyboardTop {get {return Height-129;}}
    internal int Control(int x,int y)
    {
        if(Hidden || y<KeyboardTop-1 || y>=KeyboardTop+28 || x<429 || x>=483) return 0;
        return x<456?1:2;
    }
    internal int Hit(int x,int y)
    {
        if(Hidden) return 0;
        int c=Control(x,y);
        if(c>0) return c;
        return x>=86 && x<430 && y>=KeyboardTop-1 && y<KeyboardTop+119 ? 3:0;
    }
    void Buttons(uint* dst)
    {
        if(Hover==0 && !Paused) return;
        for(int i=1;i<=2;i++)
        {
            int cx=i==1?443:470;
            for(int y=-12;y<=12;y++)
            for(int x=-12;x<=12;x++)
            {
                double u=Math.Abs(x),v=Math.Abs(y);
                double a=Math.Max(0,u-6),b=Math.Max(0,v-6);
                double edge=Ease((5.45-Math.Sqrt(a*a+b*b)));
                double dist=i==2 ? Math.Max(Math.Abs(u-v)*.707-1.05,Math.Abs(x)+Math.Abs(y)-9.5)
                    : Paused? Math.Max(-x-3.7,v-.60*(6-x))
                    : Math.Max(Math.Abs(u-2.7)-1.22,v-5.1);
                uint bg=Hover==i?(i==2?0xffa14258u:0xff336383u):0xff242e43u;
                uint icon=Paused && i==1?0xff8ee8ddu:0xffcee1f7u;
                uint* p=dst+(KeyboardTop+13+y)*Width+cx+x;
                *p=Mix(*p,Mix(bg,icon,(uint)(256*Ease(.5-dist))),(uint)(256*edge));
            }
        }
    }
    double previousPaint=double.NaN;
    // Do not fast-forward an existing flight past an entire pose when Windows
    // temporarily stops scheduling frames. Fresh hits keep their own timestamp.
    // After a long sleep discard expired animations rather than replaying them.
    void KeepProgress(double now)
    {
        double gap=now-previousPaint;
        if(Active && gap>Pet.Period*2 && gap<Duration)
        {
            double lost=gap-Pet.Period;
            for(int i=0;i<flights.Count;i++)
            {
                Flight f=flights[i];
                if(f.Start>previousPaint) continue;
                f.Start+=lost;
                flights[i]=f;
            }
            if(capture<=previousPaint) capture+=lost;
            foreach(Cap k in keys)
                if(k.ResetUntil>previousPaint && k.ResetUntil-Reset<=previousPaint)
                    k.ResetUntil+=lost;
        }
        previousPaint=now;
    }
    public void Draw(uint* dst,double now)
    {
        Polish();
        KeepProgress(now);
        fixed(uint* p=idle) Native.Copy(dst,p,Width*Height*4);
        if(Hidden) EraseBoard(dst);
        Disk(dst,now);
        Lens(dst);
        if(shining) ContactLight(dst,now);
        if(!Hidden)
        {
            if(escaping && now-capture>=EscapeDuration) escaping=false;
            if(escaping) EscapeBoard(dst,now);
            else if(Active) DrawBoard(dst,now);
            Buttons(dst);
        }
        if(flights.Count>0) DrawFlights(dst,now);
        if(escaping && !Hidden) EscPilot(dst,(now-capture)*.001);
    }
    void DrawBoard(uint* dst,double now)
    {
        fixed(uint* empty=hollow)
        foreach(Cap k in keys)
        {
            double age=now-k.ResetUntil+Reset;
            if(k.ResetUntil==0) continue;
            if(age>=Reset) { k.ResetUntil=0; continue; }
            for(int i=0;i<k.H;i++)
            {
                int start=(k.Y+i)*Width+k.X;
                Native.Copy(dst+start,empty+start,k.W*4);
            }
            double pop=Ease((age-45)/(Reset-45));
            if(pop>0) Stamp(dst,k,0,(uint)(256*pop));
        }
        KeyboardLens(dst,now);
        BendBoard(dst,now);
    }
    void DrawFlights(uint* dst,double now)
    {
        int n=0;
        for(int i=0;i<flights.Count;i++)
        {
            Flight f=flights[i];
            bool approaching=f.LastAge<f.Join*1000;
            double age=FlightTime(ref f,now-f.Start);
            if(age>=Duration || f.Drop>=1)
            {
                if(Test!=null) Test.End(f.Frames,f.Stages);
                continue;
            }
            // The shortest projected rim passage lasts just over one frame.
            // If scheduling skipped it, sample the entry on this draw only.
            // The next draw resumes the unmodified optical clock.
            double t=approaching && age>f.Join*1000+Pet.Period ? f.Join : age*.001;
            Advance(dst,ref f,t);
            if(Test!=null && f.Frames==1) Test.First(f.Start);
            flights[n++]=f;
        }
        if(n<flights.Count) flights.RemoveRange(n,flights.Count-n);
        if(n==0) foreach(Cap k in keys) k.ResetUntil=0;
    }
}

internal sealed unsafe partial class Scene
{
    internal bool Surface(int x,int y)
    {
        return (uint)x<Width && (uint)y<DisplayHeight &&
            (!Hidden || y<BoardTop) && (idle[y*Width+x]>>24)>=34;
    }
}
