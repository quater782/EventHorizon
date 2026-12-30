using System;

// Only an orientation or material change traces the surface. Normal frames
// advect emissivity in the plane of the disk and reuse camera-space rays.
internal sealed unsafe partial class Scene
{
    // Cooler approaching gas and warmer receding gas. The last entry is the hot core.
    static readonly uint[][] Spectra={
        new uint[]{0xff384771,0xff91bbe0,0xffe8f5ff,0xff744763,0xffeba988,0xffffecd1,0xfffffdf5},
        new uint[]{0xff145968,0xff58dacc,0xffddfff7,0xff674684,0xffc795ff,0xfff4deff,0xfffcfffd},
        new uint[]{0xff8e3a25,0xffffb869,0xffffead1,0xff781b36,0xffef6741,0xffffcf8f,0xfffff9e3},
        new uint[]{0xff37404c,0xffafbcca,0xfff1f6fc,0xff343746,0xffa5a1ad,0xffeee9e3,0xfffdfdff}
    };
    internal static int Swatch(int i,int j){return (int)(Spectra[i][j]&0xffffff);}
    internal uint Cool {get{return Spectra[Palette][1];}}
    internal uint Warm {get{return Spectra[Palette][4];}}
    internal uint Pearl {get{return Spectra[Palette][2];}}

    const int SkyRows=299;
    struct Light
    {
        internal float flux,thermal,ring,opacity,occ;
        internal int uv;
    }
    Light[] lightField;
    float[] glare,blur;
    uint[] colors;
    int rayCount,filmPalette=-1;

    void Film()
    {
        // Smooth exposure shoulder avoids hard clipping in the approaching arc.
        if(filmPalette==Palette) return;
        filmPalette=Palette;
        if(colors==null) colors=new uint[64*1024];
        uint[] p=Spectra[Palette];
        for(int i=0;i<64;i++)
        {
            uint t=(uint)(256*i/63);
            uint a=Mix(p[3],p[0],t),b=Mix(p[4],p[1],t),c=Mix(p[5],p[2],t);
            for(int j=0;j<1024;j++)
            {
                double f=j*.004;
                uint value=Mix(a,b,(uint)(256*Ease((f-.04)/.58)));
                value=Mix(value,c,(uint)(256*Ease((f-.37)/1.10)));
                value=Mix(value,p[6],(uint)(256*Ease((f-1.11)/1.7)));
                double lum=(1-Math.Exp(-f*3.6))*.96+.04*Ease(f/1.8);
                colors[i*1024+j]=Scale(value,(uint)(256*lum+.5));
            }
        }
    }
    uint Expose(double flux,int heat,double cover,double taper)
    {
        int shade=Math.Min(1023,(int)(flux*250));
        uint p=colors[heat*1024+shade];
        uint a=Math.Max(p>>24,(uint)(cover*255+.5));
        uint under=Scale(0xff040611,a-(p>>24));
        return Scale(((p+under)&0xffffff)|(a<<24),(uint)(taper*256));
    }

