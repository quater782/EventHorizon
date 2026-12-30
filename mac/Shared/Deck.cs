using System;

// The plate, sockets and individual keycaps share a perspective camera. A key
// launches from its current position on the moving surface, not its atlas cell.
internal sealed unsafe partial class Scene
{
    const int DeckLimit=158;
    double deckPhase,deckBank,deckPitch,deckSway,lamp,deckWave;
    double impulseTime=double.NegativeInfinity,impulseX;
    uint[] separateDeck;
    readonly double[] recoil=new double[64],shine=new double[64];

    void DeckClock()
    {
        deckPhase=PhaseTime*(Tau/12000);
        double a=deckPhase*6;
        deckBank=sr*.094+.022*Math.Sin(a);
        deckPitch=.77+.165*si+.038*Math.Cos(a);
        deckSway=6.6*Math.Sin(a)+sr*4;
        deckWave=3.8*Math.Sin(a+1.44);
        lamp=Cx+Math.Cos(deckPhase*3+1.66)*145*cr;
    }

    // Perspective divide of a bowed keyboard, including a camera-dependent rake.
    XY DeckPoint(double x,double y,double lift)
    {
        double u=(x-Cx)/172,v=(y-366)/62;
        double z=.067*v-.030*u*sr+lift*.0008;
        double scale=.985/(1-z);
        return new XY(Cx+deckSway+scale*(x-Cx)-deckBank*(y-366)*.55,
            338+deckWave+deckBank*(x-Cx)-12*u*u+scale*((y-366)*deckPitch-lift));
    }
    XY Bed(double x,double y,double now,double t)
    {
        XY a=Warp(x,y,now,t);
        return DeckPoint(a.X,y,y-a.Y);
    }
    internal void Socket(Cap k,out int x,out int y)
    {
        XY p=Bed(k.X+k.W*.5,k.Y+k.H*.5,0,0);
        x=(int)p.X;y=(int)p.Y;
    }
    Cap PickKey(double x,double y)
    {
        if(Hidden || escaping || y<DeckLimit) return null;
        Cap pick=null;
        double best=1.28;
        foreach(var k in keys)
        {
            XY p=Bed(k.X+k.W*.5,k.Y+k.H*.5,0,0);
            double dx=(x-p.X)/(k.W*.52),dy=(y-p.Y)/(k.H*deckPitch*.58);
            double d=dx*dx+dy*dy;
            if(d<best){best=d;pick=k;}
        }
        return pick;
    }
    bool DeckSurface(int x,int y)
    {
        if(Hidden || y<236 || y>430) return false;
        double u=(x-Cx)/172.0;
        double v=(y-338-sr*.094*(x-Cx)+12*u*u)/(.77+.165*si);
        return Math.Abs(v)<67 && Math.Abs(u)<1.034+.001*v;
    }
    void Resonance(double x,double now)
    {
        impulseTime=now;
        impulseX=Math.Max(94,Math.Min(422,x));
    }
    // A travelling wave in the chassis; sound generation is completely independent.
    void Springs(double now)
    {
        for(int i=0;i<keys.Count;i++)
        {
            var k=keys[i];
            double x=k.X+k.W*.5,y=k.Y+k.H*.5;
            double r=Math.Abs(x-lamp);
            double h=1.12*Math.Cos(deckPhase*6+x*.021+y*.012);
            double energy=.14+.65*Math.Max(0,1-r/67);
            double sample=now-impulseTime-Math.Abs(x-impulseX)*1.05-(y-312)*1.38;
            if(sample>=0 && sample<=770)
            {
                double a=sample/770;
                h+=8.8*Math.Sin(a*Tau*1.52)*Ease(a*12)*Ease(1-a);
                energy+=1.35*Ease(1-a*2);
            }
            recoil[i]=h;shine[i]=energy;
        }
        for(int j=flights.Count-1;j>=0;j--)
        {
            Flight f=flights[j];
            double ms=now-f.Start;
            if(ms>1450)break;
            double tx=f.Key.X+f.Key.W*.5,ty=f.Key.Y+f.Key.H*.5;
            for(int i=0;i<keys.Count;i++)
            {
                var k=keys[i];
                double dx=k.X+k.W*.5-tx,dy=k.Y+k.H*.5-ty;
                double d=Math.Sqrt(dx*dx+dy*dy);
                double t=(ms-d*1.62)/470;
                if(t>=0 && t<1)
                {
                    double strength=1/(1+d*d*.00034);
                    double pull=Math.Sin(t*Tau*1.14)*Ease(1-t)*strength;
                    recoil[i]+=pull*8;
                    shine[i]+=strength*Ease(1-t)*1.6;
                }
                // Light reaches the disk and scatters back from the impact side.
                t=(ms-f.Join*1000-Math.Abs(k.X+k.W*.5-f.JoinX)*1.04)/315;
                if(t>0 && t<1)
                {
                    double echo=Math.Sin(Math.PI*t)*Math.Max(0,(426-k.Y)/121);
                    shine[i]+=.46*echo;
                    recoil[i]+=1.9*echo;
                }
            }
        }
    }

