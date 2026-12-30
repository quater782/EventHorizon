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
    internal double Pitch=DefaultPitch,Roll=DefaultRoll,Bearing,ViewRadius;
    internal int Palette;
    double si,ci,sr,cr,sy,cy,field;
    // Keep the critical curve fixed. Only the outskirts use a progressively
    // wider field of view when a tilted disk would hit the short canvas edge.
    const double Shoulder=76;
    double ScreenRadius(double d)
    {
        double t=d-Shoulder;
        return t<=0?d:Shoulder+t/(1+field*t);
    }
    double RayRadius(double d)
    {
        double t=d-Shoulder;
        return t<=0?d:Shoulder+t/Math.Max(.001,1-field*t);
    }
    struct Body
    {
        internal float x,y,z,r;
    }
    readonly Body[] bodies=new Body[TrackCount*321];
    void BindPaths(float[] world)
    {
        for(int i=0;i<bodies.Length;i++){
            double angle=world[i*3+1],lat=world[i*3+2],s=Math.Cos(lat);
            bodies[i]=new Body{x=(float)(s*Math.Cos(angle)),y=(float)(s*Math.Sin(angle)),
                z=(float)Math.Sin(lat),r=world[i*3]};
        }
    }

    internal bool Draft;
    void Orient(double pitch,double roll,int palette,bool draft,double bearing)
    {
        pitch=Wrap(pitch); roll=Wrap(roll); bearing=Wrap(bearing);
        palette=Math.Max(0,Math.Min(3,palette));
        if(ViewRadius>0 && pitch==Pitch && roll==Roll && bearing==Bearing && palette!=Palette && !Draft)
        {
            Palette=palette;
            blendSky=0;
            Illumination();
            Film();
            ResolveSky(true);
            InvalidateArcs(false);
            return;
        }
        if(ViewRadius>0 && Pitch==pitch && Roll==roll && Bearing==bearing && Palette==palette && draft==Draft) return;
        if(draft) refine=-1;
        bool moved=ViewRadius==0 || Pitch!=pitch || Roll!=roll || Bearing!=bearing;
        bool recolor=ViewRadius==0 || palette!=Palette;
        Draft=draft;
        Pitch=pitch;Roll=roll;Bearing=bearing;Palette=palette;
        sy=Math.Sin(Bearing*Rad); cy=Math.Cos(Bearing*Rad);
        si=Math.Sin(Pitch*Math.PI/180);ci=Math.Cos(Pitch*Math.PI/180);
        sr=Math.Sin(Roll*Math.PI/180);cr=Math.Cos(Roll*Math.PI/180);
        double height=Math.Sqrt(sr*sr+cr*cr*si*si);
        ViewRadius=Radius;
        double extent=239*height+27*(1-height);
        field=extent>134 ? 1/(134-Shoulder)-1/(extent-Shoulder) : 0;
        if(recolor) Illumination();
        if(moved || !draft && projectionStep!=1) Geometry(draft);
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

    int projectionStep=1;
    void Geometry(bool fast=false)
    {
        // Coarser *addresses* while dragging. The same bending table supplies
        // both grids and no active lane is delayed until after release.
        int stride=projectionStep=fast?4:1;
        // Project matter in 3D for the primary and counter-image, independent
        // of the material or orbital clock. Angles 0 and 256 share a seam.
        for(int i=0;i<=256;i++)
        {
            double a=Tau*(i&255)/256+Bearing*Rad,x=Math.Cos(a),y=si*Math.Sin(a);
            double psi=Math.Acos(ci*Math.Sin(a))*256/Math.PI;
            double scale=1/Math.Max(1e-7,Math.Sqrt(x*x+y*y));
            double dx=(cr*x-sr*y)*scale*64,dy=(sr*x+cr*y)*scale*64;
            for(int j=0;j<=72;j+=stride)
            {
                int k=(j*257+i)*4;
                double d=ScreenRadius(LightCone.Project(psi,j)*ViewRadius/LightCone.Critical);
                double b=-ScreenRadius(LightCone.Project(512-psi,j)*ViewRadius/LightCone.Critical);
                projection[k]=(short)Math.Round(dx*d);projection[k+1]=(short)Math.Round(dy*d);
                projection[k+2]=(short)Math.Round(dx*b);projection[k+3]=(short)Math.Round(dy*b);
            }
        }
        for(int i=0;i<24;i++)
        {
            double row=(2.38+(i*13%24)*.187)*8;
            int a=(int)row/stride*stride;
            double f=(row-a)/stride;
            for(int j=0;j<=256;j++)
            {
                int k=(i*257+j)*2,m=(a*257+j)*4;
                tracks[k]=(short)Math.Round(projection[m]+(projection[m+1028*stride]-projection[m])*f);
                tracks[k+1]=(short)Math.Round(projection[m+1]+(projection[m+1028*stride+1]-projection[m+1])*f);
            }
        }
        // Keys are not constrained to the gas plane. Project both optical
        // images from the same 3D point even for an upside-down observer.
        double rs=ViewRadius/LightCone.Critical;
        fixed(float* data=transfer)
        for(int lane=0;lane<bodies.Length;lane+=321)
        for(int i=lane;i<lane+321;i+=stride)
        {
            Body b=bodies[i];
            double x=b.x*cy-b.y*sy,y=b.y*cy+b.x*sy;
            double v=si*y-ci*b.z,depth=ci*y+si*b.z;
            double norm=Math.Max(1e-7,Math.Sqrt(x*x+v*v));
            double u=(cr*x-sr*v)/norm,w=(sr*x+cr*v)/norm;
            double psi=Azimuth(norm,depth)*(256/Math.PI);
            double row=Math.Max(0,Math.Min(71.999,(b.r-1)*8));
            int j=(int)row;
            double d=ScreenRadius(rs*Lerp(LightCone.Project(psi,j),LightCone.Project(psi,j+1),row-j));
            double e=-ScreenRadius(rs*Lerp(LightCone.Project(512-psi,j),LightCone.Project(512-psi,j+1),row-j));
            float* output=data+i*5;
            output[0]=(float)(u*d);output[1]=(float)(w*d);
            output[2]=(float)(u*e);output[3]=(float)(w*e);
            output[4]=(float)depth;
        }
    }
}
