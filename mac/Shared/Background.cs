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
    }
    Refraction[] lens;
    uint[] refracted;
    int lensCount,sourceWidth,sourceHeight;
    internal bool HasBackdrop {get{return refracted!=null && lensCount>0;}}
    internal void ForgetBackdrop()
    {
        if(refracted!=null) Array.Clear(refracted,0,refracted.Length);
        refracted=null;lens=null;
        lensCount=sourceWidth=sourceHeight=0;
    }
    void BuildBackground()
    {
        lensCount=0;
        if(sourceWidth==0 || Draft) return;
        if(lens==null) lens=new Refraction[Width*SkyRows];
        double r=ViewRadius;
        for(int y=1;y<SkyRows-1;y++)
        for(int x=1;x<Width-1;x++)
        {
            double dx=x+.5-Cx,dy=y+.5-Cy,d=Math.Sqrt(dx*dx+dy*dy);
            if(d<=r+.8 || d>=r*3.48) continue;
            int k=y*Width+x;
            double angle=LightCone.Deflection(LightCone.Column(d*LightCone.Critical/r));
            // Finite-distance, bounded screen projection. The secondary image
            // crosses the optical axis. Back-facing rays see the dark sky.
            double outer=Ease((3.48-d/r)/1.28);
            double near=Ease((d/r-1.015)/.25);
            double trust=Ease((Math.Cos(angle)+.82)/.75);
            double delta=r*(.86+.42*near)*Math.Sin(angle)*outer;
            double radius=d*Math.Cos(angle*outer*.71)-delta;
            double u=(Cx+radius*dx/d)*sourceWidth/Width-.5;
            double v=(Cy+radius*dy/d)*sourceHeight/SkyRows-.5;
            if(u<0 || u>=sourceWidth-1 || v<0 || v>=sourceHeight-1) continue;
            int i=(int)u,j=(int)v;
            double edge=Ease(Math.Min(Math.Min(x,Width-1-x),Math.Min(y,SkyRows-1-y))/22.0);
            double opacity=outer*trust*edge*Ease((d-r-1)/5);
            double pass=1-lightField[k].opacity;
            if(opacity<.01 || pass<=.01) continue;
            lens[lensCount++]=new Refraction{output=k,source=j*sourceWidth+i,
                fx=(byte)((u-i)*256),fy=(byte)((v-j)*256),
                mix=(byte)(255*opacity*pass),transmit=(byte)(112+139*near)};
        }
    }
    // Called only with transient, opaque BGRA at the host's actual sample size.
    // The patch itself is never retained. Keep just the warped display pixels.
    internal void Backdrop(uint* raw,int w,int h,int stride)
    {
        if(raw==null || w<3 || h<3 || w>Width || h>SkyRows || stride<w)
        { ForgetBackdrop();return; }
        if(Draft) return;
        if(w!=sourceWidth || h!=sourceHeight || lensCount==0)
        {
            sourceWidth=w;sourceHeight=h;
            BuildBackground();
            if(refracted==null) refracted=new uint[Width*SkyRows];
        }
        fixed(Refraction* map=lens)
        fixed(uint* target=refracted)
        for(int i=0;i<lensCount;i++)
        {
            Refraction* p=map+i;
            int offset=p->source;
            if(stride!=w) offset+=(offset/w)*(stride-w);
            uint* s=raw+offset;
            uint c=Mix(Mix(s[0],s[1],p->fx),Mix(s[stride],s[stride+1],p->fx),p->fy);
            target[i]=Scale(c|0xff000000,p->transmit)|0xff000000;
        }
    }
    void Lens(uint* dst)
    {
        if(!HasBackdrop || Draft) return;
        fixed(Refraction* map=lens)
        fixed(uint* target=refracted)
        for(int i=0;i<lensCount;i++)
        {
            Refraction* p=map+i;
            uint* d=dst+p->output;
            // Preserve emission over the secondary image even in the opaque inner annulus.
            uint glass=Mix(target[i],*d,(uint)Math.Min(215,((*d>>8)&255)*2));
            *d=Mix(*d,glass,p->mix);
        }
    }
}