    void DrawBoard(uint* dst,double now)
    {
        if(Active || heat>.0001){UpdateSpeed(now,false);Relax(now);}
        Springs(now);
        Tide(dst,now);
        // The thin return light belongs to the chassis; it never tints the desktop.
        for(int i=0;i<=114;i++)
        {
            double x=93+i*2.88;
            XY p=Bed(x,423,now,0);
            double d=(x-lamp)/66;
            double e=(.10+.38/(1+d*d)+.075*heat)*Math.Sin(Math.PI*i/114);
            Glow(dst,p.X,p.Y+1.5,12,e*.53,Cool);
            Glow(dst,p.X,p.Y,3.3,e,Pearl);
        }
        fixed(uint* src=hollow)
        {
            var m=new Material {Tex=src+BoardTop*Width,W=Width,H=Height-BoardTop,Alpha=256};
            Vertex* last=stackalloc Vertex[6];
            for(int x=76;x<=440;x+=4)
            {
                Vertex left=new Vertex(),right=new Vertex();
                for(int j=0;j<=5;j++)
                {
                    double v=j*(Height-BoardTop-1.001)/5;
                    XY p=Bed(x,BoardTop+v,now,0);
                    Vertex current=new Vertex(p.X,p.Y,x,v);
                    if(x>76 && j>0)
                    {
                        Triangle(dst,ref m,left,last[j],right);
                        Triangle(dst,ref m,last[j],current,right);
                    }
                    if(x>76)left=last[j];
                    right=current;last[j]=current;
                }
            }
        }
        for(int i=0;i<keys.Count;i++) DrawSwitch(dst,i,now);
        // A reflected strip sweeps across the lower lip of the case.
        for(int i=0;i<=166;i++)
        {
            XY p=Bed(99+i*1.91,424,now,0);
            double d=(p.X-lamp)/75;
            double fall=Ease(i/17.0)*Ease((166-i)/17.0);
            Glow(dst,p.X,p.Y-1,3,.37*fall/(1+d*d),Cool);
            Glow(dst,p.X,p.Y-1,1.56,fall*(.17+.57/(1+d*d)),Pearl);
        }
    }

