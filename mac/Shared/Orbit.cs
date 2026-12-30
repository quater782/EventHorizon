using System.Runtime.CompilerServices;
using System;
using System.IO;

// Direct and higher-order disk images share a moving texture in orbital space.
// The camera projects both images from the same disk coordinates.
internal sealed unsafe partial class Scene
{
    struct Ray
    {
        internal int Pixel,UV;
        internal uint Dim,Bright;
    }
    const int Bands=192, Columns=512;
    const double Tau=2*Math.PI;
    Ray[] rays;
    byte[] gas,foreground;
    readonly short[] tracks=new short[24*257*2];
    readonly int[] shiftA=new int[Bands],shiftB=new int[Bands],weight=new int[Bands];
    readonly double[] speed=new double[Bands];
    // One angular velocity field for gas, knots, key material and taps.
    // The plateaux preserve the existing 1:2:3 rotation of bright knots.
    internal const double DiskPeriod=12000;
    static double Spin(double r){return 1+Ease((6.23-r)/1.17)+Ease((4.41-r)/.86);}
    static double KnotRadius(int i){
        int j=i*13%24;
        return j<4?3.16+.126*j:j<12?4.42+.09*(j-4):6.24+.156*(j-12);
    }
    // A sample index gives finer time resolution at entry and capture.
    // Changing this sampling density cannot change the physical clock.
    static double TimeAt(double q){
        return q<=.25?q*.25:q<.875?.0625+(q-.25)*1.4:.9375+(q-.875)*.5;
    }
    static double SampleAt(double time){
        return time<=.0625?time*4:time<.9375?.25+(time-.0625)/1.4:.875+(time-.9375)*2;
    }
    static double InfallRadius(double outer,double band,double settle,double t)
    {
        // Tangential velocity belongs to the gas. Vary radial momentum
        // independently, then sink slowly through successively faster layers.
        const double plunge=.9375,inner=3.09;
        double slope=(band-inner)/plunge;
        if(t>=plunge){
            double u=Clamp01((t-plunge)/(1-plunge));
            return inner-slope*(1-plunge)*u*(1-u)-(inner-1)*u*u;
        }
        double fall=t>=0?Math.Exp(-t/settle):1-t/settle;
        return Math.Min(9.999,inner+(band-inner+(outer-band)*fall)*(1-t/plunge));
    }
    double angleStep;
    static double OrbitStep(double azimuth,double radius,double step)
    {
        return azimuth+Spin(radius)*step;
    }
    internal double PhaseTime;
    internal int Rate=2;
    internal static readonly double[] Rates={0,.1,.25,.5,1};
    double lastTick=double.NaN;
    internal void ResetPhase(){ PhaseTime=angleStep=0; lastTick=double.NaN; }
    internal void SyncClock(double t){lastTick=t;}
    void ReadDisk(BinaryReader r)
    {
        FilterGas(r.ReadBytes(Bands*Columns));
        BindPaths();
        for(int j=0;j<Bands;j++)
        {
            double radius=2.94+6.82*j/(Bands-1);
            speed[j]=Spin(radius);
        }
    }
    // The lens can put a dozen annuli inside one screen pixel. Keep short
    // periodic, separable filters in material space. Never blur a whole frame.
    const int GasSize=Bands*Columns;
    void FilterGas(byte[] source)
    {
        gas=new byte[5*GasSize];
        Array.Copy(source,gas,GasSize);
        for(int level=1;level<5;level++){
            int src=(level-1)*GasSize,dst=src+GasSize,h=1<<(level-1);
            for(int j=0;j<Bands;j++){
                int above=Math.Max(0,j-h)*Columns+src,below=Math.Min(Bands-1,j+h)*Columns+src;
                int row=j*Columns;
                for(int i=0;i<Columns;i++)
                    source[row+i]=(byte)((gas[above+i]+2*gas[src+row+i]+gas[below+i]+2)>>2);
            }
            int k=Math.Max(1,h/2);
            for(int row=0;row<GasSize;row+=Columns)
            for(int i=0;i<Columns;i++)
                gas[dst+row+i]=(byte)((source[row+((i-k)&511)]+2*source[row+i]+source[row+((i+k)&511)]+2)>>2);
        }
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static int Sample(byte* texture,int row,int az)
    {
        int i=az>>8,m=az&255;
        return (texture[row+(i&511)]*(256-m)+texture[row+((i+1)&511)]*m)>>8;
    }
    void Disk(uint* dst,double now)
    {
        double elapsed=now>lastTick && !Paused?(now-lastTick)*Rates[Rate]:0;
        angleStep=-Tau*elapsed/DiskPeriod;
        PhaseTime=(PhaseTime+elapsed)%DiskPeriod;
        if(PhaseTime>DiskPeriod-.000001)PhaseTime=0;
        lastTick=now;
        double phase=PhaseTime/DiskPeriod;
        // Both texture samples move at exactly the same row velocity.
        // Blend across one period to reset accumulated shear without a seam.
        int blend=(int)(256*Ease(phase));
        for(int j=0;j<Bands;j++)
        {
            double stride=speed[j]*(Columns*256);
            shiftA[j]=(int)(phase*stride);
            shiftB[j]=(int)((phase-1)*stride);
            weight[j]=speed[j]==(int)speed[j]?0:blend;
        }
        fixed(byte* tex=gas)
        fixed(Ray* table=rays)
        {
            PaintRays(dst,tex,table,table+rayCount);
        }
        Knots(dst,phase);
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    int Advect(byte* tex,int level,int row,int col)
    {
        int offset=level+(row<<9);
        int a=Sample(tex,offset,col+shiftA[row]),w=weight[row];
        if(w==0)return a;
        return a+(((Sample(tex,offset,col+shiftB[row])-a)*w)>>8);
    }
    // 3 filter bits, 8 annulus bits, 4 fractional row bits, 17 azimuth bits.
    // Advect each contributing row at its own rate before interpolating.
    void PaintRays(uint* dst,byte* tex,Ray* start,Ray* end)
    {
        for(Ray* p=start;p<end;p++)
        {
            int uv=p->UV,row=(uv>>21)&255,col=uv&131071,frac=(uv>>17)&15;
            int offset=(int)((uint)uv>>29)*GasSize;
            int value=Advect(tex,offset,row,col);
            if(frac!=0)value+=((Advect(tex,offset,row+1,col)-value)*frac+8)>>4;
            dst[p->Pixel]=Mix(p->Dim,p->Bright,(uint)value);
        }
    }
    void Knots(uint* dst,double phase)
    {
        // Bright knots on inclined circular orbits. Foreshortening and bending
        // come from depth, so the near lane and the far arc move differently.
        for(int i=0;i<24;i++)
        {
            double spin=Spin(KnotRadius(i));
            double head=1024*(i*.38196601125-phase*spin+4);
            bool major=i%5==2 || i==0;
            double strength=(major?1.0:.54)*(.28+.72*Ease(Math.Abs(si)/.21));
            double distance=0,px=0,py=0;
            int count=major?62:19;
            for(int j=0;j<count;j++)
            {
                double angle=(head+j)*.25;
                int a=(int)angle,m=i*514+((a&255)<<1),n=m+2;
                double f=angle-a;
                XY point=InterpolateRay(tracks[m]/64.0,tracks[m+1]/64.0,tracks[n]/64.0,tracks[n+1]/64.0,f);
                double x=Cx+point.X,y=Cy+point.Y;
                double r2=(x-Cx)*(x-Cx)+(y-Cy)*(y-Cy);
                double alpha=strength*Ease((y-9)/24)*Ease((r2-Radius*Radius)/670);
                if(j==0)
                {
                    if(major)
                    {
                        Glow(dst,x,y,4.7,.14*alpha,Cool);
                        Glow(dst,x,y,2.7,.29*alpha,Pearl);
                    }
                    Glow(dst,x,y,major?1.42:1.14,.80*alpha,0xfffff8df);
                }
                else
                {
                    double len=Math.Sqrt((x-px)*(x-px)+(y-py)*(y-py));
                    if(len>32)break; // end a tracer rather than bridge an image jump
                    distance+=len;
                    double trail=1-distance/(major?52:15);
                    if(trail<=0) break;
                    int steps=1+(int)(len*1.38);
                    for(int k=0;k<steps;k++)
                    {
                        double q=(double)k/steps;
                        XY ray=InterpolateRay(px-Cx,py-Cy,x-Cx,y-Cy,q);
                        Glow(dst,Cx+ray.X,Cy+ray.Y,major?1.38:1.13,
                             alpha*trail*trail*Math.Min(.68,1.5*len/steps),Pearl);
                    }
                }
                px=x;py=y;
            }
        }
    }
    // Screen-blend emitted light in premultiplied space. Both RGB and
    // alpha are monotone; even a faint blue halo cannot blacken bright gas.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static uint LightChannel(uint a,uint b)
    {
        return a+b-((a*b+255)>>8);
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static uint Emit(uint bg,uint light)
    {
        return LightChannel(bg&255,light&255)|
            (LightChannel(bg>>8&255,light>>8&255)<<8)|
            (LightChannel(bg>>16&255,light>>16&255)<<16)|
            (LightChannel(bg>>24,light>>24)<<24);
    }
    void Glow(uint* dst,double px,double py,double r,double power,uint color,bool emit=false)
    {
        if(power<.004) return;
        int left=Math.Max(0,(int)(px-r)),top=Math.Max(0,(int)(py-r));
        int right=Math.Min(Width-1,(int)(px+r)),bottom=Math.Min(Height-1,(int)(py+r));
        double inv=1/(r*r);
        for(int y=top;y<=bottom;y++)
        for(int x=left;x<=right;x++)
        {
            double dx=x+.5-px,dy=y+.5-py;
            double a=1-(dx*dx+dy*dy)*inv;
            if(a<=0) continue;
            int offset=y*Width+x;
            uint alpha=(uint)Math.Min(256,power*a*a*256);
            uint fg=Scale(color,alpha);
            dst[offset]=emit?Emit(dst[offset],fg):Over(dst[offset],fg);
        }
    }
}

