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
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    uint Expose(double flux,int heat,double cover,double taper)
    {
        int shade=Math.Min(1023,(int)(flux*250));
        uint p=colors[heat*1024+shade];
        uint a=(uint)(cover*255+.5);
        if(a<=(p>>24))return taper==1?p:Scale(p,(uint)(taper*256));
        uint under=Scale(0xff040611,a-(p>>24));
        p=((p+under)&0xffffff)|(a<<24);
        return taper==1?p:Scale(p,(uint)(taper*256));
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
    internal int ViewSize=100;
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
            refine=TraceRows(refine,SkyRows,Math.Abs(si)<.034?14000:23000);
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
        PrepareColumn();
        refine=-1;blendSky=0;
        if(Draft){LiveSky();return;}
        Array.Clear(lightField,0,n);
        Array.Clear(glare,0,n);
        TraceRows(0,SkyRows);
        ResolveSky();
    }
    int TraceRows(int start,int end,int budget=int.MaxValue)
    {
        double radius=ViewRadius,rs=radius/LightCone.Critical;
        double edge=ScreenRadius(rs*10.55);
        int extent=(int)edge+1;
        int left=Math.Max(0,Cx-extent),right=Math.Min(Width,Cx+extent);
        for(int y=start;y<end;y++)
        {
            for(int x=left;x<right;x++)
            {
                int k=y*Width+x;
                double dx=x+.5-Cx,dy=y+.5-Cy,d=Math.Sqrt(dx*dx+dy*dy);
                if(d>edge)continue;
                budget--;
                Light m=TracePixel(dx,dy,d,radius,rs);
                if(d>radius+.9 && d<radius+8.4){
                    // A counter-image can be thinner than one pixel. Use a
                    // radial footprint here; a square grid turns into dots
                    // wherever the projected circle approaches a diagonal.
                    budget-=6;
                    for(int j=-3;j<=3;j++){
                        if(j==0)continue;
                        double at=d+j*.191;
                        Light a=TracePixel(dx*(at/d),dy*(at/d),at,radius,rs);
                        if(m.uv==0 && a.opacity>.004f)m.uv=a.uv;
                        m.flux+=a.flux;m.thermal+=a.thermal;m.opacity+=a.opacity;
                        m.occ+=a.occ;m.ring+=a.ring;
                    }
                    m.flux/=7;m.thermal/=7;m.opacity/=7;m.occ/=7;m.ring/=7;
                }
                else if(m.opacity>0 || Math.Abs(d-radius)<6)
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
                    m.occ=(b.occ+c.occ+e.occ+f.occ)*.25f;
                    m.opacity=(b.opacity+c.opacity+e.opacity+f.opacity)*.25f;
                }
                if(thickness>0)ColumnLight(ref m,dx,dy,d,RayRadius(d)/rs);
                lightField[k]=m;
                glare[k]=Math.Min(3,m.flux+m.ring);
            }
            if(budget<=0)return y+1;
        }
        return end;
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
        int n=Width*SkyRows;
        double radius=ViewRadius;
        Array.Clear(idle,0,n);
        Array.Clear(coverage,0,n);
        Array.Clear(foreground,0,n);
        if(!reuse)
            for(int pass=0;pass<3;pass++)Scatter(pass);
        rayCount=0;
        for(int y=0;y<SkyRows;y++)
        for(int x=0;x<Width;x++)
        {
            int k=y*Width+x;
            var l=lightField[k];
            double dx=x+.5-Cx,dy=y+.5-Cy,d=Math.Sqrt(dx*dx+dy*dy);
            if(l.opacity>0) {
                byte block=(byte)(255*l.opacity),front=(byte)(l.occ*230);
                coverage[k]=block;foreground[k]=front;
            }
            double taper=Ease((Math.Min(x,Width-1-x)-7)/25.0)*Ease((Math.Min(y,SkyRows-1-y)-7)/24.0);
            Ray r=ShadeRay(k,l,d,radius,taper,glare[k]);
            if(r.Bright!=r.Dim && l.flux>.005)rays[rayCount++]=r;
            idle[k]=Mix(r.Dim,r.Bright,128);
        }
    }
    Ray ShadeRay(int k,Light l,double d,double radius,double taper,double scatter)
    {
        double radial=Ease((d-radius+8)/11);
        double halo=scatter*.155*radial;
        double baseLight=l.ring*Ease((d-radius+9)/6)+halo;
        // Near the critical curve one pixel covers many orbits. Integrate
        // its unresolved light instead of flashing one texture address.
        double contrast=.20+.80*Ease((Math.Abs(d-radius)-1.5)/14);
        if(Math.Abs(si)<.23)contrast*=.46+.54*Ease(Math.Abs(si)/.23);
        baseLight+=l.flux*(1-contrast)*.92;
        double cover=Math.Max(Ease((radius*1.97-d)/(radius*.68)),l.opacity*.94);
        if(cover<=0 && baseLight<.001 && l.flux<.001)return new Ray{Pixel=k};
        int heat=(int)(63*Clamp01(l.thermal+.012));
        uint dim=Expose(.19*contrast*l.flux+baseLight,heat,cover,taper);
        uint bright=Expose(2.50*contrast*l.flux+baseLight,heat,cover,taper);
        return new Ray{Pixel=k,UV=l.uv,Dim=dim,Bright=bright};
    }
    // For a given impact parameter the ray has the same radial solution
    // in every plane. Cache *addresses*, not screen colours. A moving view
    // still evaluates one ray for every output pixel, including the disk.
    const int Directions=8192,RadialBins=32,GasBins=16384;
    struct SampleAddress
    {
        public ushort a,r,taper;
    }
    struct Direction
    {
        public float cos,phase,near,sine,cosine,outer,inner,slope;
        public float low1,high1;
        public int column,baseRow;
    }
    struct Impact
    {
        public float b,frac,ring,cover,contrast,radial,dr,da,face;
        public int offset;
        public uint dark;
    }
    struct Emission
    {
        public float shift,flux,velocity,opacity,harmonics,sine,cosine,bands,heat;
        public int row;
    }
    SampleAddress[] addresses;
    Direction[] directions;
    Impact[] impacts;
    Emission[] surface;
    double[] east,north;
    void InitLive()
    {
        if(addresses!=null)return;
        addresses=new SampleAddress[Width*SkyRows];
        directions=new Direction[Directions];
        east=new double[Directions];north=new double[Directions];
        impacts=new Impact[RadialBins*320];
        surface=new Emission[GasBins/2];
        for(int i=0;i<Directions;i++){
            east[i]=Math.Cos(i*(Tau/Directions));
            north[i]=Math.Sin(i*(Tau/Directions));
        }
        for(int y=0;y<SkyRows;y++)
        for(int x=0;x<Width;x++){
            double u=x+.5-Cx,v=y+.5-Cy;
            double fade=Ease((Math.Min(x,Width-1-x)-7)/25.0)*Ease((Math.Min(y,SkyRows-1-y)-7)/24.0);
            addresses[y*Width+x]=new SampleAddress{
                a=(ushort)((int)Math.Round(Azimuth(v,u)*(Directions/Tau))&(Directions-1)),
                r=(ushort)(Math.Sqrt(u*u+v*v)*RadialBins+.5),taper=(ushort)(256*fade+.5)};
        }
        // The horizon does not move when the camera turns. Keep the
        // subpixel ring integral and the bare shadow independent of angle.
        for(int i=0;i<impacts.Length;i++){
            double d=i/(double)RadialBins,r=ViewRadius;
            float cover=(float)Ease((r*1.97-d)/(r*.68));
            impacts[i]=new Impact{
                ring=(float)(.5*(RingFlux(d-.26,r)+RingFlux(d+.26,r))),
                cover=cover,dark=Expose(0,0,cover,1),
                radial=(float)Ease((d-r+8)/11)};
        }
        for(int i=1;i<surface.Length;i++){
            double u=i/(double)GasBins,r=1/u;
            if(r<=2.94 || r>=9.76)continue;
            double taper=Ease((r-2.94)/.32)*Ease((9.76-r)/2.8);
            surface[i]=new Emission{
                shift=(float)Math.Sqrt(1-1.5*u),velocity=(float)(u*Math.Sqrt(.5*u)),
                flux=(float)(1.47*15.21*u*u),opacity=(float)taper,
                bands=(float)(r*r*((Bands-1)/6.82/65535)),heat=(float)(.215-.48*Ease((r-3.1)/5.4)),
                harmonics=(float)(.102*Math.Cos(39*r)+.038*Math.Sin(78*r)),
                sine=(float)(.19*Math.Sin(16*r)),cosine=(float)(.19*Math.Cos(16*r)),
                row=GasRow(r)};
        }
    }
    static int GasRow(double r)
    {
        return Math.Max(0,Math.Min(16*(Bands-1),(int)((r-2.94)*(16*(Bands-1)/6.82)+.5)))<<17;
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    static int Filter(float footprint)
    {
        return (footprint<2.85f?0:footprint<6.5f?1:footprint<13?2:footprint<26?3:4)<<29;
    }
    // The Jacobian of the ray table in the two perpendicular screen
    // directions. One term grows under the wide-angle projection, the
    // other as the disk turns edge-on. Units are source rows per pixel.
    double RadialStep(double b)
    {
        double k=1+field*Math.Max(0,b*(ViewRadius/LightCone.Critical)-Shoulder);
        return (b<2.5?256/2.499:b<2.7?1280:100)*k*k*LightCone.Critical/ViewRadius;
    }
    static double RingFlux(double d,double radius)
    {
        double gap=Math.Abs(d-radius);
        return gap>21?0:3.1*Math.Exp(-gap/.55)+.31*Math.Exp(-gap/2.25)+
                          .12*Math.Exp(-Math.Abs(d-radius*1.047)/.62);
    }
    void SetLiveTables(int last)
    {
        double abs=Math.Max(.034,Math.Abs(si)),angle=Bearing*Rad;
        double scale=LightCone.Critical/ViewRadius;
        float face=(float)Ease((abs-.20)/.78);
        float contrast=(float)(abs<.23?.46+.54*Ease(Math.Abs(si)/.23):1);
        for(int i=0;i<=last;i++){
            double d=i/(double)RadialBins,ray=RayRadius(d)*scale;
            float col=(float)LightCone.Column(ray);
            int k=(int)col;
            impacts[i].b=(float)ray;
            impacts[i].face=face;
            impacts[i].offset=k*LightCone.Rows;
            impacts[i].frac=col-k;
            impacts[i].dr=(float)RadialStep(ray);
            impacts[i].da=(float)(256/Math.PI/Math.Max(.5,d));
            impacts[i].contrast=(float)(.20+.80*Ease((Math.Abs(d-ViewRadius)-1.5)/14))*contrast;
        }
        for(int i=0;i<Directions;i++){
            double ca=east[i],side=north[i];
            double phi=Azimuth(abs,side*ci);
            double az=Azimuth(side,ca*abs)-angle;
            double cos=side*ci/Math.Sqrt(abs*abs+side*side*ci*ci);
            int azimuth=(int)(az*(Directions/Tau))&(Directions-1);
            int phase=(int)(north[azimuth]*(1.8*Directions/Tau))&(Directions-1);
            // Projection bounds include an extra shell on either side.
            // Empty rays outside the disk need no transfer-table fetches.
            float row=(float)(phi*(256/Math.PI));
            directions[i]=new Direction{cos=(float)(ca*ci),baseRow=(int)row,phase=row-(int)row,
                outer=(float)LightCone.Project(row,71)+.02f,inner=(float)LightCone.Project(row,15)-.02f,
                low1=(float)LightCone.Project(row+256,15)-.006f,high1=(float)LightCone.Project(row+256,71)+.006f,
                slope=(float)Math.Abs(abs*ca*ci/(abs*abs+side*side*ci*ci)),
                near=(float)Ease((cos-.03)/.47),sine=(float)north[phase],cosine=(float)east[phase],
                column=(int)(az*(Columns*256/Tau))&(Columns*256-1)};
        }
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    static void LiveImage(ushort* grid,Direction* a,Impact* b,Emission* lut,int order,ref Light light)
    {
        // Same bilinear transfer as LightCone.Trace. The radial and angular
        // addresses have already been split, once per bin instead of per ray.
        ushort* p=grid+b->offset+a->baseRow+(order<<8);
        float v=p[0]+a->phase*(p[1]-p[0]);
        p+=LightCone.Rows;
        float w=p[0]+a->phase*(p[1]-p[0]);
        float depth=v+b->frac*(w-v);
        if(depth<=65535/9.76f || depth>=65535/2.94f)return;
        Emission* e=lut+(int)(depth*(GasBins/65535f)+.5f);
        float angle=a->cos,weight=e->opacity*(order==0?1:.87f);
        float g=e->shift/(1+b->b*angle*e->velocity);
        float dr=(w-v)*b->dr,da=(p[1]-p[0])*a->slope*b->da;
        float footprint=(Math.Abs(dr)+Math.Abs(da))*e->bands;
        float q=footprint*footprint;
        float detail=1+e->harmonics/(1+.045f*q)+
            (e->sine*a->cosine+(order==1?-e->cosine:e->cosine)*a->sine)/(1+.009f*q);
        float f=e->flux*g*g*detail;
        float heat=(g-.61f)*1.5f+.10f-.11f*angle+e->heat*b->face;
        if(order!=0)f*=1-.57f*b->face;
        if(heat>1)heat=1;if(heat<0)heat=0;
        light.flux+=(f-light.flux)*weight;
        light.thermal+=(heat-light.thermal)*weight;
        light.opacity+=(1-light.opacity)*weight;
        if(weight>.035f || light.uv==0)light.uv=Filter(footprint)|e->row|(a->column^((order&1)<<16));
        if(order==0)light.occ=weight*a->near;
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    static void LivePlane(ushort* grid,Direction* a,Impact* b,Emission* lut,ref Light light)
    {
        if(b->b<=3.5f){
            // The twice-wound image lies next to the critical curve.
            // Its angular row can exceed the two-turn projection grid.
            if(b->b>=2.49f && b->b<=2.75f)LiveImage(grid,a,b,lut,2,ref light);
            if(b->b>=a->low1 && b->b<=a->high1)LiveImage(grid,a,b,lut,1,ref light);
        }
        if(b->b>=a->inner && b->b<=a->outer)LiveImage(grid,a,b,lut,0,ref light);
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    static void Accumulate(ushort* grid,Direction* angles,Impact* b,Emission* gas,int index,float fade,ref Light m)
    {
        LivePlane(grid,angles+(index&(Directions-1)),b,gas,ref m);
        if(fade<=0)return;
        Light other=new Light();
        LivePlane(grid,angles+(-index&(Directions-1)),b,gas,ref other);
        if(other.flux*fade>m.flux*(1-fade))m.uv=other.uv;
        m.flux+=(other.flux-m.flux)*fade;
        m.thermal+=(other.thermal-m.thermal)*fade;
        m.opacity+=(other.opacity-m.opacity)*fade;
        m.occ+=(other.occ-m.occ)*fade;
    }
    static void EdgeLight(ushort* grid,Direction* angles,Impact* b,Emission* gas,int index,int da,float fade,ref Light m)
    {
        // Integrate across the counter-image radially and across an edge-on
        // disk transversely. Never apply a low-pass filter to the whole scene.
        Light a=new Light(),c=new Light();
        bool ring=da==0 && b->b>2.63f && b->b<2.97f;
        int dr=da==0?ring?9:10:3;
        Accumulate(grid,angles,b-dr,gas,index-da,fade,ref a);
        Accumulate(grid,angles,b+dr,gas,index+da,fade,ref c);
        if(m.opacity<.005f)m.uv=a.opacity>c.opacity?a.uv:c.uv;
        float scale=1f/3;
        if(ring){
            Light left=new Light(),right=new Light();
            Accumulate(grid,angles,b-17,gas,index,fade,ref left);
            Accumulate(grid,angles,b+17,gas,index,fade,ref right);
            if(m.uv==0)m.uv=left.opacity>right.opacity?left.uv:right.uv;
            m.flux+=left.flux+right.flux;m.opacity+=left.opacity+right.opacity;
            m.thermal+=left.thermal+right.thermal;m.occ+=left.occ+right.occ;
            scale=.2f;
        }
        m.flux=(a.flux+m.flux+c.flux)*scale;
        m.opacity=(a.opacity+m.opacity+c.opacity)*scale;
        m.thermal=(a.thermal+m.thermal+c.thermal)*scale;
        m.occ=(a.occ+m.occ+c.occ)*scale;
    }
    void LiveSky()
    {
        InitLive();
        double radius=ViewRadius,rs=radius/LightCone.Critical;
        int last=(int)(ScreenRadius(rs*10.55)*RadialBins);
        SetLiveTables(last+12);
        int n=Width*SkyRows;
        Array.Clear(idle,0,n);
        Array.Clear(coverage,0,n);
        Array.Clear(foreground,0,n);
        int turn=(int)Math.Round(Roll*(Directions/360.0));
        bool edgeOn=Math.Abs(si)<.18,large=ViewSize>50;
        double band=2.5+Math.Max(.034,Math.Abs(si))*(last/(double)RadialBins);
        int sign=si<0?-1:1;
        float fade=(float)Ease((.034-Math.Abs(si))/.068);
        rayCount=0;
        fixed(ushort* grid=LightCone.inverse)
        fixed(SampleAddress* pixels=addresses)fixed(Impact* radial=impacts)
        fixed(Direction* angles=directions)fixed(Emission* gasData=surface)
        fixed(uint* color=idle)fixed(Ray* output=rays)
        fixed(byte* alpha=coverage)fixed(byte* front=foreground)
        for(int i=0;i<n;i++)
        {
            SampleAddress* p=pixels+i;
            if(p->r>last || p->taper==0)continue;
            Impact* b=radial+p->r;
            int index=(p->a-turn)*sign;
            Direction* a=angles+(index&(Directions-1));
            double cross=edgeOn?Math.Abs(north[index&(Directions-1)])*p->r:0;
            bool sheet=thickness>0 && cross<(halfBand+1)*RadialBins;
            bool footprint=large && edgeOn && p->r>12 && cross<band*RadialBins;
            if(b->b>3.5f && b->ring<.001f && !sheet && !footprint &&
               b->b>a->outer && (fade==0 || b->b>angles[-index&(Directions-1)].outer)){
                color[i]=b->dark;
                continue;
            }
            Light m=new Light();
            Accumulate(grid,angles,b,gasData,index,fade,ref m);
            if(p->r>56*RadialBins && p->r<(large?74:66)*RadialBins)
                EdgeLight(grid,angles,b,gasData,index,0,fade,ref m);
            else if(footprint)
                EdgeLight(grid,angles,b,gasData,index,Math.Min(96,1+(int)(.318*Directions*RadialBins/Tau/p->r)),fade,ref m);
            if(sheet){
                int y=i/Width;
                ColumnLight(ref m,i-y*Width+.5-Cx,y+.5-Cy,p->r/(double)RadialBins,b->b);
            }
            if(m.opacity==0 && b->ring<.001f){
                color[i]=b->dark;
                continue;
            }
            if(m.opacity>0){
                alpha[i]=(byte)(255*m.opacity);
                front[i]=(byte)(230*m.occ);
            }
            double ring=b->ring*(1-.42*a->cos)*(1-.96*m.occ);
            double ambient=ring+.105*b->radial*Math.Min(3,ring+m.flux)+m.flux*(1-b->contrast)*.92;
            double cover=Math.Max(b->cover,m.opacity*.94);
            int heat=(int)(63*Clamp01(Lerp(.45-.33*a->cos,m.thermal,m.opacity)+.012));
            double taper=p->taper/256.0;
            uint dim=Expose(.19*b->contrast*m.flux+ambient,heat,cover,taper);
            uint bright=Expose(2.5*b->contrast*m.flux+ambient,heat,cover,taper);
            if(dim!=bright && m.flux>.005)
                output[rayCount++]=new Ray{Pixel=i,UV=m.uv,Dim=dim,Bright=bright};
            color[i]=Mix(dim,bright,128);
        }
    }
    // Close to the equatorial plane, a zero-thickness sheet yields two
    // razor lines. Integrate the emitting column on the near side. Keep
    // the ray-traced far side, counter-image and critical curve behind it.
    const int Layers=9,Sections=1024;
    struct Layer
    {
        internal float height,falloff,tau,flux,heat,r,z;
    }
    Layer[] column;
    float thickness,halfBand;
    void PrepareColumn()
    {
        thickness=(float)Ease((.151-Math.Abs(si))/.108);
        if(thickness<=0)return;
        if(column==null)column=new Layer[Sections*Layers];
        double rs=ViewRadius/LightCone.Critical;
        halfBand=(float)(12+Math.Abs(si)*rs*10.4);
        for(int i=0;i<Sections;i++){
            double x=(i-Sections/2)/48.0;
            double start=Math.Sqrt(Math.Max(0,2.94*2.94-x*x));
            double end=Math.Sqrt(Math.Max(0,10.28*10.28-x*x));
            double step=(end-start)/Layers;
            for(int j=0;j<Layers;j++){
                double z=start+(j+.5)*step,s=Math.Sqrt(x*x+z*z);
                double r=Math.Max(2.94,s-.5*(1-z/s));
                double taper=Ease((r-2.94)/.44)*Ease((9.76-r)/2.5);
                double g=Math.Sqrt(1-1.5/r)/(1+x*ci*Math.Sqrt(.5/r)/r);
                double width=1.18+.29*r;
                column[i*Layers+j]=new Layer{
                    height=(float)(z*rs*si*(ci<0?-1:1)),
                    falloff=(float)(1/(8.6*width*width)),
                    tau=(float)(taper*step*5.4/(r*width)),
                    flux=(float)(26*g*g/(r*r)),
                    heat=(float)Clamp01(.09+1.5*(g-.61)-.11*ci*x/s),
                    r=(float)r,z=(float)z};
            }
        }
    }
    void ColumnLight(ref Light m,double dx,double dy,double d,double b)
    {
        double y=dy*cr-dx*sr;
        if(Math.Abs(y)>=halfBand)return;
        double scale=b/d,x=(dx*cr+dy*sr)*scale;
        float v=(float)(y*scale*(ViewRadius/LightCone.Critical));
        if(Math.Abs(v)>=halfBand || Math.Abs(x)>=10.55)return;
        int k=(int)(x*48+Sections*.5+.5);
        float mass=0,flux=0,heat=0,r=0,z=0;
        fixed(Layer* data=column)
        for(Layer* p=data+k*Layers;p<data+(k+1)*Layers;p++){
            float a=v-p->height,f=1-a*a*p->falloff;
            if(f<=0)continue;
            f*=f;
            float w=f*f*p->tau;
            float sharp=f*f;
            mass+=w;flux+=p->flux*w*(.23f+.86f*sharp*sharp);
            heat+=(p->heat+.15f*sharp-.095f)*w;r+=p->r*w;z+=p->z*w;
        }
        // Replace only the near image, not the arc that wraps over it.
        float near=m.opacity>0?Math.Min(1,1.35f*m.occ/m.opacity):0;
        float remove=thickness*near;
        float keep=1-remove;
        float clear=1/(1+mass*1.32f);
        float alpha=(1-clear*clear)*thickness;
        float blend=1-alpha;
        m.flux*=keep*blend;
        m.opacity*=keep*blend;
        m.occ*=keep*blend;
        m.ring*=1-.95f*alpha;
        if(mass<.00001f)return;
        float inv=1/mass;
        m.flux+=flux*inv*alpha;
        m.thermal+=(heat*inv-m.thermal)*alpha;
        m.opacity+=alpha;
        m.occ+=alpha;
        if(alpha>.14f){
            double az=Azimuth((ci<0?-z:z)*inv,x)-Bearing*Rad;
            m.uv=Filter(5.2f)|GasRow(r*inv)|((int)(az*(Columns*256/Tau))&(Columns*256-1));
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
    Light TracePixel(double dx,double dy,double d,double radius,double rs)
    {
        // A razor-thin plane is singular exactly edge-on. Integrate the two
        // faces of a narrow slab at grazing incidence instead of flipping the
        // optical branch when the eye crosses the equator.
        double b=RayRadius(d)/rs;
        if(b>10.55)return new Light();
        const double half=.034;
        if(Math.Abs(si)>=half)return Plane(dx,dy,d,radius,b,si);
        Light a=Plane(dx,dy,d,radius,b,-half),c=Plane(dx,dy,d,radius,b,half);
        float w=(float)Ease((si+half)/(2*half));
        return new Light {flux=a.flux+(c.flux-a.flux)*w,thermal=a.thermal+(c.thermal-a.thermal)*w,
            ring=a.ring+(c.ring-a.ring)*w,opacity=a.opacity+(c.opacity-a.opacity)*w,
            occ=a.occ+(c.occ-a.occ)*w,uv=a.flux*(1-w)>c.flux*w?a.uv:c.uv};
    }
    Light Plane(double dx,double dy,double d,double radius,double b,double tilt)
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
                double dc,dp;
                double u=LightCone.Trace(col,j,out dc,out dp);
                if(u<=1/9.76 || u>=1/2.94) continue;
                double r=1/u;
                double inv=1/Math.Sqrt(tilt*tilt+side*side*ci*ci),cos=side*ci*inv;
                double az=Azimuth(side,ca*abs)+order*Math.PI-Bearing*Rad;
                double g=Math.Sqrt(1-1.5*u)/(1+b*ca*ci*u*Math.Sqrt(.5*u));
                double radial=RadialStep(b);
                double sideStep=Math.Abs(abs*ca*ci)*inv*inv*(256/Math.PI)/d;
                double du=Math.Abs(dc)*radial+Math.Abs(dp)*sideStep;
                double footprint=du*r*r*((Bands-1)/6.82),q=footprint*footprint;
                double f=1+.19*Math.Sin(16*r+1.8*Math.Sin(az))/(1+.009*q)+
                    (.102*Math.Cos(39*r)+.038*Math.Sin(78*r))/(1+.045*q);
                double weight=Ease((r-2.94)/.32)*Ease((9.76-r)/2.8)*(order==0?1:.87);
                double face=Ease((abs-.20)/.78);
                double e=1.47*15.21*u*u*g*g*f*(order==0?1:1-.57*face);
                power=Lerp(power,e,weight);
                double heat=(g-.61)*1.5+.10-.11*ca*ci+face*(.215-.48*Ease((r-3.1)/5.4));
                temp=Lerp(temp,Clamp01(heat),weight);
                opacity=Lerp(opacity,1,weight);
                if(weight>.035 || uv==0)
                {
                    int coord=(int)(az*(Columns*256/Tau))&(Columns*256-1);
                    uv=Filter((float)footprint)|GasRow(r)|coord;
                }
                if(order==0) near=weight*Ease((cos-.03)/.47);
            }
            double ring=RingFlux(d,radius)*(1-.42*ca*ci)*(1-.96*near);
            return new Light{flux=(float)power,thermal=(float)Lerp(.45-.33*ca*ci,temp,opacity),
                ring=(float)ring,opacity=(float)opacity,uv=uv,occ=(float)near};
    }
}
