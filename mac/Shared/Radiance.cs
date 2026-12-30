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
    byte[] coverage;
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
    // One coarse ray covers about 1.2 displayed pixels at 40%. The
    // critical curve stays at native resolution even during a fast drag.
    internal int ViewSize=100;
    int grid=2;
    int GridPixel(int x,int y){return (y-y%grid)*Width+(x-x%grid);}
    int refine=-1,blendSky;
    uint[] movingGas;
    internal bool Refining { get {return refine>=0 || blendSky>0;} }
    // Cross-fade only the projected gas. Never freeze the lens, a keyboard
    // event or the scene behind the pet in the detail transition.
    void Settle(uint* dst)
    {
        if(refine==SkyRows+3) {
            if(movingGas==null)movingGas=new uint[Width*SkyRows];
            fixed(uint* p=movingGas)Native.Copy(p,dst,movingGas.Length*4);
        }else if(blendSky>0){
            uint alpha=(uint)(256*Ease(--blendSky/4.0));
            if(alpha==0)return;
            fixed(uint* p=movingGas)
            for(int k=0;k<movingGas.Length;k++)
                if(p[k]!=dst[k])dst[k]=Mix(dst[k],p[k],alpha);
        }
    }
    internal void FinishOrbit()
    {
        if(Draft && refine<0){
            Array.Clear(lightField,0,lightField.Length);
            Array.Clear(glare,0,glare.Length);
            refine=0;
        }
    }
    void Polish()
    {
        if(refine<0) return;
        // Decouple the address grid, multisampling, glare and resolve. A
        // fixed number of rows used to produce spikes over the bright disk.
        if(projectionStep!=1){Geometry();return;}
        if(refine<SkyRows)
        {
            refine=TraceRows(refine,SkyRows,false,Math.Abs(si)<.034?14000:23000);
            return;
        }
        if(refine<SkyRows+3){Scatter(refine++-SkyRows);return;}
        Draft=false;
        refine=-1;
        blendSky=4;
        ResolveSky(true);
    }
    void ShadeSky()
    {
        int n=Width*SkyRows;
        if(lightField==null)
        {
            lightField=new Light[n];glare=new float[n];blur=new float[n];
            rays=new Ray[n];foreground=new byte[Width*Height];coverage=new byte[Width*Height];
        }
        Film();
        refine=-1;blendSky=0;
        if(!Draft){
            Array.Clear(lightField,0,n);
            Array.Clear(glare,0,n);
        }
        grid=ViewSize<=50?3:2;
        TraceRows(0,SkyRows,Draft);
        ResolveSky();
    }
    int TraceRows(int start,int end,bool quick,int budget=int.MaxValue)
    {
        double radius=ViewRadius,rs=radius/LightCone.Critical;
        double edge=ScreenRadius(rs*10.55);
        int extent=(int)edge+1;
        int step=quick?grid:1;
        int left=Math.Max(0,Cx-extent)/step*step,right=Math.Min(Width,Cx+extent);
        bool grazing=quick && Math.Abs(si)<.18;
        double belt=4+Math.Max(.034,Math.Abs(si))*edge;
        for(int y=start;y<end;y+=step)
        {
            for(int x=left;x<right;x+=step)
            {
                int k=y*Width+x;
                double dx=x+.5-Cx,dy=y+.5-Cy,d=Math.Sqrt(dx*dx+dy*dy);
                if(d>edge)continue;
                budget--;
                Light m=TracePixel(dx,dy,d,radius,rs,quick);
                if(grazing && Math.Abs(dy*cr-dx*sr)<belt)
                {
                    // A narrow projected disk can fall completely between rows.
                    // Integrate across the disk normal only in that band.
                    double z=step*.34;
                    Light a=TraceQuick(dx+z*sr,dy-z*cr,radius,rs);
                    Light c=TraceQuick(dx-z*sr,dy+z*cr,radius,rs);
                    m=Average(a,m,c);
                }
                if(!quick && (m.opacity>0 || Math.Abs(d-radius)<6))
                {
                    budget-=4;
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
                glare[k]=Math.Min(3,m.flux+m.ring);
            }
            if(budget<=0)return y+step;
        }
        return end;
    }
    Light TraceQuick(double x,double y,double radius,double rs)
    {
        return TracePixel(x,y,Math.Sqrt(x*x+y*y),radius,rs,true);
    }
    static Light Average(Light a,Light b,Light c)
    {
        int uv=b.opacity>=a.opacity && b.opacity>=c.opacity?b.uv:a.opacity>c.opacity?a.uv:c.uv;
        return new Light {flux=(a.flux+2*b.flux+c.flux)*.25f,thermal=(a.thermal+2*b.thermal+c.thermal)*.25f,
            ring=(a.ring+2*b.ring+c.ring)*.25f,opacity=(a.opacity+2*b.opacity+c.opacity)*.25f,
            occ=(a.occ+2*b.occ+c.occ)*.25f,uv=uv};
    }
    void InterpolateMask(byte[] m)
    {
        // Filter the optical depth on the same footprint as the visible gas.
        // Otherwise bright source planes reveal square holes along a dim arc.
        int step=grid;
        fixed(byte* data=m)
        for(int y=0;y<SkyRows;y+=step)
        {
            byte* p=data+y*Width;
            for(int i=0;i<Width-step;i+=step){
                int a=p[i],b=p[i+step];
                if((a|b)==0)continue;
                if(step==2)p[i+1]=(byte)((a+b+1)>>1);
                else {p[i+1]=(byte)((a+a+b+1)/3);p[i+2]=(byte)((a+b+b+1)/3);}
            }
            if(y==0)continue;
            byte* q=p-step*Width;
            for(int i=0;i<Width;i++){
                int a=q[i],b=p[i];
                if((a|b)==0)continue;
                if(step==2)q[Width+i]=(byte)((a+b+1)>>1);
                else {q[Width+i]=(byte)((a+a+b+1)/3);q[Width*2+i]=(byte)((a+b+b+1)/3);}
            }
        }
    }
    void Scatter(int pass)
    {
        int kernel=pass==0?3:12;
        BlurLight(glare,blur,Width,SkyRows,kernel,false);
        BlurLight(blur,glare,Width,SkyRows,kernel,true);
        if(pass==0)
            for(int i=0;i<glare.Length;i++)lightField[i].ring+=glare[i]*.068f;
    }
    void ResolveSky(bool reuse=false)
    {
        int n=Width*SkyRows,step=Draft?grid:1;
        double radius=ViewRadius;
        Array.Clear(idle,0,n);
        Array.Clear(coverage,0,n);
        Array.Clear(foreground,0,n);
        double edge=ScreenRadius(radius*10.55/LightCone.Critical);
        if(!Draft && !reuse)
            for(int pass=0;pass<3;pass++)Scatter(pass);
        rayCount=0;
        for(int y=0;y<SkyRows;y+=step)
        for(int x=0;x<Width;x+=step)
        {
            int k=y*Width+x;
            var l=lightField[k];
            double dx=x+.5-Cx,dy=y+.5-Cy,d=Math.Sqrt(dx*dx+dy*dy);
            if(Draft && d>edge)continue;
            if(l.opacity>0) {
                byte block=(byte)(255*l.opacity),front=(byte)(l.occ*230);
                coverage[k]=block;foreground[k]=front;
            }
            double taper=Ease((Math.Min(x,Width-1-x)-7)/25.0)*Ease((Math.Min(y,SkyRows-1-y)-7)/24.0);
            Ray r=ShadeRay(k,l,d,radius,taper,glare[k]);
            if(r.Bright!=r.Dim && l.flux>.005)rays[rayCount++]=r;
            idle[k]=Mix(r.Dim,r.Bright,128);
        }
        baseRays=rayCount;
        if(Draft)
        {
            InterpolateMask(coverage);InterpolateMask(foreground);
            PrepareRim(radius);
            SharpenArc(radius);
        }
    }
    int baseRays;
    Ray ShadeRay(int k,Light l,double d,double radius,double taper,double scatter)
    {
        double radial=Ease((d-radius+8)/11);
        double halo=scatter*(Draft?.095:.155)*radial;
        double baseLight=l.ring*Ease((d-radius+9)/6)+halo;
        // Near the critical curve one pixel covers many orbits. Integrate
        // its unresolved light instead of flashing one texture address.
        double contrast=.20+.80*Ease((Math.Abs(d-radius)-1.5)/14);
        if(Draft)contrast*=.83;
        if(Math.Abs(si)<.23)contrast*=.34+.66*Ease(Math.Abs(si)/.23);
        baseLight+=l.flux*(1-contrast)*.92;
        double cover=Math.Max(Ease((radius*1.97-d)/(radius*.68)),l.opacity*.94);
        if(cover<=0 && baseLight<.001 && l.flux<.001)return new Ray{Pixel=k};
        int heat=(int)(63*Clamp01(l.thermal+.012));
        uint dim=Expose(.19*contrast*l.flux+baseLight,heat,cover,taper);
        uint bright=Expose(2.50*contrast*l.flux+baseLight,heat,cover,taper);
        return new Ray{Pixel=k,UV=l.uv,Dim=dim,Bright=bright};
    }
    void SharpenArc(double radius)
    {
        // Trace the missing samples along the counter-image's boundaries.
        // They are sparse, but far too sharp for square magnification.
        int limit=(int)radius+27;
        double rs=radius/LightCone.Critical;
        for(int j=-limit;j<limit;j++)
        for(int i=-limit;i<limit;i++)
        {
            double x=i+.5,y=j+.5,d2=x*x+y*y;
            if(d2<(radius+3.6)*(radius+3.6) || d2>limit*limit)continue;
            int k=(Cy+j)*Width+Cx+i;
            if(k==GridPixel(Cx+i,Cy+j))continue;
            int c=coverage[k];
            if((c==0 || c==255) && c==coverage[k-1] && c==coverage[k+1] &&
                c==coverage[k-Width] && c==coverage[k+Width])continue;
            double d=Math.Sqrt(d2);
            Light l=TracePixel(x,y,d,radius,rs,true);
            coverage[k]=(byte)(255*l.opacity);foreground[k]=(byte)(230*l.occ);
            rays[rayCount++]=ShadeRay(k,l,d,radius,1,Math.Min(3,l.flux+l.ring));
        }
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
            double side=ci*(dx*cr+dy*sr)/d;
            double depth=foreground[k]/230.0;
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
        int step=grid;
        for(int y=0;y<SkyRows;y+=step)
        {
            uint* a=dst+y*Width;
            for(int x=0;x<Width-step;x+=step)
            {
                uint l=a[x],r=a[x+step];
                if((l|r)==0)continue;
                if(step==2){
                    a[x+1]=Mix(l,r,128);
                }else{
                    a[x+1]=Mix(l,r,85);a[x+2]=Mix(l,r,171);
                }
            }
            if(y==0)continue;
            uint* b=a-step*Width;
            for(int x=0;x<Width;x++)
            {
                uint l=b[x],r=a[x];
                if((l|r)==0)continue;
                if(step==2){
                    b[x+Width]=Mix(l,r,128);
                }else{
                    b[x+Width]=Mix(l,r,85);b[x+Width*2]=Mix(l,r,171);
                }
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
        // A razor-thin plane is singular exactly edge-on. Integrate the two
        // faces of a narrow slab at grazing incidence instead of flipping the
        // optical branch when the eye crosses the equator.
        double b=RayRadius(d)/rs;
        if(b>10.55)return new Light();
        const double half=.034;
        if(Math.Abs(si)>=half)return Plane(dx,dy,d,radius,b,si,quick);
        Light a=Plane(dx,dy,d,radius,b,-half,quick),c=Plane(dx,dy,d,radius,b,half,quick);
        float w=(float)Ease((si+half)/(2*half));
        return new Light {flux=a.flux+(c.flux-a.flux)*w,thermal=a.thermal+(c.thermal-a.thermal)*w,
            ring=a.ring+(c.ring-a.ring)*w,opacity=a.opacity+(c.opacity-a.opacity)*w,
            occ=a.occ+(c.occ-a.occ)*w,uv=a.flux*(1-w)>c.flux*w?a.uv:c.uv};
    }
    Light Plane(double dx,double dy,double d,double radius,double b,double tilt,bool quick)
    {
            double ca=(dx*cr+dy*sr)/d,sa=(dy*cr-dx*sr)/d;
            double side=tilt<0?-sa:sa;
            double abs=Math.Abs(tilt);
            double phi=Azimuth(abs,side*ci);
            double col=LightCone.Column(b);
            double power=0,temp=0,opacity=0,near=0;
            int uv=0;
            for(int order=b>3.5?0:2;order>=0;order--)
            {
                double j=phi*(256/Math.PI)+order*256;
                double u=LightCone.Trace(col,j);
                if(u<=1/9.76 || u>=1/2.94) continue;
                double r=1/u;
                double inv=1/Math.Sqrt(tilt*tilt+side*side*ci*ci),cos=side*ci*inv;
                double az=Azimuth(side,ca*abs)+order*Math.PI-Bearing*Rad;
                double g=Math.Sqrt(1-1.5*u)/(1+b*ca*ci*u*Math.Sqrt(.5*u));
                // Phase locked radial structure. Distant filaments are band limited.
                // Filter out radial harmonics that alias on the interactive grid.
                double f=quick?1+.135*Math.Sin(13*r+1.8*Math.Sin(az)):
                    1+.20*Math.Sin(16*r+1.8*Math.Sin(az))+.12*Math.Cos(39*r)+.065*Math.Sin(78*r);
                double weight=Ease((r-2.94)/.32)*Ease((9.76-r)/2.8)*(order==0?1:.87);
                double e=1.47*15.21*u*u*g*g*f;
                power=Lerp(power,e,weight);
                temp=Lerp(temp,Clamp01((g-.61)*1.5+.10-.11*ca*ci),weight);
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
                         .12*Math.Exp(-Math.Abs(d-radius*1.047)/.62))*(1-.42*ca*ci)*(1-.96*near);
            return new Light{flux=(float)power,thermal=(float)Lerp(.45-.33*ca*ci,temp,opacity),
                ring=(float)ring,opacity=(float)opacity,uv=uv,occ=(float)near};
    }
}
