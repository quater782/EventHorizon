using System;

// The plate, sockets and individual keycaps share a perspective camera. A key
// launches from its current position on the moving surface, not its atlas cell.
internal sealed unsafe partial class Scene
{
    const int DeckLimit=Headroom+158;
    const int DeckLine=Headroom+338;
    double deckPhase,deckBank,deckPitch,deckSway,lamp,deckWave;
    double impulseTime=double.NegativeInfinity,impulseX;
    uint[] separateDeck;
    readonly double[] recoil=new double[64],shine=new double[64];

    void DeckClock()
    {
        deckPhase=PhaseTime*(Tau/12000);
        double a=deckPhase*6;
        deckBank=sr*ci*.094+.022*Math.Sin(a);
        deckPitch=.77+.165*Math.Abs(si)+.038*Math.Cos(a);
        deckSway=6.6*Math.Sin(a)+sr*ci*4;
        deckWave=3.8*Math.Sin(a+1.44);
        // The approaching knot in Disk() and its reflection share a position,
        // including the perspective shift as the disk is turned edge-on.
        XY keyLight=Project(3.38,-3*deckPhase,0);
        lamp=Cx+(keyLight.X-Cx)*(1.51*Radius/ViewRadius);
    }

    // Perspective divide of a bowed keyboard, including a camera-dependent rake.
    XY DeckPoint(double x,double y,double lift)
    {
        double u=(x-Cx)/172,v=(y-DeckDatum)/62;
        double z=.067*v-.030*u*sr*ci+lift*.0008;
        double scale=.985/(1-z);
        return new XY(Cx+deckSway+scale*(x-Cx)-deckBank*(y-DeckDatum)*.55,
            DeckLine+deckWave+deckBank*(x-Cx)-12*u*u+scale*((y-DeckDatum)*deckPitch-lift));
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
        if(Hidden || y<Headroom+236 || y>Headroom+430) return false;
        double u=(x-Cx)/172.0;
        double v=(y-DeckLine-sr*ci*.094*(x-Cx)+12*u*u)/(.77+.165*Math.Abs(si));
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
            double h=1.12*Math.Cos(deckPhase*6+x*.021+(y-Headroom)*.012);
            double band=Math.Max(0,1-r/69);
            double energy=.12+.73*band+.22*band*Math.Cos((y-Headroom-317)*.057+deckPhase*6);
            double sample=now-impulseTime-Math.Abs(x-impulseX)*1.05-(y-Headroom-312)*1.38;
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
                    double echo=Math.Sin(Math.PI*t)*Math.Max(0,(Headroom+426-k.Y)/121);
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
        Rail(dst,now,true);
        fixed(uint* src=hollow)
        {
            var m=new Material {Tex=src+BoardTop*Width,W=Width,H=Height-BoardTop,Alpha=256};
            Vertex* last=stackalloc Vertex[6];
            int slices=heat>.35?5:2;
            int dx=heat>.35?4:7;
            for(int x=76;x<=440;x+=dx)
            {
                Vertex left=new Vertex(),right=new Vertex();
                for(int j=0;j<=slices;j++)
                {
                    double v=j*(Height-BoardTop-1.001)/slices;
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
        Rail(dst,now,false);
    }

    // Integrate one short light profile per display column. The reflection is
    // strongest under the current orbital highlight and at a returning caustic.
    void Rail(uint* dst,double now,bool rear)
    {
        int length=rear?15:9;
        double start=rear?96:97,level=Headroom+(rear?309.6:423.2);
        XY prev=Bed(start,level,now,0);
        for(int i=1;i<=108;i++)
        {
            double sourceX=start+3*i;
            XY p=Bed(sourceX,level,now,0);
            double f=Ease(i*.13)*Ease((109-i)*.13);
            double x=(sourceX-lamp)/62;
            double q=(sourceX+lamp-2*Cx)/47;
            double focus=1/(1+x*x);
            double a=rear?.37+.58*focus+.19*heat:.25+.57*focus+.095*heat;
            double reflection=Ease((.52-(sourceX-Cx)*cr*ci/339));
            uint gasColor=Mix(Warm,Cool,(uint)(256*reflection));
            double intensity=Math.Min(1.0,f*(a+.13/(1+q*q)));
            uint spec=Mix(gasColor,Pearl,155);
            double slope=(p.Y-prev.Y)/Math.Max(.01,p.X-prev.X);
            int limit=Math.Min(Width,(int)Math.Ceiling(p.X));
            for(int j=Math.Max(0,(int)Math.Ceiling(prev.X));j<limit;j++)
            {
                double cy=prev.Y+(j-prev.X)*slope;
                int y0=Math.Max(0,(int)cy-(rear?length:3));
                int y1=Math.Min(Height,(int)cy+(rear?5:length));
                for(int y=y0;y<y1;y++)
                {
                    double dy=y+.5-cy,d2=dy*dy;
                    double feather=1-d2/(length*length);
                    double glow=intensity*(rear?.33:.20)*feather*feather;
                    double line=.87*intensity/(1+1.85*d2);
                    int pixel=y*Width+j;
                    dst[pixel]=Over(dst[pixel],Scale(gasColor,(uint)(256*glow)));
                    if(d2<12) dst[pixel]=Over(dst[pixel],Scale(spec,(uint)(256*line)));
                }
            }
            prev=p;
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
                Light=(uint)Math.Min(132,58*e+Math.Max(0,lift)*3),
                Tint=Mix(Mix(Warm,Cool,(uint)(256*Ease(.52-(x-Cx)*cr*ci/339))),Pearl,94)};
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
        for(int i=0;i<34;i++)
        {
            double u=(i*.61803398875+a/Tau*(2+i%3));
            u-=Math.Floor(u);
            double sx=108+((i*89)%300);
            XY origin=Bed(sx,Headroom+307,now,0);
            double phi=.37+i*2.39996-deckPhase*Spin(4.6);
            XY hit=Project(4.6,phi,0);
            double q=u*(.62+.38*u);
            double f=Ease(u*4)*Ease((1-u)*1.8)*(.36+.47*energy);
            double bend=33*Math.Sin(i*8.92)+sr*ci*28;
            XY p=Bow(origin,hit,q,bend,6);
            double d=Math.Sqrt((p.X-Cx)*(p.X-Cx)+(p.Y-Cy)*(p.Y-Cy));
            f*=Ease((d-ViewRadius)/18);
            if(p.Y>origin.Y+3 || f<.01)continue;
            if(i%5==0)
            {
                XY old=Bow(origin,hit,Math.Max(0,q-.041),bend,6);
                Filament(dst,old,p,Cool,f,.63);
                Glow(dst,p.X,p.Y,3.1,.20*f,Cool);
            }
            Glow(dst,p.X,p.Y,i%5==0?1.48:1.16,1.24*f,Pearl);
        }
    }
    void Illumination()
    {
        uint primary=Mix(Cool,Pearl,54);
        foreach(var k in keys)
        {
            if(!k.Accent){
                for(int j=0;j<k.Pixels.Length;j++)
                    k.Refracted[j]=Illuminate(k.Pixels[j],j/k.W,k.H,164);
                continue;
            }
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
