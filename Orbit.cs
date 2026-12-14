using System.Runtime.CompilerServices;
using System;
using System.IO;

// Direct and higher-order disk images share a moving texture in orbital space.
// The optical transfer and exposure limits are computed by art.py once at build time.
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
    readonly short[] tracks=new short[24*1024*2];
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
        rays=new Ray[r.ReadInt32()];
        for(int i=0;i<rays.Length;i++)
        {
            rays[i].Pixel=r.ReadInt32();
            rays[i].UV=r.ReadInt32();
            rays[i].Dim=r.ReadUInt32();
            rays[i].Bright=r.ReadUInt32();
        }
        gas=r.ReadBytes(Bands*Columns);
        Buffer.BlockCopy(r.ReadBytes(tracks.Length*2),0,tracks,0,tracks.Length*2);
        foreground=r.ReadBytes(Width*Height);
        if(foreground.Length!=Width*Height) throw new InvalidDataException("Missing depth mask");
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
            Ray* end=table+rays.Length;
            for(Ray* p=table;p<end;p++)
            {
                int row=p->UV>>9, offset=row<<9, col=(p->UV&511)<<8;
                int a=Sample(tex,offset,col+shiftA[row]), b=Sample(tex,offset,col+shiftB[row]);
                dst[p->Pixel]=Mix(p->Dim,p->Bright,(uint)(a+(((b-a)*weight[row])>>8)));
            }
        }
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
                double angle=head+j;
                int a=(int)angle,m=i*2048+((a&1023)<<1),n=i*2048+(((a+1)&1023)<<1);
                double f=angle-a;
                double x=Cx+(tracks[m]+(tracks[n]-tracks[m])*f)/64;
                double y=Cy+(tracks[m+1]+(tracks[n+1]-tracks[m+1])*f)/64;
                double alpha=strength*Ease((y-9)/24);
                if(j==0)
                {
                    if(major)
                    {
                        Glow(dst,x,y,8.5,.38*alpha,0xffff9842);
                        Glow(dst,x,y,4.5,.74*alpha,0xffffbb6b);
                    }
                    Glow(dst,x,y,major?2.35:1.63,alpha,0xfffff8df);
                }
                else
                {
                    double len=Math.Sqrt((x-px)*(x-px)+(y-py)*(y-py));
                    distance+=len;
                    double trail=1-distance/(major?52:15);
                    if(trail<=0) break;
                    int steps=1+(int)(len*1.38);
                    for(int k=0;k<steps;k++)
                    {
                        double q=(double)k/steps;
                        Glow(dst,px+(x-px)*q,py+(y-py)*q,major?1.57:1.16,
                             alpha*trail*trail,0xffffefbc);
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
