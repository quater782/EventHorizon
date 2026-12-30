using System;

// A local thin source plane behind the hole. The bending angle comes from the
// asymptote of the same null rays used to intersect the gas. We limit its field
// to the visible patch, falling back to transparent glass at the patch edge.
internal sealed unsafe partial class Scene
{
    struct Refraction
    {
        internal int output;
        internal ushort sx,sy;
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
        uint p=idle[y*Width+x];
        return (p>>24)>250 && ((p>>8)&255)>38;
    }
    bool liveBackdrop;
    internal bool HasBackdrop {get{return liveBackdrop && lensCount>0;}}
    internal uint LensWeight=256;
    // Ten ticks bound the usefulness of a captured patch. Fade only the
    // lens after six missed ticks, preserving the rest of the scene.
    internal bool AgeBackdrop(double age)
    {
        if(age>=10*Pet.Period){
            if(HasBackdrop){LensWeight=0;ForgetBackdrop(true);}
            return false;
        }
        double fraction=Math.Max(0,Math.Min(1,(10*Pet.Period-age)/(4*Pet.Period)));
        uint gain=(uint)(256*fraction*fraction*(3-2*fraction)+.5);
        LensWeight=Math.Min(gain,LensWeight+64);
        return true;
    }
    internal void ForgetBackdrop(bool keepPlanes=false)
    {
        if(refracted!=null){
            Array.Clear(refracted,0,refracted.Length);
            if(portal!=null) Array.Clear(portal,0,portal.Length);
        }
        BackgroundChanged=false;
        if(!keepPlanes){slideReady=false;LensWeight=256;}
        // Keep the geometry through hover/typing transitions, never pixels.
        liveBackdrop=false;
    }
    internal void DropLensCache()
    {
        ForgetBackdrop();
        refracted=null;lens=null;slideSky=slideFront=null;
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
            lens[lensCount++]=new Refraction{output=k,sx=(ushort)i,sy=(ushort)j,
                fx=(byte)((u-i)*256),fy=(byte)((v-j)*256),
                aaX=(sbyte)(filter?Math.Round(dx/d):0),aaY=(sbyte)(filter?Math.Round(dy/d):0),
                mix=(byte)(255*opacity),transmit=(byte)Lerp(a.light,b.light,f)};
        }
    }
    // Called only with transient, opaque BGRA at the host's actual sample size.
    // The patch itself is never retained. Keep just the warped display pixels.
    internal void Backdrop(uint* raw,int w,int h,int stride,int dx=0,int dy=0)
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
        // The map already validates the four taps at its own origin.
        bool first=!liveBackdrop,offset=dx!=0 || dy!=0;
        fixed(Refraction* map=lens)
        fixed(uint* target=refracted)
        for(int i=0;i<lensCount;i++)
        {
            Refraction* p=map+i;
            // Reproject the same world pixel into the freshest patch. If a
            // fast move exposed a new strip, leave it transparent until the
            // next read. Never sample off the DIB or paint a black rectangle.
            int sx=p->sx+dx,sy=p->sy+dy;
            if(offset && ((uint)sx>=(uint)(w-1) || (uint)sy>=(uint)(h-1) ||
               ((p->aaX!=0 || p->aaY!=0) && (sx==0 || sy==0 || sx>=w-2 || sy>=h-2)))){
                if(target[i]!=0)different++;
                target[i]=0;
                continue;
            }
            uint* s=raw+sy*stride+sx;
            uint c=Bilinear(s,stride,p->fx,p->fy);
            int step=p->aaX+stride*p->aaY;
            if(step!=0){
                uint* near=s+(p->fx>>7)+stride*(p->fy>>7);
                c=Mix(c,Mix(near[-step],near[step],128),87);
            }
            uint q=(p->transmit==255?c:Scale(c,p->transmit+1u))|0xff000000;
            if(q!=target[i])different++;
            target[i]=q;
        }
        liveBackdrop=true;
        BackgroundChanged=first || different!=0;
    }
    // During a drag only the window origin and the refracted source need
    // refreshing between simulation ticks. Keep two synthetic planes; neither
    // contains the captured background. Do not advance any animation twice.
    uint[] slideSky,slideFront;
    bool slideReady;
    internal bool CanSlide { get {return slideReady;} }
    void SplitFrame(uint* dst)
    {
        if(slideSky==null){
            slideSky=new uint[Width*SkyRows];slideFront=new uint[Width*Height];
        }
        fixed(uint* sky=slideSky)Native.Copy(sky,dst,slideSky.Length*4);
        for(int i=0;i<slideSky.Length;i++)dst[i]=0;
    }
    void SaveFront(uint* dst)
    {
        fixed(uint* front=slideFront)Native.Copy(front,dst,slideFront.Length*4);
        // The host samples its final drag position now, then calls Slide
        // to combine these planes with the correctly registered background.
        slideReady=true;
    }
    internal void Slide(uint* dst)
    {
        int count=Width*SkyRows;
        fixed(uint* sky=slideSky)fixed(uint* front=slideFront){
            Native.Copy(dst,sky,4*count);
            Lens(dst);
            for(int i=0;i<count;i++){
                uint p=front[i];
                if(p!=0)dst[i]=Over(dst[i],p);
            }
            Native.Copy(dst+count,front+count,4*(slideFront.Length-count));
        }
    }
    void Lens(uint* dst)
    {
        if(!HasBackdrop || LensWeight==0) return;
        fixed(Refraction* map=lens)
        fixed(uint* target=refracted)
        for(int i=0;i<lensCount;i++)
        {
            Refraction* p=map+i;
            int k=p->output;
            uint value=target[i],alpha=((p->mix+1u)*LensWeight)>>8;
            if(value==0)continue;
            // Put the refracted source underneath the premultiplied gas.
            // A brightness threshold here used to punch unrefracted holes
            // in smooth highlights and turn text into dashed contours.
            uint bg=alpha==256?value:Scale(value,alpha);
            dst[k]=Over(bg,dst[k]);
            if(!smallGlass)continue;
            dst[k+1]=Over(bg,dst[k+1]);
            k+=Width;
            dst[k]=Over(bg,dst[k]);
            dst[k+1]=Over(bg,dst[k+1]);
        }
    }
}
