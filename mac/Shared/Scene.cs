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
        public uint[] Pixels,Refracted,Albedo;
        public bool Accent;
        public double ResetUntil;
    }
    struct Flight
    {
        public Cap Key;
        public double Start;
        public int Frames,Stages,Lane,Next;
        public double Time;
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
            idle=new uint[Width*Height];
            for(int i=0;i<count;i++)
            {
                int code=reader.ReadInt32();
                var k=new Cap { X=reader.ReadInt32(),Y=reader.ReadInt32(),
                                W=reader.ReadInt32(),H=reader.ReadInt32() };
                k.Pixels=ReadPixels(reader,k.W*k.H);
                k.Refracted=new uint[k.Pixels.Length];
                uint face=k.Pixels[(k.H/3)*k.W+k.W/3];
                k.Accent=(face>>16&255)>(face&255)+30;
                if(k.Accent) k.Albedo=(uint[])k.Pixels.Clone();
                Map[code]=k; keys.Add(k);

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
#if APPLE_HOST
            int variants=reader.ReadInt32();
            for(int i=0;i<variants;i++)
            {
                var k=Map[reader.ReadInt32()];
                k.Pixels=ReadPixels(reader,k.W*k.H);
                if(k.Accent) k.Albedo=(uint[])k.Pixels.Clone();
            }
#endif
            Camera(DefaultPitch,DefaultRoll,0);
            DeckClock();
            InitShadow();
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
        return DeckSurface(x,y)?3:0;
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
    // Reserve the actual ray-traced foreground (including any gas in front
    // of the silhouette) before overlays. No lens, contact, trail, key or
    // counter-image may expose an occulted pixel when the camera moves.
    uint[] shadow;
    int[] limits;
    void InitShadow()
    {
        int r=Radius+1;
        shadow=new uint[4*r*r];
        limits=new int[2*r];
        for(int j=-r;j<r;j++)
            limits[j+r]=(int)Math.Ceiling(Math.Sqrt(r*r-(j+.5)*(j+.5))-.5);
    }
    void Shadow(uint* pixels,bool restore)
    {
        int r=Radius+1;
        fixed(uint* copy=shadow)
        for(int j=-r;j<r;j++)
        {
            int n=limits[j+r]*2;
            uint* p=pixels+(Cy+j)*Width+Cx-n/2;
            uint* q=copy+(j+r)*2*r;
            if(restore)Native.Copy(p,q,n*4);else Native.Copy(q,p,n*4);
        }
    }
    public void Draw(uint* dst,double now,double closing=0,double white=0)
    {
        UpdateView(now);
        Polish();
        BeginArcs();
        KeepProgress(now);
        fixed(uint* p=idle) Native.Copy(dst,p,Width*Height*4);

        Disk(dst,now);
        if(Refining)Settle(dst);
        bool protect=Active || shining;
        if(protect)Shadow(dst,false);
        DeckClock();
        Lens(dst);
        if(shining) ContactLight(dst,now);
        if(!Hidden)
        {
            if(escaping && now-capture>=EscapeDuration) escaping=false;
            if(escaping) EscapeBoard(dst,now);
            else if(closing>0)
            {
                if(separateDeck==null) separateDeck=new uint[Width*Height];
                Array.Clear(separateDeck,0,separateDeck.Length);
                fixed(uint* plane=separateDeck) DrawBoard(plane,now);
            }
            else DrawBoard(dst,now);
            if(closing==0) Buttons(dst);
        }
        if(flights.Count>0) DrawFlights(dst,now);
        if(escaping && !Hidden) EscPilot(dst,(now-capture)*.001);
        if(protect)Shadow(dst,true);
        if(closing>0) Portal(dst,closing,white);
    }
    void DrawFlights(uint* dst,double now)
    {
        // Painter order without reordering the input clocks that drive the deck.
        // Stable bins keep repeated strikes independent with no per-frame heap work.
        const int bands=12;
        int* first=stackalloc int[bands];
        for(int j=0;j<bands;j++)first[j]=-1;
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
            f.Time=t;
            flights[n++]=f;
        }
        for(int i=n-1;i>=0;i--)
        {
            Flight f=flights[i];
            double q=(f.Time-f.Join)/(4.30-f.Join);
            double depth=Depth(f.Lane,q);
            if(q<0)depth=Lerp(1,depth,Ease(f.Time/f.Join));
            int layer=Math.Min(bands-1,Math.Max(0,(int)((1+depth)*(bands*.5))));
            f.Next=first[layer];first[layer]=i;
            flights[i]=f;
        }
        for(int j=0;j<bands;j++)
        for(int i=first[j];i!=-1;)
        {
            Flight f=flights[i];
            if(f.Time<4.30)Advance(dst,ref f,f.Time);
            if(Test!=null && f.Frames==1) Test.First(f.Start);
            flights[i]=f;
            i=f.Next;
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
            ((y<BoardTop && (idle[Draft?GridPixel(x,y):y*Width+x]>>24)>=34) || DeckSurface(x,y));
    }
}