    // Draw the legend and tapered skirt on the four independently projected corners.
    void DrawSwitch(uint* dst,int index,double now)
    {
        Cap k=keys[index];
        double x=k.X+k.W*.5,y=k.Y+k.H*.5;
        double elapsed=now-k.ResetUntil+Reset;
        double pop=k.ResetUntil==0?1:Ease((elapsed-25)/(Reset-25));
        double lift=Math.Min(12,Math.Max(-2,recoil[index]));
        double e=Math.Min(1.9,shine[index]);
        XY basePoint=Bed(x,y,now,0);
        if(pop<1 || e>.83)
        {
            Glow(dst,basePoint.X,basePoint.Y,16,.34*Math.Max(e-1,1-pop),Cool);
            Glow(dst,basePoint.X,basePoint.Y,7,.74*(1-pop),Pearl);
        }
        if(pop<=0)return;
        lift-=3.3*(1-pop);
        double tip=.19*lift;
        var a=SwitchCorner(k.X,k.Y,lift+tip,0,0);
        var b=SwitchCorner(k.X+k.W,k.Y,lift+tip,k.W-1.001,0);
        var c=SwitchCorner(k.X,k.Y+k.H,lift-tip,0,k.H-1.001);
        var d=SwitchCorner(k.X+k.W,k.Y+k.H,lift-tip,k.W-1.001,k.H-1.001);
        fixed(uint* src=k.Pixels)
        {
            var m=new Material {Tex=src,W=k.W,H=k.H,Alpha=(uint)(pop*256),
                Light=(uint)Math.Min(106,41*e+Math.Max(0,lift)*3),Tint=Mix(Cool,Pearl,127)};
            Triangle(dst,ref m,a,b,c);
            Triangle(dst,ref m,b,d,c);
        }
        if(e>.61)
        {
            double a0=Math.Min(1,e-.61);
            Glow(dst,(a.X+b.X)*.5,(a.Y+b.Y)*.5+.85,7,.29*a0,Cool);
            Glow(dst,(a.X+b.X)*.5,(a.Y+b.Y)*.5+.85,2.2,.46*a0,Pearl);
        }
    }
    Vertex SwitchCorner(double x,double y,double lift,double u,double v)
    {
        XY a=Warp(x,y,0,0);
        XY p=DeckPoint(a.X,y,y-a.Y+lift);
        return new Vertex(p.X,p.Y,u,v);
    }
    // Curved paths join the rear rail to the actual projected disk. The same
    // orbital clock drives the reflected band and the very sparse uplight.
    void Tide(uint* dst,double now)
    {
        double a=deckPhase*6,energy=Math.Min(1,heat);
        XY prev=new XY();
        for(int i=0;i<=180;i++)
        {
            double x=98+i*1.78;
            XY p=Bed(x,309.8,now,0);
            double q=(x-lamp)/58;
            double intensity=(.24+.67/(1+q*q)+.13*energy)*Ease(i/10.0)*Ease((180-i)/10.0);
            uint tint=Mix(Cool,Pearl,(uint)(152*intensity));
            if(i!=0) Filament(dst,prev,p,tint,intensity*.62,.87);
            if(i%3==0)
            {
                Glow(dst,p.X,p.Y-1.4,13,.22*intensity,Cool);
                Glow(dst,p.X,p.Y,5,.41*intensity,Pearl);
            }
            prev=p;
        }
        for(int i=0;i<34;i++)
        {
            double u=(i*.61803398875+a/Tau*(2+i%3));
            u-=Math.Floor(u);
            double sx=108+((i*89)%300);
            XY origin=Bed(sx,307,now,0);
            double phi=.37+i*2.39996-deckPhase*Spin(4.6);
            XY hit=Project(4.6,phi,0);
            double q=u*(.62+.38*u);
            double f=Ease(u*4)*Ease((1-u)*1.8)*(.36+.47*energy);
            double bend=33*Math.Sin(i*8.92)+sr*28;
            XY p=Bow(origin,hit,q,bend,6);
            double d=Math.Sqrt((p.X-Cx)*(p.X-Cx)+(p.Y-Cy)*(p.Y-Cy));
            f*=Ease((d-ViewRadius)/18);
            if(p.Y>origin.Y+3 || f<.01)continue;
            if(i%5==0)
            {
                XY old=Bow(origin,hit,Math.Max(0,q-.041),bend,6);
                Filament(dst,old,p,Cool,f,.63);
                Glow(dst,p.X,p.Y,4.8,.35*f,Cool);
            }
            Glow(dst,p.X,p.Y,i%5==0?2.3:1.65,1.6*f,Pearl);
        }
    }
    void Illumination()
    {
        uint primary=Mix(Cool,Pearl,54);
        foreach(var k in keys)
        {
            if(!k.Accent)continue;
            for(int i=0;i<k.Pixels.Length;i++)
            {
                uint p=k.Albedo[i];
                uint alpha=p>>24;
                uint r=(p>>16)&255,g=(p>>8)&255;
                if(alpha==0)continue;
                uint lum=Math.Min(256,(r*257)/Math.Max(1u,alpha));
                uint light=Mix(0xff121a2a,primary,lum);
                if(g>r*.87)light=Mix(light,Pearl,119);
                k.Pixels[i]=Scale(light,alpha+1);
                k.Refracted[i]=Illuminate(k.Pixels[i],i/k.W,k.H,164);
            }
        }
    }
}
