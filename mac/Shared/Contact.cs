using System;

internal sealed unsafe partial class Scene
{
    struct Spark
    {
        internal double Start, Last, Age, Turns, Phase, X, Y, Distance, Side, Bank, Heading;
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
            Side=ci*cr<0?-1:1,Bank=.78*Ease((.43-Math.Abs(si))/.34),Heading=Bearing*Rad,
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
    const double SparkPeriod=3520;
    static double SparkTurns(double t){return t*(2.51+.62*t);}
    static double SparkRadius(double outer,double t)
    {
        double r=Lerp(outer,3.65,t*(.63+.37*t));
        return Lerp(r,1,Ease((t-.79)/.21));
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
            Glow(dst,Cx+k.X,Cy+k.Y,2.23,.37*energy,0xff121421);
            Glow(dst,Cx+k.X,Cy+k.Y,3.20,.11*energy,color);
            Glow(dst,Cx+k.X,Cy+k.Y,1.18,.97*energy,color);
        }
    }
    static double SparkPhase(ref Spark s,double phase,double turns)
    {
        // At grazing incidence a few degrees of far-side motion map
        // across a broad arc. Reserve part of each lap for that passage.
        // The orbital axis is set at launch and stays fixed in space.
        double phi=phase-Tau*turns;
        return phi-s.Bank*Math.Cos(phi+s.Heading);
    }
    void SparkTip(uint* dst,XY tip,double fade,uint tint)
    {
        Glow(dst,tip.X,tip.Y,2.25,.74*fade,0xff121421);
        Glow(dst,tip.X,tip.Y,3.45,.25*fade,tint);
        Glow(dst,tip.X,tip.Y,1.59,fade,0xfffff8ea);
    }
    void SparkTrail(uint* dst,ref Spark s,double t,int star)
    {
        uint tint=star==1?Warm:Cool;
        double head=s.Phase+star*Math.PI;
        double fade=Ease((1-t)/.135);
        XY tip=new XY(),prev=new XY(),other=new XY();
        double length=0;
        for(int k=0;k<48;k++){
            double a=Math.Max(0,t-k*.00136);
            double trail=Rate==0?0:SparkTurns(t)-SparkTurns(a);
            double phi=SparkPhase(ref s,head,s.Turns-trail);
            double r=SparkRadius(s.Distance,a);
            XY spot=SparkImage(r,phi,s.Side,0);
            XY at=Tween(new XY(s.X,s.Y),spot,Ease(a/.07));
            XY echo=SparkImage(r,phi,s.Side,1);
            if(k==0)tip=at;
            else{
                double x=prev.X-at.X,y=prev.Y-at.Y;
                length+=Math.Sqrt(x*x+y*y);
                if(length>112)break;
                double power=fade*Ease(1-k/48.0)*Ease(1-length/112);
                SparkLine(dst,prev,at,tint,.84*power);
                SparkLine(dst,other,echo,tint,.27*power*Ease(a/.09));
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
                double speed=Rate==0?1:Rates[Rate]/Rates[2];
                double age=s.Age+speed*(now-s.Last)/SparkPeriod;
                if(Rate!=0)s.Turns+=SparkTurns(age)-SparkTurns(s.Age);
                s.Age=age;s.Last=now;sparks[i]=s;
            }
            if(s.Age>=1){sparks[i].Fired=false;continue;}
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
