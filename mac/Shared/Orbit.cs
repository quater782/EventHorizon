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
    static int Spin(double r){return r<4?3:r<5.85?2:1;}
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
        gas=r.ReadBytes(Bands*Columns);
        float[] world=new float[TrackCount*321*3];
        byte[] bytes=r.ReadBytes(world.Length*4);
        if(bytes.Length!=world.Length*4) throw new InvalidDataException("World lines");
        Buffer.BlockCopy(bytes,0,world,0,bytes.Length);
        BindPaths(world);
        for(int j=0;j<Bands;j++)
        {
            double radius=2.94+6.82*j/(Bands-1);
            speed[j]=Math.Max(1,3.55*Math.Pow(3/radius,1.5));
            weight[j]=(int)(256*Ease(speed[j]-Math.Floor(speed[j])));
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
        angleStep=now>lastTick && !Paused ? -Tau*(now-lastTick)*Rates[Rate]/12000 : 0;
        if(!Paused && now>lastTick)
            PhaseTime=(PhaseTime+(now-lastTick)*Rates[Rate])%12000;
        if(PhaseTime>11999.999999)PhaseTime=0;
        lastTick=now;
        double phase=(PhaseTime%12000)/12000;
        for(int j=0;j<Bands;j++)
        {
            int turns=(int)speed[j];
            shiftA[j]=(int)(phase*turns*Columns*256);
            shiftB[j]=(int)(phase*(turns+1)*Columns*256);
        }
        fixed(byte* tex=gas)
        fixed(Ray* table=rays)
        {
            PaintRays(dst,tex,table,table+baseRays);
            if(Draft){
                Reconstruct(dst);
                PaintRays(dst,tex,table+baseRays,table+rayCount);
            }
        }
        Knots(dst,phase);
    }
    void PaintRays(uint* dst,byte* tex,Ray* start,Ray* end)
    {
            for(Ray* p=start;p<end;p++)
            {
                int row=p->UV>>17, offset=row<<9, col=(p->UV&131071);
                int a=Sample(tex,offset,col+shiftA[row]), b=Sample(tex,offset,col+shiftB[row]);
                dst[p->Pixel]=Mix(p->Dim,p->Bright,(uint)(a+(((b-a)*weight[row])>>8)));
            }
    }
    void Knots(uint* dst,double phase)
    {
        // Bright knots on inclined circular orbits. Foreshortening and bending
        // come from depth, so the near lane and the far arc move differently.
        for(int i=0;i<24;i++)
        {
            double r=3.38+((i*13)%24)*.187;
            int spin=Spin(r);
            double head=1024*(i*.38196601125-phase*spin+4);
            bool major=i%5==2 || i==0;
            double strength=major?1.0:.52;
            double distance=0,px=0,py=0;
            int count=major?62:19;
            for(int j=0;j<count;j++)
            {
                double angle=(head+j)*.25;
                int a=(int)angle,m=i*514+((a&255)<<1),n=m+2;
                double f=angle-a;
                double x=Cx+(tracks[m]+(tracks[n]-tracks[m])*f)/64;
                double y=Cy+(tracks[m+1]+(tracks[n+1]-tracks[m+1])*f)/64;
                double r2=(x-Cx)*(x-Cx)+(y-Cy)*(y-Cy);
                double alpha=strength*Ease((y-9)/24)*Ease((r2-Radius*Radius)/670);
                if(j==0)
                {
                    if(major)
                    {
                        Glow(dst,x,y,8.5,.22*alpha,Cool);
                        Glow(dst,x,y,4.5,.42*alpha,Pearl);
                    }
                    Glow(dst,x,y,major?2.35:1.63,alpha,0xfffff8df);
                }
                else
                {
                    double len=Math.Sqrt((x-px)*(x-px)+(y-py)*(y-py));
                    if(len>32)break; // the far-side caustic crosses the line of sight
                    distance+=len;
                    double trail=1-distance/(major?52:15);
                    if(trail<=0) break;
                    int steps=1+(int)(len*1.38);
                    for(int k=0;k<steps;k++)
                    {
                        double q=(double)k/steps;
                        Glow(dst,px+(x-px)*q,py+(y-py)*q,major?1.57:1.16,
                             alpha*trail*trail,Pearl);
                    }
                }
                px=x;py=y;
            }
        }
    }
    void Glow(uint* dst,double px,double py,double r,double power,uint color)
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
            dst[offset]=Over(dst[offset],Scale(color,alpha));
        }
    }
}