    static void BlurLight(float[] source,float[] target,int w,int h,int radius,bool vertical)
    {
        int stride=vertical?w:1,step=vertical?1:w,limit=vertical?h:w;
        float scale=1f/(2*radius+1);
        for(int j=0;j<(vertical?w:h);j++)
        {
            int start=j*step;
            double sum=0;
            for(int x=-radius;x<limit;x++)
            {
                if(x+radius<limit) sum+=source[start+(x+radius)*stride];
                if(x>radius) sum-=source[start+(x-radius-1)*stride];
                if(x>=0) target[start+x*stride]=(float)Math.Max(0,sum*scale);
            }
        }
    }
    int refine=-1;
    internal bool Refining { get {return refine>=0;} }
    internal void FinishOrbit()
    {
        if(Draft && refine<0){
            Array.Clear(lightField,0,lightField.Length);
            Array.Clear(glare,0,glare.Length);
            Array.Clear(foreground,0,foreground.Length);
            refine=0;
        }
    }
    void Polish()
    {
        if(refine<0) return;
        if(refine<SkyRows)
        {
            TraceRows(refine,Math.Min(refine+16,SkyRows),false);
            refine+=16;
            return;
        }
        Draft=false;
        refine=-1;
        ResolveSky();
    }
    void ShadeSky()
    {
        int n=Width*SkyRows;
        if(lightField==null)
        {
            lightField=new Light[n];glare=new float[n];blur=new float[n];
            rays=new Ray[n];foreground=new byte[Width*Height];
        }
        Film();
        refine=-1;
        if(!Draft){
            Array.Clear(lightField,0,n);Array.Clear(foreground,0,n);
            Array.Clear(glare,0,n);
        }
        TraceRows(0,SkyRows,Draft);
        ResolveSky();
    }
    void TraceRows(int start,int end,bool quick)
    {
        double radius=ViewRadius,rs=radius/LightCone.Critical;
        int extent=(int)(rs*10.65)+1;
        int left=Math.Max(0,Cx-extent)&~1,right=Math.Min(Width,Cx+extent);
        int step=quick?2:1;
        for(int y=start;y<end;y+=step)
        for(int x=left;x<right;x+=step)
        {
            int k=y*Width+x;
            double dx=x+.5-Cx,dy=y+.5-Cy,d=Math.Sqrt(dx*dx+dy*dy);
            if(d>rs*10.55)continue;
            Light m=TracePixel(dx,dy,d,radius,rs,quick);
            if(!quick && (m.opacity>0 || Math.Abs(d-radius)<6))
            {
                // A rotated four-sample footprint suppresses subpixel disk banding.
                Light b=TraceOffset(dx+.36,dy+.12,radius,rs);
                Light c=TraceOffset(dx-.12,dy+.36,radius,rs);
                Light e=TraceOffset(dx-.36,dy-.12,radius,rs);
                Light f=TraceOffset(dx+.12,dy-.36,radius,rs);
                if(m.opacity<.005f) m.uv=b.opacity>0?b.uv:c.opacity>0?c.uv:e.opacity>0?e.uv:f.uv;
                m.flux=(b.flux+c.flux+e.flux+f.flux)*.25f;
                m.thermal=(b.thermal+c.thermal+e.thermal+f.thermal)*.25f;
                m.ring=(b.ring+c.ring+e.ring+f.ring)*.25f;
                m.opacity=(b.opacity+c.opacity+e.opacity+f.opacity)*.25f;
            }
            lightField[k]=m;
            foreground[k]=(byte)(m.occ*219);
            glare[k]=Math.Min(3,m.flux+m.ring);
        }
    }
    void ResolveSky(bool reuse=false)
    {
        int n=Width*SkyRows,step=Draft?2:1;
        double radius=ViewRadius;
        Array.Clear(idle,0,n);
        if(!Draft && !reuse)
        {
        BlurLight(glare,blur,Width,SkyRows,3,false);
        BlurLight(blur,glare,Width,SkyRows,3,true);
        for(int i=0;i<n;i++) lightField[i].ring+=glare[i]*.068f;
        for(int pass=0;pass<2;pass++)
        {
            BlurLight(glare,blur,Width,SkyRows,12,false);
            BlurLight(blur,glare,Width,SkyRows,12,true);
        }
        }
        rayCount=0;
        for(int y=0;y<SkyRows;y+=step)
        for(int x=0;x<Width;x+=step)
        {
            int k=y*Width+x;
            var l=lightField[k];
            double dx=x+.5-Cx,dy=y+.5-Cy,d=Math.Sqrt(dx*dx+dy*dy);
            if(Draft && d>radius*(10.55/LightCone.Critical))continue;
            double radial=Ease((d-radius+8)/11);
            double taper=Ease((Math.Min(x,Width-1-x)-7)/25.0)*Ease((Math.Min(y,SkyRows-1-y)-7)/24.0);
            double halo=glare[k]*(Draft?.095:.155)*radial;
            double baseLight=l.ring*Ease((d-radius+9)/6)+halo;
            // Near the critical curve one pixel covers many orbits. Integrate
            // its unresolved light instead of flashing one texture address.
            double contrast=.20+.80*Ease((Math.Abs(d-radius)-1.5)/14);
            baseLight+=l.flux*(1-contrast)*.92;
            double cover=Math.Max(Ease((radius*1.97-d)/(radius*.68)),l.opacity*.94);
            if(cover<=0 && baseLight<.001 && l.flux<.001) continue;
            int heat=(int)(63*Clamp01(l.thermal+.012));
            uint dim=Expose(.19*contrast*l.flux+baseLight,heat,cover,taper);
            uint bright=Expose(2.50*contrast*l.flux+baseLight,heat,cover,taper);
            if(bright!=dim && l.flux>.005)
                rays[rayCount++]=new Ray{Pixel=k,UV=l.uv,Dim=dim,Bright=bright};
            idle[k]=Mix(dim,bright,128);
        }
        if(Draft)
        {
            // A photon's caustic is thinner than the moving camera grid.
            // Cover only the narrow annulus at full raster resolution.
            PrepareRim(radius);

        }
        if(!reuse)lensCount=0;
    }

