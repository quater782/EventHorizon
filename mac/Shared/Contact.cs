using System;

internal sealed unsafe partial class Scene
{
    struct Spark
    {
        internal double Start, Last, Age, Drop, Turns, Phase, X, Y, Distance, Side;
        internal bool Fired,Pair;
    }
    readonly Spark[] sparks=new Spark[5];
    int sparkIndex;
    double cadence=double.NegativeInfinity;
    int chain;
    bool shining;
    internal bool Animating { get {return Active || shining || ViewBusy;} }
    internal void Tap(int x,int y,double now)
    {
        if(Paused) return;
        Cap key=PickKey(x,y);
        if(key!=null){LaunchCap(key,now);return;}
        if(y>=BoardTop || x<0 || y<0 || x>=Width) return;
        Resonance(x,now);
        double dx=x-Cx,dy=y-Cy;
        double az=Math.Atan2((dy*cr-dx*sr)/(Math.Abs(si)>.025?si:si<0?-.025:.025),dx*cr+dy*sr)-Bearing*Rad;
        chain=now-cadence<610?chain+1:1;
        cadence=now;
        sparks[sparkIndex]=new Spark{Start=now,Last=now,Phase=az,Fired=true,Pair=chain%3==0,
            Side=ci*cr<0?-1:1,
            X=x,Y=y,Distance=Math.Min(8.85,5.92+.32*Math.Sqrt(dx*dx+dy*dy)*LightCone.Critical/ViewRadius)};
        sparkIndex=(sparkIndex+1)%sparks.Length;
        shining=true;
    }
    void ResetContact()
    {
        impulseTime=double.NegativeInfinity;shining=false;chain=0;cadence=double.NegativeInfinity;
        Array.Clear(sparks,0,sparks.Length);
    }
    // A click sends a lens ripple through the same gas and the refracted
    // background. It is sampled from this frame only, with no change to the
    // shadow diameter or the physical orbital clock.
    void Ripple(uint* dst,double t)
    {
        if(t<0 || t>=1)return;
        if(portal==null)portal=new uint[Width*Height];
        double radius=ViewRadius,front=radius*(1.04+1.62*t);
        double spread=6+10*t;
        double peak=7*Ease(t*7)*Ease((1-t)*1.48);
        int extent=(int)(front+spread*2.6+1);
        int start=Math.Max(1,Cy-extent),end=Math.Min(SkyRows-2,Cy+extent);
        int lo=Math.Max(1,Cx-extent),hi=Math.Min(Width-2,Cx+extent);
        int first=(start-1)*Width,last=(end+2)*Width;
        fixed(uint* src=portal)
        {
            Native.Copy(src+first,dst+first,(last-first)*4);
            for(int y=start;y<=end;y++)
            for(int x=lo;x<=hi;x++)
            {
                double dx=x+.5-Cx,dy=y+.5-Cy,d2=dx*dx+dy*dy;
                if(d2<radius*radius)continue;
                double d=Math.Sqrt(d2),q=(d-front)/spread;
                if(q*q>6.25)continue;
                double wave=peak*Ease((d-radius)/6)*Ease((2.5-Math.Abs(q))*.8)/(1+q*q);
                double u=x+wave*(dx*.87+.48*dy)/d,v=y+wave*(dy*.87-.48*dx)/d;
                int i=(int)u,j=(int)v;
                if(i<0 || i>=Width-1 || j<start-1 || j>end)continue;
                uint* sample=src+j*Width+i;
                uint a=(uint)(256*(u-i)),b=(uint)(256*(v-j));
                dst[y*Width+x]=Bilinear(sample,Width,a,b);
            }
        }
        if(HasBackdrop)Array.Clear(portal,first,last-first);
    }
    // The streak starts on the clicked ray, winds around the photosphere
    // and only then plunges. The optical clock also drives the key flights.
    const double SparkPeriod=Infall*1000;
    const double SparkLaunch=.011;
    static double SparkRadius(double outer,double t)
    {
        return InfallRadius(outer,4.54,.047,t);
    }
    static double SparkTurns(double outer,double a,double b)
    {
        // Midpoint integration, subdivided only after missed clock ticks.
        double sum=0;
        while(a<b){
            double end=Math.Min(b,a+1.0/512);
            sum+=(end-a)*Spin(SparkRadius(outer,(a+end)*.5));
            a=end;
        }
        return sum;
    }
    XY SparkImage(double r,double phi,double side,int image)
    {
        // Keep a small height above the emitting plane. Even in exact
        // profile the far side then sweeps around the lensed upper arc.
        double a=phi+Bearing*Rad;
        double z=side*(.083+.017*Math.Cos(2*phi));
        double plane=Math.Sqrt(1-z*z);
        double x=plane*Math.Cos(a),y=plane*Math.Sin(a);
        double v=si*y-ci*z,depth=ci*y+si*z;
        double norm=Math.Max(.000001,Math.Sqrt(x*x+v*v));
        double psi=Azimuth(norm,depth)*(256/Math.PI);
        double row=Math.Max(0,Math.Min(71.999,(r-1)*8));
        int j=(int)row;
        if(image!=0)psi=512-psi;
        double impact=Lerp(LightCone.Project(psi,j),LightCone.Project(psi,j+1),row-j);
        double d=ScreenRadius(impact*ViewRadius/LightCone.Critical)/norm;
        if(image!=0)d=-d;
        return new XY(Cx+d*(cr*x-sr*v),Cy+d*(sr*x+cr*v));
    }
    XY SparkApproach(ref Spark s,double a,double angle,int layer)
    {
        double remaining=1-Clamp01((a+s.Drop)/SparkLaunch);
        double lead=remaining*remaining*1.28;
        XY ray=SparkImage(SparkRadius(s.Distance,a),angle+lead,s.Side,layer);
        return Tween(new XY(s.X,s.Y),ray,Ease(1-remaining));
    }
    void SparkTrail(uint* dst,ref Spark s,double t,int star)
    {
        double phi=s.Phase+star*Math.PI-Tau*s.Turns;
        double power=Ease((1-t)/.052)*Ease((1-s.Drop)/.22);
        double radius=SparkRadius(s.Distance,t);
        double near=Ease((6.6-radius)/3.6),fall=Ease((t-.90)/.092);
        double length=74+38*near+47*fall;
        double width=17.6*(1-.18*near-.28*fall);
        // Integrate along the same radius-dependent orbit on both sides of
        // the hot front. Subdivide large deflections in polar image space.
        XY* path=stackalloc XY[65];
        double hidden=0;
        for(int layer=0;layer<=1;layer++){
            bool second=layer!=0;
            if(second && t<SparkLaunch)break;
            XY tip=SparkImage(radius,phi,s.Side,layer);
            double x=tip.X-Cx,y=tip.Y-Cy;
            if(!second)hidden=Ease((ViewRadius+19-Math.Sqrt(x*x+y*y))/19);
            double strength=second?Math.Max(hidden,.31*Ease((t-SparkLaunch)/.035)):1;
            if(strength*power<.013)continue;
            double rim=second?1:Ease((t-.935)/.035);
            double height=(second?3.4:4.8)*(.80+.20*LightScale);
            int lo=48,hi=48;
            path[48]=Rim(Contract(SparkApproach(ref s,t,phi,layer),s.Drop),rim,height);
            for(int sign=-1;sign<=1;sign+=2){
                double angle=phi,prev=t,remain=(second?.77:1)*length*(sign<0?.78:.22);
                int j=48;
                double dt=Lerp(.00040,.00155,Ease((t-SparkLaunch)/.022));
                while(j>0 && j<64 && remain>.03){
                    double a=Clamp01(prev+sign*dt);
                    if(a==prev)break;
                    if(Rate!=0)angle-=sign*Tau*SparkTurns(s.Distance,Math.Min(a,prev),Math.Max(a,prev));
                    XY at=Contract(SparkApproach(ref s,a,angle,layer),s.Drop);
                    at=Rim(at,rim,height);
                    XY from=path[j];
                    double dx=at.X-from.X,dy=at.Y-from.Y,d=Math.Sqrt(dx*dx+dy*dy);
                    double portion=Math.Min(1,remain/Math.Max(.001,d));
                    int steps=Math.Max(1,(int)Math.Ceiling(d*portion/2.6));
                    for(int i=1;i<=steps && j>0 && j<64;i++){
                        XY v=InterpolateRay(from.X-Cx,from.Y-Cy,at.X-Cx,at.Y-Cy,portion*i/steps);
                        j+=sign;path[j]=new XY(Cx+v.X,Cy+v.Y);
                    }
                    remain-=d;prev=a;
                }
                if(sign<0)lo=j;else hi=j;
            }
            if(t>.94 && hi>lo)
                for(int i=lo;i<=hi;i++)path[i]=Swallow(path[i],SampleAt(t),(double)(i-lo)/(hi-lo));
            Stream(dst,path+lo,hi-lo,width*(second?.64:1),power*strength,star,Ease((t-.68)/.30),second?.52:.1);
        }
    }
    void ContactLight(uint* dst,double now)
    {
        Ripple(dst,(now-cadence)/612);
        shining=false;
        for(int i=0;i<sparks.Length;i++)
        {
            if(!sparks[i].Fired) continue;
            Spark s=sparks[i];
            double t=(now-s.Start)/1940;
            if(now>=s.Last){
                if(Rate==0)s.Drop=Math.Min(1,s.Drop+(now-s.Last)/StoppedFall);
                double delta=(now-s.Last)*Rates[Rate]/DiskPeriod;
                double age=Math.Min(1,s.Age+delta);
                if(Rate!=0)s.Turns+=SparkTurns(s.Distance,s.Age,age);
                s.Age=age;s.Last=now;sparks[i]=s;
            }
            if(s.Age>=1 || s.Drop>=1){sparks[i].Fired=false;continue;}
            shining=true;
            if(t<0)continue;
            double ring=ViewRadius*(1+.96*Ease(t*2.9));
            double strength=Ease(1-2.3*t);
            if(strength>.01)
            {
                for(int n=0;n<222;n++)
                {
                    double a=n*Tau/222;
                    double fade=.55+.45*Math.Cos(a-s.Phase+7*t);
                    Glow(dst,Cx+ring*Math.Cos(a),Cy+ring*Math.Sin(a),2.1,.31*strength*fade,Pearl);
                }
            }
            int count=s.Pair?2:1;
            for(int star=0;star<count;star++)SparkTrail(dst,ref s,s.Age,star);
            if(s.Pair && t<1)
            {
                // Two narrow, broken jets along the projected disk normal.
                double e=Ease((t-.05)/.22)*Ease((.96-t)/.40);
                for(int sign=-1;sign<=1;sign+=2)
                for(int n=0;n<78;n++)
                {
                    double u=n/78.0;
                    double z=sign*(.54*ViewRadius+u*99)*ci;
                    double w=Math.Sin(14*u+27*t)*(.7+u*4)*u;
                    double opacity=e*Ease(1-u)*(.56+.36*Math.Cos(23*u-t*44))*Math.Abs(ci);
                    double x=Cx-z*sr+cr*w,y=Cy+z*cr+sr*w;
                    Glow(dst,x,y,7-u*4,opacity*.14,Cool);
                    Glow(dst,x,y,2.1,opacity,Pearl);
                }
            }
        }
    }
}
