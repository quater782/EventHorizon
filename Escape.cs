using System.IO;
using System.IO.Compression;
using System.Reflection;
using System;

// Escape velocity. The deck and each cap have distinct, continuous motion.
// A tiny winged Esc slips away, draws a figure eight and calls the keys home.
internal sealed unsafe partial class Scene
{
    readonly short[] projection=new short[73*257*4];
    Cap hero;
    void ReadEscape()
    {
        using(Stream file=Assembly.GetExecutingAssembly().GetManifestResourceStream("escape"))
        using(var reader=new BinaryReader(new DeflateStream(file,CompressionMode.Decompress)))
        {
            var bytes=reader.ReadBytes(projection.Length*2);
            if(bytes.Length!=projection.Length*2) throw new InvalidDataException("Optical projection");
            Buffer.BlockCopy(bytes,0,projection,0,bytes.Length);
            hero=new Cap {W=reader.ReadInt32(),H=reader.ReadInt32()};
            hero.Pixels=ReadPixels(reader,hero.W*hero.H);
        }
    }
    // The projection is periodic around azimuth. Interpolate in radius and angle.
    XY Project(double r,double angle,int image)
    {
        double a=angle*(256/Tau);
        a-=Math.Floor(a/256)*256;
        double row=Math.Max(0,Math.Min(71.999,(r-1)*8));
        int col=(int)a,i=(int)row;
        int k=(i*257+(col&255))*4+image,l=k+257*4;
        double u=a-col,v=row-i;
        var p=projection;
        double ax=p[k]+(p[k+4]-p[k])*u,ay=p[k+1]+(p[k+5]-p[k+1])*u;
        double bx=p[l]+(p[l+4]-p[l])*u,by=p[l+1]+(p[l+5]-p[l+1])*u;
        double m=(image==0 && r<2.94 ? Ease((r-1)/1.94) : 1)/64;
        return new XY(Cx+(ax+(bx-ax)*v)*m,Cy+(ay+(by-ay)*v)*m);
    }
    static double RadiusAt(double outer,double q)
    {
        q=Math.Max(0,Math.Min(1,q));
        return outer-(outer-1)*q*(.55+.45*q);
    }
    const double EscapeDuration=5760;
    bool escaping;
    struct Wake { public double Angle; public bool Joined; }
    readonly Wake[] wake=new Wake[64];
    static double Clamp01(double x){return x<0?0:x>1?1:x;}
    static double Lerp(double x,double y,double t){return x+(y-x)*t;}
    static XY Tween(XY a,XY b,double t){return new XY(Lerp(a.X,b.X,t),Lerp(a.Y,b.Y,t));}
    static XY Bow(XY a,XY b,double s,double dx,double dy)
    {
        double h=4*s*(1-s);
        return new XY(a.X+(b.X-a.X)*s+dx*h,a.Y+(b.Y-a.Y)*s+dy*h);
    }
    // Perspective projection of a rocking cap, including its solid underside.
    void Tile(uint* dst,Cap k,XY p,double w,double h,double yaw,double pitch,double opacity,double cool)
    {
        if(opacity<=.004 || w<.8 || h<.8) return;
        double co=Math.Cos(yaw),si=Math.Sin(yaw);
        double sn=Math.Sin(pitch),cs=Math.Cos(pitch);
        double z=sn*.105;
        Vertex* verts=stackalloc Vertex[4];
        fixed(uint* pixels=k.Pixels)
        {
            var m=new Material {Tex=pixels,W=k.W,H=k.H,Alpha=(uint)(256*opacity),
                Cool=(uint)(cool*105)};
            for(int i=0;i<4;i++)
            {
                int right=i&1,baseRow=i>>1;
                double v=baseRow-.5;
                double mag=1/(1+z*v*2);
                double xx=w*(right-.5)*mag,yy=h*v*cs*mag;
                verts[i]=new Vertex(p.X+xx*co-yy*si,p.Y+xx*si+yy*co,
                             right*(k.W-1.001),baseRow*(k.H-1.001));
            }
            Triangle(dst,ref m,verts[0],verts[1],verts[2]);
            Triangle(dst,ref m,verts[1],verts[3],verts[2]);
        }
    }
    // Sub-pixel light strokes with a wide falloff and pearl-white cores.
    void Filament(uint* dst,XY a,XY b,uint c,double intensity,double width)
    {
        if(intensity<.012) return;
        double dx=b.X-a.X,dy=b.Y-a.Y;
        int n=Math.Max(1,(int)Math.Ceiling(Math.Sqrt(dx*dx+dy*dy)*.76));
        for(int i=0;i<n;i++)
        {
            double s=i/(double)n,x=a.X+s*dx,y=a.Y+s*dy;
            if((i&1)==0) Glow(dst,x,y,4.3*width,intensity*.14,c);
            Glow(dst,x,y,1.88*width,intensity*.83,c);
            Glow(dst,x,y,1.08*width,intensity*.93,0xffecffff);
        }
    }
    void Glint(uint* dst,XY p,uint tint,double r,double alpha)
    {
        if(alpha<.01 || r<1) return;
        Glow(dst,p.X,p.Y,r*1.16,.40*alpha,tint);
        for(int i=0;i<4;i++)
        {
            double a=i*Math.PI/2+.19;
            double x=Math.Cos(a),y=Math.Sin(a);
            for(int j=1;j<=8;j++)
                Glow(dst,p.X+x*j*r/8,p.Y+y*j*r/8,1.38,alpha*(1-j/9.0),tint);
        }
        Glow(dst,p.X,p.Y,2.6,alpha,0xffffffff);
    }
    double heading;
    int gate=-1;
    XY pull;
    void ChoosePull()
    {
        int step=gate<0?random.Next(10):(gate+random.Next(3,8))%10;
        gate=step;
        heading=(step+.17+.66*random.NextDouble())*Tau/10;
        pull=Project(5.4,heading,0);
    }
    XY Deck(double x,double y,double now,double t)
    {
        XY p=Warp(x,y,now,t);
        double u=(x-Cx)/174,v=(y-366)/65;
        double f=Ease((t-.06+.09*v)/.86);
        p.X+=(u*(27-9*v)+.18*(pull.X-Cx))*f;
        p.Y-=f*(64-24*u*u+18*u+11*v);
        return p;
    }
    // The base folds in depth, then tightens into a beam. On return the bed
    // opens out from a narrow blue seam under the descending keys.
    void Hull(uint* dst,double now,double t)
    {
        bool exit=t<2;
        double k=exit?Ease((t-.62)/.83):1-Ease((t-3.87)/.78);
        if(k>=1) return;
        fixed(uint* src=hollow)
        {
            var m=new Material {Tex=src+BoardTop*Width,W=Width,H=Height-BoardTop,
                Alpha=(uint)(256*(1-Ease((k-.13)/.84))),Cool=(uint)(95*k)};
            Vertex a=new Vertex(),b=new Vertex();
            for(int x=80;x<=436;x+=4)
            {
                double u=(x-Cx)/178.0;
                XY p=exit?Deck(x,BoardTop,now,t):new XY(x,BoardTop);
                XY q=exit?Deck(x,Height-1,now,t):new XY(x,Height-1);
                XY tip=exit?new XY(pull.X+u*37,pull.Y-12*u):new XY(Cx+u*132,366-16*(1-u*u));
                p=Tween(p,tip,k);q=Tween(q,tip,k);
                Vertex c=new Vertex(p.X,p.Y,x,0),d=new Vertex(q.X,q.Y,x,Height-BoardTop-1.001);
                if(x!=80)
                {
                    Triangle(dst,ref m,a,b,c);
                    Triangle(dst,ref m,b,d,c);
                }
                if(k>.03)
                {
                    XY seam=Tween(p,q,exit?.10:.85);
                    Glow(dst,seam.X,seam.Y,6,Math.Sin(k*Math.PI)*.55,0xff40bdff);
                    Glow(dst,seam.X,seam.Y,3.7,Math.Sin(k*Math.PI),0xffbffaff);
                }
                a=c;b=d;
            }
        }
    }
    XY Infinity(double u)
    {
        double a=Tau*u-Math.PI*.5;
        return new XY(Cx+150*Math.Sin(a),336-48*Math.Sin(2*a));
    }
    void OrbitKey(uint* dst,Cap k,int index,double t,double now)
    {
        double x=k.X+k.W*.5,y=k.Y+k.H*.5;
        double u=(x-Cx)/165,v=(y-322)/84;
        double release=.08+.54*v+.22*(1-u)*.5+.08*Math.Sin(index*3.54);
        double s=Clamp01((t-release)/.76);
        double q=Clamp01((t-release-.76)/1.32);
        if(q>=1) return;
        double radius=RadiusAt(8.22+.86*v,q);
        double az=heading-1.56*u-.48*v+.058*Math.Cos(index*3.17);
        if(q>0)
        {
            if(!wake[index].Joined)
            {
                wake[index].Joined=true;
                wake[index].Angle=az;
            }
            wake[index].Angle=OrbitStep(wake[index].Angle,radius,angleStep);
            az=wake[index].Angle;
        }
        XY p=Deck(x,y,now,t);
        XY target=Project(radius,az,0);
        double f=Ease(s);
        XY loc=Bow(p,target,f,25*u+9*Math.Sin(index*2.42),-32-18*v);
        double dissolve=Ease((q-.035)/.49);
        double scale=(1+.20*Math.Sin(Math.PI*s)-.45*f)*(1-.77*dissolve);
        double opacity=1-Ease((q-.09)/.48);
        double tilt=(.55*Math.Sin(index*1.92)+u*.48)*f;
        double pitch=Math.Sin(index*1.6+5*s)*.96*Math.Sin(s*2.53);
        uint c=index%5==0?0xffffbf80u:k.Accent?0xff9c92ffu:0xff53d6ffu;
        if(s>.05 && s<1)
        {
            XY back=Bow(p,target,Ease(Math.Max(0,s-.113)),25*u+9*Math.Sin(index*2.42),-32-18*v);
            Filament(dst,back,loc,c,.66*Math.Sin(s*Math.PI),.94);
        }
        if(q>0)
        {
            double hot=Ease(q/.31)*Ease((1-q)/.25);
            XY last=target;
            for(int j=1;j<=6;j++)
            {
                double z=j/6.0;
                XY pt=Project(radius+z*.55,az+z*.28,0);
                Filament(dst,last,pt,c,hot*(1-.92*z)*.72,.94);
                last=pt;
            }
            Glow(dst,loc.X,loc.Y,5,.57*hot,c);
            Glow(dst,loc.X,loc.Y,2.4,hot,0xffefffff);
        }
        double w=Lerp(k.W,Math.Min(36,k.W),Ease(s*1.6))*scale;
        Tile(dst,k,loc,w,k.H*scale,tilt,pitch,opacity,.60*f);
    }
    // Each point on the flight ribbon fans into a specific physical socket.
    void Reassemble(uint* dst,Cap k,int index,double t)
    {
        double x=k.X+.5*k.W,y=k.Y+.5*k.H;
        double u=(x-Cx)/170,v=(y-322)/82;
        double when=3.80+.54*(1-u)*.5+.20*v;
        if(t<when) return;
        double s=(t-when)/.64;
        if(s>=1.36){Stamp(dst,k,0,256);return;}
        double a=Clamp01(s);
        double r=Ease(a);
        double seed=(index*.61803398875)%1;
        XY start=Infinity(seed),end=new XY(x,y);
        XY p=Bow(start,end,r,18*Math.Sin(index*7.4),-50-36*seed);
        double bounce=s<1?0:Math.Sin((s-1)*Math.PI/.36)*6*(1-(s-1)/.36);
        p.Y-=bounce;
        double scale=.14+.86*Ease(a/.84);
        double twist=(1-r)*(.87-1.74*seed);
        double alpha=Ease(a/.32);
        if(a<1)
        {
            XY before=Bow(start,end,Ease(Math.Max(0,a-.084)),18*Math.Sin(index*7.4),-50-36*seed);
            Filament(dst,before,p,0xff71baff,alpha*(1-a)*.85,1.1);
            Glow(dst,x,y,9,alpha*.30,0xff59d8ff);
        }
        Tile(dst,k,p,k.W*scale,k.H*scale,twist,(1-r)*1.25,alpha,1-r);
    }
    void EscapeBoard(uint* dst,double now)
    {
        double t=(now-capture)*.001;
        UpdateSpeed(now,false);
        EraseBoard(dst);
        Hull(dst,now,t);
        if(t<3)
        {
            for(int i=keys.Count-1;i>0;i--) OrbitKey(dst,keys[i],i,t,now);
        }
        else if(t>3.72)
        {
            for(int i=1;i<keys.Count;i++) Reassemble(dst,keys[i],i,t);
        }
    }
    XY Pilot(double t)
    {
        if(t<1.96)
        {
            double p=Ease((t-.17)/1.79);
            double a=Ease(t/.42);
            XY d=Deck(Map[1].X+Map[1].W*.5,Map[1].Y+Map[1].H*.5,capture+t*1000,t);
            return Tween(d,new XY(108-50*Math.Sin(Math.PI*p),289+47*p-41*Math.Sin(Math.PI*p)+8*Math.Sin(12*t)*(1-p)),a);
        }
        if(t<3.80)
        {
            double u=(t-1.96)/1.84;
            return Infinity(.42*u+.58*Ease(u));
        }
        double rise=Ease((t-3.80)/.71);
        double land=Ease((t-4.84)/.52);
        XY p0=new XY(108+17*rise+25*Math.Sin(rise*Math.PI),336-68*rise+5*Math.Sin((t-4.51)*12)*rise);
        Cap esc=Map[1];
        XY slot=new XY(esc.X+esc.W*.5,esc.Y+esc.H*.5);
        XY pos=Bow(p0,slot,land,-36,-31);
        double hop=Clamp01((t-5.36)/.32);
        pos.Y-=9*Math.Sin(hop*Math.PI)*(1-hop);
        return pos;
    }
    // Feathered blue-white wings, swept back on the straights of the figure 8.
    void Wing(uint* dst,XY p,int sign,double amplitude,double t,double roll)
    {
        // Three tapered pinions sharing a shoulder and a moving leading edge.
        double beat=.39*Math.Sin(t*15.1+.2);
        double beta=beat+sign*roll*.56;
        double cs=Math.Cos(beta),sn=Math.Sin(beta);
        for(int j=2;j>=0;j--)
        {
            double length=29-j*5.4;
            for(int i=0;i<=32;i++)
            {
                double u=i/32.0, bend=(j-1)*3;
                double dx=length*u,dy=bend+(-22+j*7.5)*u*u-5*Math.Sin(Math.PI*u);
                double x=p.X+sign*amplitude*(13+dx*cs-dy*sn);
                double y=p.Y+amplitude*(3+dy*cs+dx*sn+j*3);
                double r=(4.8+.8*Math.Sin(Math.PI*u))*(1-u*u*u)*amplitude;
                if(i%4==0) Glow(dst,x,y,2.5*r,.19,0xff4b90ff);
                Glow(dst,x,y,r+1.25*amplitude,.93,0xff407cef);
                Glow(dst,x,y-.24*r,r+.34*amplitude,1,0xff96eaff);
                Glow(dst,x,y-.6*r,.66*r+.7*amplitude,1,0xfff3ffff);
            }
        }
    }
    void EscPilot(uint* dst,double t)
    {
        if(t>5.68)
        {
            Stamp(dst,Map[1],0,256);
            return;
        }
        XY p=Pilot(t);
        double open=Ease((t-.10)/.52)*(1-Ease((t-4.88)/.46));
        double s=Clamp01((t-1.96)/1.84);
        double head=.42*s+.58*Ease(s);
        if(t>1.96 && t<4.55)
        {
            // Persistent infinity trace. Collapse into stars as the sockets return.
            double fade=1-Ease((t-3.83)/.70);
            XY a=Infinity(0);
            for(int i=1;i<=200;i++)
            {
                double u=i/200.0;
                if(u>head) break;
                double age=head-u;
                XY b=Infinity(u);
                uint color=Mix(0xff47deff,0xffc795ff,(uint)(256*Ease(.5+.5*Math.Sin(Tau*u))));
                double power=fade*(.66+.32*Math.Exp(-10*age));
                Filament(dst,a,b,color,power,1.32);
                double wisp=fade*(.19+.36*Math.Exp(-5*age));
                double dx=6*Math.Cos(35*u-5*t),dy=7*Math.Sin(28*u-9*t);
                Glow(dst,b.X+dx,b.Y+dy,3,wisp,color);
                Glow(dst,b.X-dx*.64,b.Y-dy*.64,1.8,wisp*.76,0xffcbf2ff);
                if(i%3==0)
                {
                    double z=10+16*Math.Sin(82*u+3*t);
                    Glow(dst,b.X-z*Math.Cos(i),b.Y+z*Math.Sin(i),1.4,power,color);
                }
                a=b;
            }
            Glint(dst,Infinity(.25),0xffd2eaff,15,fade*Ease((head-.25)*5));
        }
        if(open>0)
        {
            Glow(dst,p.X,p.Y,36,.25*open,0xff84d7ff);
            for(int j=1;j<=7;j++)
            {
                XY pt=Pilot(Math.Max(0,t-j*.035));
                double phase=9.1*t+1.02*j;
                pt.X+=Math.Sin(phase*.83)*(18+1.4*j);
                pt.Y+=Math.Cos(phase)*13+j*2;
                Glint(dst,pt,j%2==0?0xff81fbff:0xffcfabff,2+2.7*Math.Sin(j*2.84+.7*t),open*(1-.11*j));
            }
        }
        double roll=.21*Math.Sin(6.8*t)*open+.29*Math.Sin(head*Tau*2)*open;
        if(open>.05)
        {
            Wing(dst,p,-1,open,t,roll);
            Wing(dst,p,1,open,t,roll);
        }
        double scale=1+1.02*open;
        Cap key=Map[1];
        Tile(dst,hero,p,key.W*scale,key.H*scale,roll,.16*open,1,0);
        if(t>5.24)
        {
            double q=Clamp01((t-5.24)/.44);
            for(int i=0;i<5;i++)
            {
                double a=.4+i*1.25;
                double r=13+19*Ease(q);
                Glint(dst,new XY(p.X+r*Math.Cos(a),p.Y+r*Math.Sin(a)),0xff91e6ff,6.5,Math.Sin(q*Math.PI));
            }
        }
    }
}