    struct RimSample
    {
        internal int pixel;
        internal uint light;
    }
    readonly RimSample[] rimSpans=new RimSample[4096];
    int rimCount;
    void PrepareRim(double radius)
    {
        rimCount=0;
        int limit=(int)(radius+4);
        for(int j=-limit;j<=limit;j++)
        for(int i=-limit;i<=limit;i++)
        {
            double dx=i+.5,dy=j+.5;
            double d=Math.Sqrt(dx*dx+dy*dy);
            double gap=Math.Abs(d-radius);
            if(gap>3.5)continue;
            int k=(Cy+j)*Width+Cx+i;
            int near=(Cy+j&~1)*Width+(Cx+i&~1);
            double side=(dx*cr+dy*sr)/d;
            double depth=lightField[near].occ;
            double strength=(1.04-.19*side)*(1-.94*depth);
            double spec=1/(1+gap*gap*1.23);
            double veil=.48*Ease((3.5-gap)/3.5);
            uint core=Mix(Pearl,Mix(Warm,0xffffffff,160),(uint)(256*Ease(.5+.53*side)));
            core=Mix(core,0xfffffff7,(uint)(140*spec));
            uint light=Scale(core,(uint)(256*Clamp01((.91*spec+veil)*strength)));
            rimSpans[rimCount++]=new RimSample{pixel=k,light=light};
        }
    }
    void Reconstruct(uint* dst)
    {
        for(int y=0;y<SkyRows-1;y+=2)
        {
            uint* a=dst+y*Width;
            for(int x=0;x<Width-2;x+=2)
            {
                uint h=Mix(a[x],a[x+2],128);
                a[x+1]=h;
                a[x+Width]=Mix(a[x],a[x+Width*2],128);
                a[x+Width+1]=Mix(h,Mix(a[x+Width*2],a[x+Width*2+2],128),128);
            }
        }
        for(int i=0;i<rimCount;i++)
        {
            int k=rimSpans[i].pixel;
            dst[k]=Over(dst[k],rimSpans[i].light);
        }
    }
    Light TraceOffset(double dx,double dy,double radius,double rs)
    {
        return TracePixel(dx,dy,Math.Sqrt(dx*dx+dy*dy),radius,rs);
    }
    static readonly double[] octant=MakeOctant();
    static double[] MakeOctant()
    {
        var a=new double[2049];
        for(int i=0;i<=2048;i++)a[i]=Math.Atan(i/2048.0);
        return a;
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    static double Azimuth(double y,double x)
    {
        double u=Math.Abs(x),v=Math.Abs(y);
        double t=(v>u?u/v:v/u)*2048;
        int i=(int)t;
        double a=i>=2048?Math.PI/4:octant[i]+(octant[i+1]-octant[i])*(t-i);
        if(v>u)a=Math.PI/2-a;
        if(x<0)a=Math.PI-a;
        return y<0?-a:a;
    }
    Light TracePixel(double dx,double dy,double d,double radius,double rs,bool quick=false)
    {
            double b=d/rs;
            if(b>10.55) return new Light();
            double ca=(dx*cr+dy*sr)/d,sa=(dy*cr-dx*sr)/d;
            double phi=Azimuth(si,sa*ci);
            double col=LightCone.Column(b);
            double power=0,temp=0,opacity=0,near=0;
            int uv=0;
            for(int order=b>3.5?0:2;order>=0;order--)
            {
                double j=phi*(256/Math.PI)+order*256;
                double u=LightCone.Trace(col,j);
                if(u<=1/9.76 || u>=1/2.94) continue;
                double r=1/u;
                double sin=si/Math.Sqrt(si*si+sa*sa*ci*ci),cos=sa*ci*sin/si;
                double az=Azimuth(sa,ca*si)+order*Math.PI;
                double g=Math.Sqrt(1-1.5*u)/(1+b*ca*ci*u*Math.Sqrt(.5*u));
                // Phase locked radial structure. Distant filaments are band limited.
                // Filter out radial harmonics that alias on the interactive grid.
                double f=quick?1+.135*Math.Sin(9*r+1.8*sa*sin/si*((order&1)==0?1:-1)):
                    1+.20*Math.Sin(16*r+1.8*Math.Sin(az))+.12*Math.Cos(39*r)+.065*Math.Sin(78*r);
                double weight=Ease((r-2.94)/.32)*Ease((9.76-r)/2.8)*(order==0?1:.87);
                double e=1.47*15.21*u*u*g*g*f;
                power=Lerp(power,e,weight);
                temp=Lerp(temp,Clamp01((g-.61)*1.5+.10-.11*ca),weight);
                opacity=Lerp(opacity,1,weight);
                if(weight>.035)
                {
                    int row=Math.Min(Bands-1,(int)((r-2.94)*(Bands-1)/6.82+.5));
                    int coord=(int)(az*(Columns*256/Tau))&(Columns*256-1);
                    uv=(row<<17)|coord;
                }
                if(order==0) near=weight*Ease((cos-.03)/.47);
            }
            double gap=Math.Abs(d-radius);
            double ring=gap>21?0:quick?.125*Ease((5-gap)/5):(3.1*Math.Exp(-gap/.55)+.31*Math.Exp(-gap/2.25)+
                         .12*Math.Exp(-Math.Abs(d-radius*1.047)/.62))*(1-.42*ca)*(1-.96*near);
            return new Light{flux=(float)power,thermal=(float)Lerp(.45-.33*ca,temp,opacity),
                ring=(float)ring,opacity=(float)opacity,uv=uv,occ=(float)near};
    }
}
