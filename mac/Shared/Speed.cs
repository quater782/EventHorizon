using System;

// Movement depends on recent tap density only. The counters contain no key identities.
// A held switch can keep launching caps, but cannot charge the slingshot by itself.
internal sealed unsafe partial class Scene
{
    const int BoardTop=SkyRows;
    readonly bool[] down=new bool[768];
    readonly int[] taps=new int[30];
    long tick=-1;
    double capture=double.NegativeInfinity,heat,updated;
    internal int Captures;
    internal double Heat { get {return heat;} }
    internal void ResetSpeed()
    {
        Array.Clear(taps,0,taps.Length);
        Array.Clear(down,0,down.Length);
        ResetField();
        escaping=false;
        capture=double.NegativeInfinity;
        Captures=0; heat=updated=0; tick=-1;
    }
    void UpdateSpeed(double now,bool hit)
    {
        long next=(long)(now/50);
        if(next!=tick)
        {
            for(long i=Math.Max(tick+1,next-29);i<=next;i++) taps[i%30]=0;
            tick=next;
        }
        if(hit) taps[tick%30]++;
        // Keep the original one-second bend. Only the overdrive range and
        // the sustained 1.5 s gesture extend it. No chord can fill a time span.
        int recent=0,middle=0,early=0,occupied=0;
        for(int i=0;i<30;i++)
        {
            int n=taps[(tick+30-i)%30];
            if(i<10) recent+=n;
            else if(i<20) middle+=n;
            else early+=n;
            if(n!=0) occupied++;
        }
        int count=recent+middle;
        double target=Ease((count-1)/11.0)+.45*Ease((count-12)/6.0);
        double dt=Math.Max(0,now-updated);
        heat+=(target-heat)*(1-Math.Exp(-dt/(target>heat?120:275)));
        updated=now;
        if(hit && !Hidden && recent>=8 && middle>=8 && early>=8 &&
            count+early>=27 && occupied>=22 && now-capture>=11000)
        {
            capture=now;
            ChoosePull();
            escaping=true;
            Array.Clear(wake,0,wake.Length);
            Captures++;
        }
    }
    void Pulse(double now){UpdateSpeed(now,true);}
    internal void ShowBoard(bool visible)
    {
        Hidden=!visible;
        ResetField();
        escaping=false;
        capture=double.NegativeInfinity;
        Hover=0;
        heat=0;
        Array.Clear(taps,0,taps.Length);
    }
    XY Launch(Cap key,double now)
    {
        double t=(now-capture)*.001;
        if(Hidden || (escaping && t>.17 && t<5.16))
            return new XY(82+random.NextDouble()*352,Headroom+260+random.NextDouble()*26);
        double x=key.X+.5*key.W,y=key.Y+.5*key.H;
        XY p=Bed(x,y,now,t);
        p.Y-=11;
        return p;
    }
    // An impulse affects the switches around its physical socket. The field
    // follows a second key without discarding the first key's return motion.
    readonly double[] force=new double[516],strain=new double[516],row=new double[516],focus=new double[516];
    double lastField=double.NaN;
    void ResetField()
    {
        Array.Clear(force,0,force.Length);
        Array.Clear(strain,0,strain.Length);
        Array.Clear(row,0,row.Length);
        Array.Clear(focus,0,focus.Length);
        lastField=double.NaN;
    }
    void Relax(double now)
    {
        double dt=now-lastField;
        lastField=now;
        if(!(dt>0)) return;
        double decay=Math.Exp(-dt/380),rise=1-Math.Exp(-dt/54);
        for(int i=74;i<=442;i++)
        {
            strain[i]+=(force[i]-strain[i])*rise;
            row[i]+=(focus[i]-row[i])*rise;
            force[i]*=decay;
        }
    }
    void Tug(Cap key,double time)
    {
        if(Hidden || escaping) return;
        Relax(time);
        double x=key.X+key.W*.5;
        double y=(key.Y+key.H*.5-DeckDatum)/63;
        for(int i=74;i<=442;i++)
        {
            double d=(i-x)/(228+key.W*.25);
            if(Math.Abs(d)>=1) continue;
            double r=1-d*d, a=r*r*r;
            // Do not hand a whole strip to the latest key in one frame.
            // Neighbouring sockets blend continuously, including across rows.
            focus[i]+=.68*a*(y-focus[i]);
            // Blend overlapping pulls without the crease of a pointwise max.
            // A single press keeps its unit peak and the same rise time.
            double prior=force[i], add=a*(1-prior), keep=prior*(1-a);
            if(add>0) force[i]=prior+add*add/(keep+add);
        }
    }
    XY Warp(double x,double y,double now,double t)
    {
        int slot=(int)x;
        double v=(y-DeckDatum)/63;
        // One stroke already bends the plate. At high rates the single impulse
        // yields to the stronger sustained field, without clipping its crest.
        double forceLevel=heat+.18*Math.Max(0,1-heat);
        double flex=forceLevel*strain[slot]/(.48+.52*strain[slot])*(escaping?1-Ease((t-.04)/.62):1);
        double d=v-row[slot];
        return new XY(x-12*(x-Cx)/174*flex*(1-.31*v),
                      y-flex*(52-5*v-6*d*d));
    }
}
