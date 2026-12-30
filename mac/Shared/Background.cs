using System;

// A local thin source plane behind the hole. The bending angle comes from the
// asymptote of the same null rays used to intersect the gas. We limit its field
// to the visible patch, falling back to transparent glass at the patch edge.
internal sealed unsafe partial class Scene
{
    struct Refraction
    {
        internal int output,source;
        internal byte fx,fy,mix,transmit;
        internal sbyte aaX,aaY;
    }
    Refraction[] lens;
    uint[] refracted;
    int lensCount,sourceWidth,sourceHeight;
    bool smallGlass;
    internal bool BackgroundChanged {get;private set;}
    internal bool Emitter(int x,int y)
    {
        if((uint)x>=Width || (uint)y>=SkyRows)return false;
        uint p=idle[Draft?GridPixel(x,y):y*Width+x];
        return (p>>24)>250 && ((p>>8)&255)>38;
    }
    bool liveBackdrop;
    internal bool HasBackdrop {get{return liveBackdrop && lensCount>0;}}
    internal void ForgetBackdrop()
    {
        if(refracted!=null){
            Array.Clear(refracted,0,refracted.Length);
            if(portal!=null) Array.Clear(portal,0,portal.Length);
        }
        BackgroundChanged=false;
        // Keep the geometry through hover/typing transitions, never pixels.
        liveBackdrop=false;
    }
    internal void DropLensCache()
    {
        ForgetBackdrop();
        refracted=null;lens=null;
        lensCount=sourceWidth=sourceHeight=0;
    }
    struct Bend
    {
        internal float outer,delta,opacity,light;
    }
    void BuildBackground()
    {
        lensCount=0;
        if(sourceWidth==0) return;
        // At 50% and below a 2x2 block is no bigger than a displayed
        // pixel. Filter it once. The mask and gas still compose per pixel.
        smallGlass=sourceWidth<=Width/2;
        int step=smallGlass?2:1;
        int capacity=Width*SkyRows/(step*step);
        if(lens==null || lens.Length<capacity)lens=new Refraction[capacity];
        // Trace one radial profile at 1/16 pixel spacing, then reuse it for
        // every direction. The most expensive functions leave the pixel loop.
        double r=ViewRadius;
        int limit=(int)(r*3.48*16)+2;
        Bend* profile=stackalloc Bend[limit];
        for(int i=(int)(r*16);i<limit;i++)
        {
            double d=i/16.0;
            double angle=LightCone.Deflection(LightCone.Column(d*LightCone.Critical/r));
            double outer=Ease((3.48-d/r)/1.28);
            double near=Ease((d/r-1.015)/.25);
            double trust=Ease((Math.Cos(angle)+.82)/.75);
            double delta=(Math.Cos(angle*.71)-1)-r/d*(.86+.42*near)*Math.Sin(angle);
            profile[i]=new Bend{outer=(float)outer,delta=(float)delta,
                opacity=(float)(trust*Ease((d-r-1)/5)),light=(float)(124+131*near)};
        }
        for(int y=1;y<SkyRows-1;y+=step)
        for(int x=1;x<Width-1;x+=step)
        {
            double dx=x+.5*step-Cx,dy=y+.5*step-Cy,d=Math.Sqrt(dx*dx+dy*dy);
            if(d<=r+.8 || d>=r*3.48) continue;
            int k=y*Width+x;
            double pos=d*16;
            int address=(int)pos;
            Bend a=profile[address],b=profile[address+1];
            double f=pos-address;
            double outer=Lerp(a.outer,b.outer,f);
            // Fade displacement first. Fading two differently positioned text
            // layers instead leaves duplicate glyphs near the edge of the patch.
            double edge=Ease(Math.Min(Math.Min(x,Width-1-x),Math.Min(y,SkyRows-1-y))/48.0);
            double field=outer*edge;
            double scale=1+field*Lerp(a.delta,b.delta,f);
            double u=(Cx+scale*dx)*sourceWidth/Width-.5;
            double v=(Cy+scale*dy)*sourceHeight/SkyRows-.5;
            if(u<0 || u>=sourceWidth-1 || v<0 || v>=sourceHeight-1) continue;
            int i=(int)u,j=(int)v;
            double opacity=Ease(field/.075)*Lerp(a.opacity,b.opacity,f);
            if(opacity<.01) continue;
            // Only the compressed inner image and the short feather at
            // the screen edge have a large footprint in the source texture.
            bool filter=(d<r*1.43 || edge<.98) && i>0 && j>0 &&
                i<sourceWidth-2 && j<sourceHeight-2 && sourceWidth>160;
            lens[lensCount++]=new Refraction{output=k,source=j*sourceWidth+i,
                fx=(byte)((u-i)*256),fy=(byte)((v-j)*256),
                aaX=(sbyte)(filter?Math.Round(dx/d):0),aaY=(sbyte)(filter?Math.Round(dy/d):0),
                mix=(byte)(255*opacity),transmit=(byte)Lerp(a.light,b.light,f)};
        }
    }
    // Called only with transient, opaque BGRA at the host's actual sample size.
    // The patch itself is never retained. Keep just the warped display pixels.
    internal void Backdrop(uint* raw,int w,int h,int stride)
    {
        if(raw==null || w<3 || h<3 || w>Width || h>SkyRows || stride<w)
        { ForgetBackdrop();return; }
        if(w!=sourceWidth || h!=sourceHeight || lensCount==0)
        {
            sourceWidth=w;sourceHeight=h;
            BuildBackground();
            if(refracted==null || refracted.Length<lensCount) refracted=new uint[lens.Length];
        }
        int different=0;
        bool first=!liveBackdrop;
        fixed(Refraction* map=lens)
        fixed(uint* target=refracted)
        for(int i=0;i<lensCount;i++)
        {
            Refraction* p=map+i;
            int offset=p->source;
            if(stride!=w) offset+=(offset/w)*(stride-w);
            uint* s=raw+offset;
            uint c=Mix(Mix(s[0],s[1],p->fx),Mix(s[stride],s[stride+1],p->fx),p->fy);
            int step=p->aaX+stride*p->aaY;
            if(step!=0){
                uint* near=s+(p->fx>>7)+stride*(p->fy>>7);
                c=Mix(c,Mix(near[-step],near[step],128),87);
            }
            uint q=Scale(c|0xff000000,p->transmit+1u)|0xff000000;
            if(q!=target[i])different++;
            target[i]=q;
        }
        liveBackdrop=true;
        BackgroundChanged=first || different!=0;
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    static void GlassPixel(uint* d,uint source,uint mix,byte block)
    {
        uint color=*d;
        if(color==0){*d=Scale(source,mix);return;}
        uint shade=Math.Max(block,Math.Min(255,((color>>8)&255)*2));
        if(shade==255)return;
        uint glass=Mix(source,color|0xff000000,shade);
        *d=Mix(color,glass,mix);
    }
    void Lens(uint* dst)
    {
        if(!HasBackdrop) return;
        fixed(Refraction* map=lens)
        fixed(uint* target=refracted)
        fixed(byte* opacity=coverage)
        for(int i=0;i<lensCount;i++)
        {
            Refraction* p=map+i;
            int k=p->output;
            uint value=target[i],alpha=p->mix+1u;
            GlassPixel(dst+k,value,alpha,opacity[k]);
            if(!smallGlass)continue;
            GlassPixel(dst+k+1,value,alpha,opacity[k+1]);
            k+=Width;
            GlassPixel(dst+k,value,alpha,opacity[k]);
            GlassPixel(dst+k+1,value,alpha,opacity[k+1]);
        }
    }
}
