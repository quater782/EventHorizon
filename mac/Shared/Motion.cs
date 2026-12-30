using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.CompilerServices;

internal sealed unsafe partial class Scene
{
    // Each row has the direct and second image of an orbiting surface element.
    // Reprojected when the camera moves.
    readonly float[] transfer=new float[TrackCount*321*5];
    // The keyboard is only displaced, never heated. The local bow follows the
    // pressed key and unwinds within half a second. Several waves use max, not sum.
    readonly float[] bow=new float[516];
    void KeyboardLens(uint* dst,double now)
    {
        int lo=Width,hi=0;
        Array.Clear(bow,0,bow.Length);
        for(int i=flights.Count-1;i>=0;i--)
        {
            var f=flights[i];
            double t=(now-f.Start)/540;
            if(t>=1) break;
            double wave=9*Ease(t/.26)*Ease((1-t)/.74);
            double center=f.Key.X+.5*f.Key.W;
            int x0=Math.Max(86,(int)center-90),x1=Math.Min(430,(int)center+91);
            lo=Math.Min(lo,x0);hi=Math.Max(hi,x1);
            for(int x=x0;x<x1;x++)
            {
                double a=(x-center)/90;
                float dy=(float)(wave*(1-a*a)*(1-a*a));
                if(dy>bow[x]) bow[x]=dy;
            }
        }
        for(int x=lo;x<hi;x++)
        {
            int d=(int)(bow[x]*256);
            if(d<=0) continue;
            for(int y=KeyboardTop-10;y<Height;y++)
            {
                // Fade at the bottom bezel, keeping the outline attached.
                int shift=d*(Height-y)/139;
                int off=y*Width+x,src=off+(shift>>8)*Width;
                if(src+Width<Width*Height) dst[off]=Mix(dst[src],dst[src+Width],(uint)(shift&255));
            }
        }
    }
    struct XY
    {
        public double X,Y;
        public XY(double x,double y){X=x;Y=y;}
    }
    struct Vertex
    {
        public double X,Y,U,V;
        public Vertex(double x,double y,double u,double v){X=x-.5;Y=y-.5;U=u;V=v;}
    }
    XY Image(int lane,double q,int image)
    {
        double a=Math.Max(.0001,Math.Min(319.999,32+256*q));
        int i=(int)a,k=lane+i*5+image;
        double f=a-i;
        return new XY(Cx+transfer[k]+(transfer[k+5]-transfer[k])*f,
                      Cy+transfer[k+1]+(transfer[k+6]-transfer[k+1])*f);
    }
    double Far(int lane,double q)
    {
        double a=Math.Max(.0001,Math.Min(319.999,32+256*q));
        int k=lane+(int)a*5+4;
        return transfer[k]+(transfer[k+5]-transfer[k])*(a-(int)a);
    }
    Random random=new Random();
    int previousLane=-1;
    internal void Seed(int seed){ random=new Random(seed); previousLane=-1; gate=-1; }
    const int TrackCount=48;
    int PickLane()
    {
        // Positions in the lens plane are nonuniform. Reject nearby projected
        // entries even when their numerical track indices are far apart.
        int track=random.Next(TrackCount);
        if(previousLane>=0)
        {
            XY prev=Image(previousLane*321*5,0,0);
            int stride=random.Next(2)==0?17:31;
            for(int i=0;i<TrackCount;i++,track=(track+stride)%TrackCount)
            {
                XY next=Image(track*321*5,0,0);
                double x=next.X-prev.X,y=next.Y-prev.Y;
                if(x*x+y*y>=58*58*ViewRadius*ViewRadius/(Radius*Radius)) break;
            }
        }
        previousLane=track;
        return track;
    }
    // Keep the complete transfer curve. Only the clock changes with disk rate.
    // At rest the azimuth stops and the existing image contracts radially.
    double FlightTime(ref Flight f,double age)
    {
        double join=f.Join*1000;
        double dt=age-Math.Max(join,f.LastAge);
        f.LastAge=age;
        if(dt>0)
        {
            if(Rate==0) f.Drop=Math.Min(1,f.Drop+dt/(4300-join));
            f.Offset+=dt*(Rates[Rate]/Rates[2]-1);
        }
        return age+f.Offset;
    }
    XY Contract(XY p,double drop)
    {
        if(drop<=0) return p;
        double k=1-Ease(drop);
        return new XY(Cx+(p.X-Cx)*k,Cy+(p.Y-Cy)*k);
    }
    void Prepare(ref Flight f)
    {
        int track=PickLane();
        f.Lane=track*321*5;
        f.Bend=(random.NextDouble()-.5)*186;
        f.Rise=50+random.NextDouble()*90;
        f.Join=.60+random.NextDouble()*.26;
        XY from=Launch(f.Key,f.Start);
        f.StartX=from.X; f.StartY=from.Y;
        Aim(ref f);
    }
    void Aim(ref Flight f)
    {
        XY p=Image(f.Lane,0,0),p1=Image(f.Lane,.004,0);
        f.JoinX=p.X; f.JoinY=p.Y;
        double fall=4.30-f.Join;
        f.GuideX=p.X-Math.Min(70,Math.Max(-70,(p1.X-p.X)*f.Join/(3*.004*fall)));
        f.GuideY=p.Y-Math.Min(48,Math.Max(-48,(p1.Y-p.Y)*f.Join/(3*.004*fall)));
    }
    XY Lift(ref Flight f,double t)
    {
        double x=f.StartX,y=f.StartY;
        double a=t/f.Join,b=1-a;
        return new XY(b*b*b*x+3*a*b*b*Math.Max(32,Math.Min(Width-32,x+f.Bend))+3*a*a*b*f.GuideX+a*a*a*f.JoinX,
                      b*b*b*y+3*a*b*b*(y-f.Rise)+3*a*a*b*f.GuideY+a*a*a*f.JoinY);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static uint Illuminate(uint color,int j,int h,uint cool)
    {
        if(color==0) return 0;
        uint icy=j<=2?0xff1d6a99u:j<=4?0xff7bdeffu:j>=h-4?0xff73edffu:
                 j>=h-7?0xff1462a6u:0xffe7fdffu;
        if(((color>>8)&255)<95 && j<h-7) icy=0xff09223eu;
        return Mix(color,Scale(icy,(color>>24)+1),cool);
    }

    // Scan-convert two continuously textured triangles per section. Half-open
    // edges keep curved UV strips connected without overpainting their seams.
    struct Material
    {
        public uint* Tex;
        public int W,H;
        public uint Alpha,Cool;
        public bool Compact;
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static void Swap(ref Vertex a,ref Vertex b){Vertex c=a;a=b;b=c;}
    void Triangle(uint* dst,ref Material mat,Vertex a,Vertex b,Vertex c)
    {
        if(a.Y>b.Y) Swap(ref a,ref b);
        if(b.Y>c.Y) Swap(ref b,ref c);
        if(a.Y>b.Y) Swap(ref a,ref b);
        int top=Math.Max(0,(int)Math.Ceiling(a.Y)),bottom=Math.Min(Height,(int)Math.Ceiling(c.Y));
        if(top>=bottom) return;
        double abx=b.X-a.X,aby=b.Y-a.Y,acx=c.X-a.X,acy=c.Y-a.Y;
        double det=abx*acy-acx*aby;
        if(Math.Abs(det)<.0001) return;
        double ux=((b.U-a.U)*acy-(c.U-a.U)*aby)/det;
        double vx=((b.V-a.V)*acy-(c.V-a.V)*aby)/det;
        double uy=((c.U-a.U)*abx-(b.U-a.U)*acx)/det;
        double vy=((c.V-a.V)*abx-(b.V-a.V)*acx)/det;
        int w=mat.W,h=mat.H;
        for(int y=top;y<bottom;y++)
        {
            double x0=a.X+(y-a.Y)*acx/acy;
            double x1=y<b.Y?a.X+(y-a.Y)*abx/aby:b.X+(y-b.Y)*(c.X-b.X)/(c.Y-b.Y);
            int left=Math.Max(0,(int)Math.Ceiling(Math.Min(x0,x1)));
            int right=Math.Min(Width,(int)Math.Ceiling(Math.Max(x0,x1)));
            double u=a.U+ux*(left-a.X)+uy*(y-a.Y);
            double v=a.V+vx*(left-a.X)+vy*(y-a.Y);
            int pos=y*Width+left;
            if(mat.Compact)
            {
                // Dense overlapping arcs use prelit texels; preserve every flight,
                // all optical images, the exact path and all frame deadlines.
                uint* tex=mat.Tex;
                uint opacity=mat.Alpha;
                int ui=(int)((u+.5)*65536),vi=(int)((v+.5)*65536);
                int du=(int)(ux*65536),dv=(int)(vx*65536);
                for(int x=left;x<right;x++,pos++,ui+=du,vi+=dv)
                {
                    int tx0=ui>>16,ty0=vi>>16;
                    if((uint)tx0>=(uint)w || (uint)ty0>=(uint)h) continue;
                    uint c0=tex[ty0*w+tx0];
                    if(c0==0) continue;
                    uint weight=opacity;
                    dst[pos]=Over(dst[pos],Scale(c0,weight));
                }
                continue;
            }
            for(int x=left;x<right;x++,pos++,u+=ux,v+=vx)
            {
                if(u<0 || v<0 || u>=w-1 || v>=h-1) continue;
                int i=(int)u,j=(int)v;
                uint* tex=mat.Tex+j*w+i;
                uint frac=(uint)((u-i)*256);
                uint color=Mix(Mix(tex[0],tex[1],frac),Mix(tex[w],tex[w+1],frac),(uint)((v-j)*256));
                if(color==0) continue;
                if(mat.Cool!=0) color=Illuminate(color,j,h,mat.Cool);
                uint opacity=mat.Alpha;
                if(opacity!=256) color=Scale(color,opacity);
                dst[pos]=Over(dst[pos],color);
            }
        }
    }
    void KeyFace(uint* dst,ref Flight f,XY p,double q,double span,double lift,double power)
    {
        Cap k=f.Key;

        double tilt=Ease((q+.018)/.114);
        double stretch=Ease((q-.035)/.33);
        double lens=Ease((q+.015)/.11);
        double baseW=k.W+(Math.Min(k.W,42)-k.W)*lift;
        double halfHeight=k.H*.5*(1.0-.31*stretch);
        if(q<-.018)
        {
            double a=f.Join/(4.30-f.Join);
            double rise=Ease((q+a)/(a-.018));
            double rock=Math.Sin(Math.PI*rise);
            double pitch=.63*rock, yaw=f.Bend*.0042*rock;
            double w=baseW*(1+.14*rock);
            // The skirt and the face pivot together, including the first few
            // frames when a key is still in front of its socket.
            Tile(dst,k,p,w,k.H*(1+.12*rock),yaw,pitch,power,0);
            return;
        }
        bool compact=flights.Count>36 && lens>=.99;
        double crowd=Ease((flights.Count-30)*.015);
        halfHeight*=1-.53*crowd*stretch;
        double shear=Ease((q-.033)/.23);
        int pieces=lens==0?1:compact?6:10;
        double dx=0,dy=0;
        if(lens<1)
        {
            XY a=Image(f.Lane,0,0),b=Image(f.Lane,.012,0);
            double angle=Math.Atan2(b.Y-a.Y,b.X-a.X)*tilt;
            dx=baseW*Math.Cos(angle);dy=baseW*Math.Sin(angle);
        }
        // Each part of the printed face has its own apparent sky coordinate.
        // The leading edge falls sooner, so it can be inside while the back
        // of the same key is still tracing the outside of the ring.
        XY* curve=stackalloc XY[36];
        for(int i=0;i<=pieces;i++)
        {
            double s=(double)i/pieces-.5;
            XY target=lens>0?Contract(Image(f.Lane,q+s*span,0),f.Drop):p;
            curve[i]=new XY((1-lens)*(p.X+dx*s)+lens*target.X,
                            (1-lens)*(p.Y+dy*s)+lens*target.Y);
        }
        fixed(uint* tex=compact?k.Refracted:k.Pixels)
        {
            var m=new Material {Compact=compact,Tex=tex,W=k.W,H=k.H,Alpha=(uint)(256*power*(1-.27*shear)),
                 Cool=(uint)(134*Math.Max(tilt,lens))};
            Vertex prevA=new Vertex(),prevB=new Vertex();
            for(int j=0;j<=pieces;j++)
            {
                XY l=curve[j==0?0:j-1],r=curve[j==pieces?pieces:j+1],c=curve[j];
                double tx=r.X-l.X,ty=r.Y-l.Y;
                double norm=Math.Sqrt(tx*tx+ty*ty);
                double x=(double)j/pieces,s=2*x-1;
                // Lensing tapers both extremities while protecting the glyph.
                // The nonlinear UV distribution leaves less of the arc to a
                // single printed stroke, making the folded image legible.
                double h=halfHeight*(1+shear*(.36-1.30*s*s))/Math.Max(.1,norm);
                double u=(k.W-1.001)*(x+shear*.235*s*(1-s*s));
                Vertex va=new Vertex(c.X+ty*h,c.Y-tx*h,u,0);
                Vertex vb=new Vertex(c.X-ty*h,c.Y+tx*h,u,k.H-1.001);
                if(j>0)
                {
                    Triangle(dst,ref m,prevA,prevB,va);
                    Triangle(dst,ref m,prevB,vb,va);
                }
                prevA=va;prevB=vb;
            }
        }
    }
    void LastLight(uint* dst,ref Flight f,double q)
    {
        // Redshift the last caustic as the leading edge reaches the centre.
        double pulse=Ease((q-.77)/.15)*Ease((1.053-q)/.102);
        if(pulse<=0) return;
        XY knot=Image(f.Lane,q+.014,0);
        Glow(dst,knot.X,knot.Y,7.5,.34*pulse,0xffff8444);
        Glow(dst,knot.X,knot.Y,2.4,.87*pulse,0xffffecb9);
        double az=Math.Atan2(knot.Y-Cy,knot.X-Cx);
        for(int i=0;i<26;i+=flights.Count>36?3:1)
        {
            double a=az+(i-13)*.023;
            double factor=1-Math.Abs(i-13)/14.0;
            Glow(dst,Cx+ViewRadius*Math.Cos(a),Cy+ViewRadius*Math.Sin(a),2.45,.65*pulse*factor,0xfffff7c6);
        }
    }
    void Advance(uint* dst,ref Flight f,double t)
    {
        double q=(t-f.Join)/(4.30-f.Join);
        XY center=q<0?Lift(ref f,t):Contract(Image(f.Lane,q,0),f.Drop);
        double lift=Ease((t-.18)/.5);
        double back=Far(f.Lane,q);
        double power=Ease((1.058-q)/.095);
        double span=.041+.119*Ease(q/.44)+.071*back+.086*Ease((q-.55)/.4);
        double echo=back*Ease((q-.02)/.12);
        if(t>.04 && t<f.Join+.05)
        {
            for(int i=1;i<=12;i+=flights.Count>36?2:1)
            {
                XY pt=Lift(ref f,Math.Max(0,Math.Min(f.Join,t-i*.010)));
                if(pt.Y<KeyboardTop-8)
                    Glow(dst,pt.X,pt.Y,2.7,(13-i)*.044,0xffb6eeff);
            }
        }
        // The outer cap is still legible. Inside the disk only its continuous
        // luminous profile follows the two precomputed optical paths.
        double light=Math.Max(Ease((q-.057)/.116),Ease(f.Drop/.23));
        if(f.Drop>0) power*=1-Ease((f.Drop-.78)/.22);
        if(light<1) KeyFace(dst,ref f,center,q,span,lift,1-light);
        if(light>0)
        {
            if(echo>.04) Arc(dst,ref f,q,span*1.06,echo*.91*light,true);
            Arc(dst,ref f,q,span,light*power,false);
        }
        if(q>.77 && f.Drop==0) LastLight(dst,ref f,q);
        if(Test!=null)
        {
            f.Frames++;
            double x=center.X-Cx,y=center.Y-Cy,r=Math.Sqrt(x*x+y*y);
            if(t<.14) f.Stages|=1;
            // Near-side entries project in front of the shadow. Their real
            // launch radii are in the outer disk even when foreshortened.
            int lane=f.Lane/(321*5);
            bool front=lane>=36 && lane<=43 && q<.055 &&
                Math.Abs(center.X-f.JoinX)<90 && Math.Abs(center.Y-f.JoinY)<42;
            if(q>=0 && q<.20 && (r>=128*ViewRadius/Radius || front)) f.Stages|=2;
            if(q>.18 && span>.1 && r>ViewRadius) f.Stages|=4;
            if(light>.95 && echo>.70) f.Stages|=8;
            if(q>.55 && r<ViewRadius && r>16*ViewRadius/Radius) f.Stages|=16;
            if(q>.85 && r<=12) f.Stages|=32;
        }
    }
}


