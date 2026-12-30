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
    internal bool Animating { get {return Active || shining || Refining;} }
    internal void Tap(int x,int y,double now)
    {
        if(Paused) return;
        if(!Hidden && y>=BoardTop)
        {
            foreach(Cap k in keys)
                if(x>=k.X && y>=k.Y && x<k.X+k.W && y<k.Y+k.H)
                {
                    LaunchCap(k,now);
                    return;
                }
            return;
        }
        if(y>=BoardTop || x<0 || y<0 || x>=Width) return;
        double dx=x-Cx,dy=y-Cy;
        double az=Math.Atan2((dy*cr-dx*sr)/si,dx*cr+dy*sr);
        chain=now-cadence<610?chain+1:1;
        cadence=now;
        sparks[sparkIndex]=new Spark{Start=now,Phase=az,Fired=true,Pair=chain%3==0,
            X=x,Y=y,Distance=Math.Min(9.25,Math.Max(4.5,Math.Sqrt(dx*dx+dy*dy)*LightCone.Critical/ViewRadius+.9))};
        sparkIndex=(sparkIndex+1)%sparks.Length;
        shining=true;
    }
    void ResetContact()
    {
        shining=false;chain=0;cadence=double.NegativeInfinity;
        Array.Clear(sparks,0,sparks.Length);
    }
    void ContactLight(uint* dst,double now)
    {
        shining=false;
        for(int i=0;i<sparks.Length;i++)
        {
            if(!sparks[i].Fired) continue;
            Spark s=sparks[i];
            double t=(now-s.Start)/1940;
            if(t>=1){sparks[i].Fired=false;continue;}
            shining=true;
            if(t<0) continue;
            double ring=ViewRadius*(1+.72*Ease(t*2.4));
            double strength=Ease(1-2.3*t);
            if(strength>.01)
            {
                for(int n=0;n<222;n++)
                {
                    double a=n*Tau/222;
                    double fade=.55+.45*Math.Cos(a-s.Phase+7*t);
                    Glow(dst,Cx+ring*Math.Cos(a),Cy+ring*Math.Sin(a),3.2,.54*strength*fade,Pearl);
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
                    double opacity=e*Ease(1-u)*(.56+.36*Math.Cos(23*u-t*44))*ci;
                    double x=Cx-z*sr+cr*w,y=Cy+z*cr+sr*w;
                    Glow(dst,x,y,7-u*4,opacity*.14,Cool);
                    Glow(dst,x,y,2.1,opacity,Pearl);
                }
            }
        }
    }
}
