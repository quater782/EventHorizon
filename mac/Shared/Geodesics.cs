using System;

// The camera looks at a thin disk in the equatorial plane of a Schwarzschild
// black hole. Coordinates are in Schwarzschild radii. A ray is planar, so ONE
// radial solution per impact parameter serves every orientation of the disk.
internal static class LightCone
{
    internal const double Critical=2.598076211353316;
    const int N=1536, Half=256, Rows=3*Half+1;
    const double Step=Math.PI/Half;
    static readonly ushort[] inverse=new ushort[(N+1)*Rows];
    static readonly double[] bend=new double[N+1];

    static double Impact(double i)
    {
        return i<256?.001+i*(2.499/256):i<512?2.5+(i-256)*(.2/256):2.7+(i-512)/100;
    }
    internal static double Column(double b)
    {
        return b<2.5?Math.Max(0,(b-.001)*(256/2.499)):b<2.7?256+(b-2.5)*1280:Math.Min(N-.001,512+(b-2.7)*100);
    }
    static LightCone()
    {
        // u=1/r. Integrate u''+u=3u²/2 with four substeps per sample.
        // Clamp rays to u=1 at the horizon or u=0 after they escape.
        const double h=Step/4;
        for(int i=0;i<=N;i++)
        {
            double b=Impact(i),u=0,du=1/b;
            for(int row=1;row<Rows;row++)
            {
                for(int j=0;j<4;j++)
                {
                    du+=h*.5*u*(1.5*u-1);
                    double prev=u;
                    u+=h*du;
                    if(u<=0)
                    {
                        bend[i]=Step*(row-1)+h*(j+prev/(prev-u))-Math.PI;
                        break;
                    }
                    if(u>=1) break;
                    du+=h*.5*u*(1.5*u-1);
                }
                if(u<=0) break;
                int k=i*Rows+row;
                if(u>=1)
                {
                    for(;row<Rows;row++) inverse[k++]=65535;
                    break;
                }
                inverse[k]=(ushort)(u*65535+.5);
            }
        }
        InitProjection();
    }
    internal static double Deflection(double col)
    {
        int i=(int)col;
        return bend[i]+(bend[i+1]-bend[i])*(col-i);
    }
    internal static double Trace(double col,double phi)
    {
        int i=(int)col,j=(int)phi;
        int k=i*Rows+j;
        double f=phi-j;
        double a=inverse[k]+f*(inverse[k+1]-inverse[k]);
        double b=inverse[k+Rows]+f*(inverse[k+Rows+1]-inverse[k+Rows]);
        return (a+(b-a)*(col-i))*(1.0/65535);
    }
    static readonly float[] projectionGrid=new float[73*1025];
    static void InitProjection()
    {
        for(int i=0;i<73;i++)
        for(int j=0;j<=1024;j++)
            projectionGrid[i*1025+j]=(float)FindImpact(j*.5,1+i*.125);
    }
    internal static double Project(double phi,int row)
    {
        double q=Math.Min(1023.99999,phi*2);
        int j=(int)q,k=row*1025+j;
        return projectionGrid[k]+(q-j)*(projectionGrid[k+1]-projectionGrid[k]);
    }
    static double FindImpact(double phi,double r)
    {
        // At fixed polar angle reciprocal radius is monotone in b.
        double u=1/r;
        int lo=0,hi=N-1;
        while(hi>lo+1)
        {
            int m=(lo+hi)/2;
            if(Trace(m,phi)>u) lo=m; else hi=m;
        }
        double a=Trace(lo,phi),b=Trace(hi,phi);
        return Impact(lo+(a==b?0:Math.Max(0,Math.Min(1,(a-u)/(a-b)))));
    }
}

internal sealed unsafe partial class Scene
{
    internal const int DefaultPitch=15,DefaultRoll=-12;
    internal int Pitch=DefaultPitch, Roll=DefaultRoll, Palette;
    internal double ViewRadius;
    double si,ci,sr,cr;
    struct Binding
    {
        internal int k;
        internal float u,v,fall;
    }
    readonly Binding[] bindings=new Binding[TrackCount*321];
    void BindPaths(float[] world)
    {
        // The (radius, azimuth) address is independent of the camera. Bind
        // both optical images once, then only update projected coordinates.
        for(int i=0;i<bindings.Length;i++){
            double angle=world[i*2+1],a=angle*(256/Tau);
            a-=Math.Floor(a/256)*256;
            double row=Math.Max(0,Math.Min(71.999,(world[i*2]-1.0)*8));
            int col=(int)a,j=(int)row;
            double q=(i%321-32)/256.0;
            bindings[i]=new Binding{k=(j*257+(col&255))*4,u=(float)(a-col),
                v=(float)(row-j),fall=(float)Ease((1.012-q)/.082)};
            transfer[i*5+4]=(float)Ease((.03-Math.Sin(angle))/1.025);
        }
    }

