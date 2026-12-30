using System;

internal sealed unsafe partial class Scene
{
    struct Spark
    {
        internal double Start, Phase, X, Y, Distance;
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
        sparks[sparkIndex]=new Spark{Start=now,Phase=az,Fired=true,Pair=chain%3==0,
            X=x,Y=y,Distance=Math.Min(9.25,Math.Max(4.5,Math.Sqrt(dx*dx+dy*dy)*LightCone.Critical/ViewRadius+.9))};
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
                dst[y*Width+x]=Mix(Mix(sample[0],sample[1],a),Mix(sample[Width],sample[Width+1],a),b);
            }
        }
        if(HasBackdrop)Array.Clear(portal,first,last-first);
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
            if(t>=1){sparks[i].Fired=false;continue;}
            shining=true;
            if(t<0) continue;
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
            for(int star=0;star<count;star++)
            {
                uint tint=star==1?Warm:Cool;
                double head=s.Phase+star*Math.PI;
                XY previous=new XY(),tip=new XY();
                for(int k=0;k<28;k++)
                {
                    double a=Math.Max(0,t-k*.0046);
                    double r=RadiusAt(s.Distance,a);
                    double phi=head-7.8*a-4*a*a;
                    XY spot=Project(r,phi,0);
                    XY where=Tween(new XY(s.X,s.Y),spot,Ease(a/.19));
                    if(k==0) tip=where;
                    double power=Ease((1-t)/.22)*Ease((28-k)/28.0);
                    if(k>0) Filament(dst,previous,where,tint,power*.82,1.1);
                    if(Math.Sin(phi)<0)
                    {
                        XY secondary=Project(r,phi,2);
                        Glow(dst,secondary.X,secondary.Y,2.6,power*.35*Ease(a/.23),tint);
                    }
                    previous=where;
                }
                double v=Ease((1-t)/.17);
                Glow(dst,tip.X,tip.Y,13,.45*v,tint);
                Glint(dst,tip,tint,8,v);
            }
            if(s.Pair)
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
