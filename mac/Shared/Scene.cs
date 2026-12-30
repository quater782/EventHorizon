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
        public uint[] Pixels,Albedo;
        public bool Accent;
        public double ResetUntil;
    }
    struct Flight
    {
        public Cap Key;
        public double Start;
        public int Frames,Stages,Lane,Next,Peak;
        public double Time;
        public double LastAge,Offset,Drop,ArrivalPace;
        public float[] Approach;
        public bool Accent;
        public double Bend,JoinX,JoinY,StartX,StartY,Rise,Join;
        public double RollIn,BankIn,Twist,ShearTime;
        public bool Reverse;
        public double Azimuth0,Azimuth1,Azimuth2,ArcAngle,Radius0,Radius1,Radius2,Radius3;
    }
    // Optical seconds at the reference 0.25x dial. The launch runs on
    // wall time, so the first visible response never waits for disk speed.
    internal const double Infall=DiskPeriod/(1000*.25);
    internal const double MaxLaunch=2.16;
    internal const double Duration=(Infall+MaxLaunch)*1000;
    const double Reset = 152;
    internal int Width,Height,Cx,Cy,Radius;
    internal readonly Cap[] Map = new Cap[768];
    readonly uint[] hollow, idle;
    readonly List<Cap> keys = new List<Cap>(104);
    readonly List<Flight> flights = new List<Flight>(224);
    internal bool Active { get { return flights.Count != 0 || escaping; } }
    internal bool Paused,Hidden;
    // The original deck asset is authored at 516 x 438. Reserve space
    // above its origin for the far-side image, halo and moving lens. Both
    // key sockets and the optical centre remain anchored to the same base.
    internal const int Headroom=60;
    internal const int SkyRows=Headroom+299,CompactHeight=SkyRows+5;
    const int DeckDatum=Headroom+366;
    internal int DisplayHeight { get {return Hidden?CompactHeight:Height;} }
    internal int Hover;
    internal Probe Test; // null in the desktop path
    static uint[] ReadPixels(BinaryReader reader,int n,int offset=0)
    {
        var pixels=new uint[n+offset];
        byte[] bytes=reader.ReadBytes(n*4);
        if(bytes.Length!=4*n) throw new InvalidDataException();
        Buffer.BlockCopy(bytes,0,pixels,4*offset,bytes.Length);
        return pixels;
    }
    public Scene()
    {
        using(Stream stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("scene"))
        using(var reader=new BinaryReader(new DeflateStream(stream,CompressionMode.Decompress)))
        {
            Width=reader.ReadInt32(); Height=reader.ReadInt32()+Headroom;
            Cx=reader.ReadInt32(); Cy=reader.ReadInt32()+Headroom; Radius=reader.ReadInt32();
            int count=reader.ReadInt32();
            hollow=ReadPixels(reader,Width*(Height-Headroom),Width*Headroom);
            idle=new uint[Width*Height];
            for(int i=0;i<count;i++)
            {
                int code=reader.ReadInt32();
                var k=new Cap { X=reader.ReadInt32(),Y=reader.ReadInt32()+Headroom,
                                W=reader.ReadInt32(),H=reader.ReadInt32() };
                k.Pixels=ReadPixels(reader,k.W*k.H);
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
        // Expand BGRA into independent 16-bit lanes. The final sum in
        // each lane is in [0,65280], so the packed multiply is exact.
        return FinishPair(Pair(a,b,n));
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static ulong Expand(uint c)
    {
        return (c|((ulong)c<<24))&0x00ff00ff00ff00ffUL;
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static ulong Pair(uint a,uint b,uint fraction)
    {
        ulong left=Expand(a);
        return unchecked((left<<8)+(Expand(b)-left)*fraction);
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static uint FinishPair(ulong c)
    {
        c&=0xff00ff00ff00ff00UL;
        return (uint)((c>>8)|(c>>32));
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static uint Bilinear(uint* p,int stride,uint x,uint y)
    {
        ulong a=(Pair(p[0],p[1],x)>>8)&0x00ff00ff00ff00ffUL;
        ulong b=(Pair(p[stride],p[stride+1],x)>>8)&0x00ff00ff00ff00ffUL;
        return FinishPair(unchecked((a<<8)+(b-a)*y));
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
        if(Active && gap>Pet.Period*2 && gap<4550)
        {
            double lost=gap-Pet.Period;
            for(int i=0;i<flights.Count;i++)
            {
                Flight f=flights[i];
                if(f.Start>previousPaint || f.LastAge>=f.Join*1000) continue;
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
    // A moving host may split the frame to sample the final lens origin
    // after animation. When CanSlide is set, finish with Slide before submit.
    public void Draw(uint* dst,double now,double closing=0,double white=0,bool movingLens=false)
    {
        UpdateView(now);
        Polish();
        KeepProgress(now);
        fixed(uint* p=idle) Native.Copy(dst,p,Width*Height*4);

        Disk(dst,now);
        if(Refining)Settle(dst);
        slideReady=false;
        bool split=movingLens && closing==0;
        if(split)SplitFrame(dst);
        bool protect=Active || shining;
        if(protect)Shadow(dst,false);
        DeckClock();
        if(!split)Lens(dst);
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
        if(split)SaveFront(dst);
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
            if(age>=(f.Join+Infall)*1000 || f.Drop>=1)
            {
                if(Test!=null) Test.End(f.Frames,f.Stages);
                continue;
            }
            // The shortest projected rim passage lasts just over one frame.
            // If scheduling skipped it, sample the entry on this draw only.
            // The next draw resumes the unmodified optical clock.
            double t=approaching && age>f.Join*1000+Pet.Period*Math.Max(1,Rates[Rate]/Rates[2])+.01 ? f.Join : age*.001;
            if(f.LastAge>=f.Join*1000)t=Math.Max(f.Join,t);
            f.Time=t;
            if(t>=f.Join && f.Approach!=null){
                // The slowest orbit lasts two minutes. Release the switch
                // and all deck coordinates as soon as its face has melted.
                f.Approach=null;f.Key=null;
                f.StartX=f.StartY=f.Azimuth0=f.Radius0=f.Radius1=0;
            }
            flights[n++]=f;
        }
        for(int i=n-1;i>=0;i--)
        {
            Flight f=flights[i];
            double q=PathIndex(ref f,f.Time);
            double depth=Depth(f.Lane,Math.Max(0,q));
            if(q<0)depth=Lerp(1,depth,Ease(f.Time/f.Join));
            int layer=Math.Min(bands-1,Math.Max(0,(int)((1+depth)*(bands*.5))));
            f.Next=first[layer];first[layer]=i;
            flights[i]=f;
        }
        for(int j=0;j<bands;j++)
        for(int i=first[j];i!=-1;)
        {
            Flight f=flights[i];
            Advance(dst,ref f,f.Time);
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
            ((y<BoardTop && (idle[y*Width+x]>>24)>=34) || DeckSurface(x,y));
    }
}