    internal bool Draft;
    internal void Camera(int pitch,int roll,int palette,bool draft=false)
    {
        pitch=Math.Min(90,Math.Max(4,pitch));
        roll=((roll%360+540)%360)-180;
        palette=Math.Max(0,Math.Min(3,palette));
        if(ViewRadius>0 && pitch==Pitch && roll==Roll && palette!=Palette && !Draft)
        {
            Palette=palette;
            Illumination();
            Film();
            ResolveSky(true);
            InvalidateArcs(false);
            return;
        }
        if(draft) refine=-1;
        if(ViewRadius>0 && Pitch==pitch && Roll==roll && Palette==palette && draft==Draft) return;
        bool moved=ViewRadius==0 || Pitch!=pitch || Roll!=roll;
        bool recolor=ViewRadius==0 || palette!=Palette;
        Draft=draft;
        Pitch=pitch;Roll=roll;Palette=palette;
        si=Math.Sin(Pitch*Math.PI/180);ci=Math.Cos(Pitch*Math.PI/180);
        sr=Math.Sin(Roll*Math.PI/180);cr=Math.Cos(Roll*Math.PI/180);
        double height=Math.Sqrt(sr*sr+cr*cr*si*si);
        // Account for the displaced rear image at high inclination.
        ViewRadius=Radius*Math.Min(1,129/(235*height+28*(1-height)));
        if(recolor) Illumination();
        if(moved) Geometry();
        ShadeSky();
        if(moved)
        {
            for(int i=0;i<flights.Count;i++)
            {
                Flight f=flights[i];Aim(ref f);flights[i]=f;
            }
            if(escaping) pull=Project(5.4,heading,0);
        }
        InvalidateArcs();
    }

    void Geometry()
    {
        // Project matter in 3D for the primary and counter-image, independent
        // of the material or orbital clock. Angles 0 and 256 share a seam.
        for(int i=0;i<=256;i++)
        {
            double a=Tau*(i&255)/256,x=Math.Cos(a),y=si*Math.Sin(a);
            double psi=Math.Acos(ci*Math.Sin(a))*256/Math.PI;
            double scale=ViewRadius/(LightCone.Critical*Math.Sqrt(x*x+y*y));
            double dx=(cr*x-sr*y)*scale*64,dy=(sr*x+cr*y)*scale*64;
            for(int j=0;j<=72;j++)
            {
                int k=(j*257+i)*4;
                double d=LightCone.Project(psi,j),b=-LightCone.Project(512-psi,j);
                projection[k]=(short)Math.Round(dx*d);projection[k+1]=(short)Math.Round(dy*d);
                projection[k+2]=(short)Math.Round(dx*b);projection[k+3]=(short)Math.Round(dy*b);
            }
        }
        for(int i=0;i<24;i++)
        {
            double row=(2.38+(i*13%24)*.187)*8;
            int a=(int)row;
            double f=row-a;
            for(int j=0;j<=256;j++)
            {
                int k=(i*257+j)*2,m=(a*257+j)*4;
                tracks[k]=(short)Math.Round(projection[m]+(projection[m+1028]-projection[m])*f);
                tracks[k+1]=(short)Math.Round(projection[m+1]+(projection[m+1029]-projection[m+1])*f);
            }
        }
        fixed(short* src=projection)
        fixed(float* data=transfer)
        for(int i=0;i<bindings.Length;i++)
        {
            Binding b=bindings[i];
            short* p=src+b.k;
            float* output=data+i*5;
            for(int j=0;j<4;j++,p++)
            {
                float left=p[0]+(p[4]-p[0])*b.u;
                float right=p[1028]+(p[1032]-p[1028])*b.u;
                output[j]=(left+(right-left)*b.v)*(j<2?b.fall:1)*(1f/64f);
            }
        }
    }
}
