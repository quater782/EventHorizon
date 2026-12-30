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
    void SparkLine(uint* dst,XY a,XY b,uint color,double strength)
    {
        double x=a.X-Cx,y=a.Y-Cy,u=b.X-Cx,v=b.Y-Cy;
        double dx=x-u,dy=y-v,d=Math.Sqrt(dx*dx+dy*dy);
        if(strength<.008 || d<.015)return;
        // Weight by length. Near a tangent many samples land in the same
        // pixel. They must not accumulate into a large white dot there.
        int steps=Math.Min(300,1+(int)(1.56*d));
        double energy=strength*d/steps;
        for(int i=0;i<steps;i++){
            XY k=InterpolateRay(x,y,u,v,(i+.5)/steps);
            Glow(dst,Cx+k.X,Cy+k.Y,4.25,.24*energy,color,true);
            Glow(dst,Cx+k.X,Cy+k.Y,1.67*(.5+.5*LightScale),1.06*energy,color,true);
        }
    }
    // Make the core survive the area filter on a small pet. Keep a
    // different hue from the brightest part of the selected gas spectrum.
    double LightScale {get{return .46+54.0/Math.Max(20,ViewSize);}}
    uint Tracer {get{return Palette==1?0xffffa536u:Palette==3?0xffffaf54u:0xff38d5ffu;}}
    void SparkTip(uint* dst,XY tip,double fade,uint tint)
    {
        if(fade<.006)return;
        double crowd=Ease((flights.Count-7)/43.0);
        double size=LightScale*(1-.20*crowd);
        double glow=.65+.35*size;
        double power=Math.Min(1.12,1.29*fade);
        uint hue=Tracer;
        // Light adds to both the underlying window and the disk. A very
        // bright annulus can clip to white, so keep colour in the hot core.
        Glow(dst,tip.X,tip.Y,11.4*glow,.19*power,hue,true);
        Glow(dst,tip.X,tip.Y,7.8*glow,.33*power,tint,true);
        double glint=power*(1-Ease((flights.Count-4)/24.0));
        if(glint>.03)
        {
            for(int j=-11;j<=11;j++)
            {
                double a=1-Math.Abs(j)/12.0;
                double d=j*glow;
                Glow(dst,tip.X+d*cr,tip.Y+d*sr,1.42*glow,.78*glint*a*a,0xfffffbef,true);
                if(j>=-7 && j<=7)
                    Glow(dst,tip.X-d*sr,tip.Y+d*cr,1.24*glow,.50*glint*(1-Math.Abs(j)/8.0),hue,true);
            }
        }
        Glow(dst,tip.X,tip.Y,5.64*size,1.33*power,hue);
        Glow(dst,tip.X,tip.Y,3.26*size,1.78*power,0xfffffdf6,true);
    }
    // Direct light can be eclipsed for several seconds at a grazing
    // angle. The unresolved secondary image spreads tangentially along
    // the critical curve. Its centroid and direction come from that ray.
    void GrazingImage(uint* dst,XY other,double power,uint tint)
    {
        if(power<.018)return;
        double u=other.X-Cx,v=other.Y-Cy;
        double d=Math.Sqrt(u*u+v*v);
        if(d<.001)return;
        u/=d;v/=d;
        double radius=Math.Max(d,ViewRadius+1.46);
        for(int j=-7;j<=7;j++)
        {
            double energy=power*(1-j*j/56.0);
            double r=radius-.5*j*j/radius;
            double x=Cx+r*u-j*v,y=Cy+r*v+j*u;
            Glow(dst,x,y,2.86,.203*energy,tint,true);
            Glow(dst,x,y,1.46,.79*energy,0xfffffaf0,true);
        }
        double wing=power*(1-.36*Ease((flights.Count-8)/30.0));
        double rim=radius+2.45*LightScale;
        if(wing>.05)SparkTip(dst,new XY(Cx+rim*u,Cy+rim*v),wing,tint);
    }
    void SparkTrail(uint* dst,ref Spark s,double t,int star)
    {
        uint tint=star==1?Warm:Cool;
        double phi=s.Phase+star*Math.PI-Tau*s.Turns;
        double fade=Ease((1-t)/.052)*Ease((1-s.Drop)/.22);
        XY tip=new XY(),prev=new XY(),other=new XY();
        double length=0;
        for(int k=0;k<48;k++){
            double a=Math.Max(0,t-k*.00049);
            if(k>0 && Rate!=0)phi+=Tau*SparkTurns(s.Distance,a,t-(k-1)*.00049);
            double r=SparkRadius(s.Distance,a);
            XY spot=SparkImage(r,phi,s.Side,0);
            XY at=Contract(Tween(new XY(s.X,s.Y),spot,Ease((a+s.Drop)/SparkLaunch)),s.Drop);
            XY echo=Contract(SparkImage(r,phi,s.Side,1),s.Drop);
            if(k==0){
                tip=at;
                double u=tip.X-Cx,v=tip.Y-Cy;
                double grazing=Ease((ViewRadius+9-Math.Sqrt(u*u+v*v))/11);
                GrazingImage(dst,echo,grazing*fade*Ease(a/SparkLaunch)*Ease((r-1.8)/.95),tint);
            }
            else{
                double x=prev.X-at.X,y=prev.Y-at.Y;
                length+=Math.Sqrt(x*x+y*y);
                if(length>112)break;
                double power=fade*Ease(1-k/48.0)*Ease(1-length/112);
                if(a<SparkLaunch)power*=1-Ease((t-SparkLaunch)/.004);
                SparkLine(dst,prev,at,tint,.84*power);
                SparkLine(dst,other,echo,tint,.27*power*Ease(a/(SparkLaunch*1.4)));
            }
            prev=at;other=echo;
            if(a==0)break;
        }
        SparkTip(dst,tip,fade,tint);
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
