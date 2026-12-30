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
        int i=(int)a&-projectionStep,k=lane+i*5+image,j=k+5*projectionStep;
        double f=(a-i)/projectionStep;
        return new XY(Cx+transfer[k]+(transfer[j]-transfer[k])*f,
                      Cy+transfer[k+1]+(transfer[j+1]-transfer[k+1])*f);
    }
    double Depth(int lane,double q)
    {
        double a=Math.Max(.0001,Math.Min(319.999,32+256*q));
        int i=(int)a&-projectionStep,k=lane+i*5+4;
        return transfer[k]+(transfer[k+5*projectionStep]-transfer[k])*(a-i)/projectionStep;
    }
    Body BodyAt(int lane,double q)
    {
        return bodies[lane/5+Math.Max(0,Math.Min(320,(int)(32.5+q*256)))];
    }
    double Obscured(Body b,double depth)
    {
        // The disk intercepts the ray from a key below it. A near key on
        // the observer's side of the plane stays clear of the foreground.
        return Math.Max(Ease(.5-b.z*si*17)*Ease((.94-depth)*1.5),Ease((-depth-.06)*1.12)*.73);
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
        XY prev=previousLane>=0?Image(previousLane*321*5,0,0):new XY(-500,-500);
        int stride=random.Next(2)==0?17:31;
        for(int i=0;i<TrackCount;i++,track=(track+stride)%TrackCount)
        {
            XY next=Image(track*321*5,0,0);
            double x=next.X-prev.X,y=next.Y-prev.Y;
            double dx=next.X-Cx,dy=next.Y-Cy;
            if(x*x+y*y>=58*58 && dx*dx+dy*dy>=(Radius+10)*(Radius+10) &&
                next.Y>17 && next.Y<SkyRows-16)break;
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
        double dx=p.X-Cx,dy=p.Y-Cy;
        double k=Lerp(1,Math.Min(1,ViewRadius/Math.Max(.1,Math.Sqrt(dx*dx+dy*dy))),Ease(drop));
        return new XY(Cx+(p.X-Cx)*k,Cy+(p.Y-Cy)*k);
    }
    void Prepare(ref Flight f)
    {
        int track=PickLane();
        f.Lane=track*321*5;
        f.Bend=(random.NextDouble()-.5)*192;
        f.Rise=65+random.NextDouble()*88;
        f.Join=.60+random.NextDouble()*.26;
        XY from=Launch(f.Key,f.Start);
        f.StartX=from.X; f.StartY=from.Y;
        Aim(ref f);
    }
    void Aim(ref Flight f)
    {
        XY p=Image(f.Lane,0,0),p1=Image(f.Lane,.004,0);
        f.JoinX=p.X; f.JoinY=p.Y;
        double fall=(4.30-f.Join)/Math.Max(.01,Rates[Rate]/Rates[2]);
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
    uint Illuminate(uint color,int j,int h,uint cool)
    {
        if(color==0) return 0;
        uint icy=j<=2?Spectra[Palette][0]:j<=4?Pearl:j>=h-4?Cool:
                 j>=h-7?Spectra[Palette][0]:Mix(Pearl,0xffffffff,119);
        if(((color>>8)&255)<95 && j<h-7) icy=Mix(0xff101624,Spectra[Palette][0],80);
        return Mix(color,Scale(icy,(color>>24)+1),cool);
    }

    // Scan-convert two continuously textured triangles per section. Half-open
    // edges keep curved UV strips connected without overpainting their seams.
    struct Material
    {
        public uint* Tex;
        public int W,H;
        public uint Alpha,Cool,Light,Tint,Behind;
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
                    if(mat.Behind!=0)weight=(weight*(65536-coverage[pos]*mat.Behind))>>16;
                    dst[pos]=Over(dst[pos],Scale(c0,weight));
                }
                continue;
            }
            int px=(int)(u*65536),py=(int)(v*65536);
            int stepX=(int)(ux*65536),stepY=(int)(vx*65536);
            int maxX=(w-1)<<16,maxY=(h-1)<<16;
            for(int x=left;x<right;x++,pos++,px+=stepX,py+=stepY)
            {
                if((uint)px>=maxX || (uint)py>=maxY)continue;
                int i=px>>16,j=py>>16;
                uint* tex=mat.Tex+j*w+i;
                uint frac=(uint)(px>>8)&255;
                uint color=Mix(Mix(tex[0],tex[1],frac),Mix(tex[w],tex[w+1],frac),(uint)(py>>8)&255);
                if(color==0) continue;
                if(mat.Cool!=0) color=Illuminate(color,j,h,mat.Cool);
                if(mat.Light!=0)
                {
                    uint impact=j<=3?mat.Light:mat.Light>>2;
                    color=Mix(color,Scale(mat.Tint,(color>>24)+1),impact);
                }
                uint opacity=mat.Alpha;
                if(mat.Behind!=0)opacity=(opacity*(65536-coverage[pos]*mat.Behind))>>16;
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
        double depth=Depth(f.Lane,q);
        Body body=BodyAt(f.Lane,q);
        double perspective=1+depth*.21*lift;
        double halfHeight=k.H*.5*(1.0-.53*stretch)*perspective;
        if(q<-.018)
        {
            double a=f.Join/(4.30-f.Join);
            double rise=Ease((q+a)/(a-.018));
            double rock=Math.Sin(Math.PI*rise);
            double pitch=(.54+.62*body.z)*rock,yaw=(f.Bend*.005+body.z*.70)*rock;
            double w=baseW*(1+.14*rock)*perspective;
            // The skirt and the face pivot together, including the first few
            // frames when a key is still in front of its socket.
            double yawDeck=deckBank*(1-rise);
            Tile(dst,k,p,w,k.H*Lerp(deckPitch,1,rise)*(1+.12*rock)*perspective,yaw+yawDeck,pitch,power,.36*rock,
                 (uint)(228*Obscured(body,depth)*Ease((rise-.54)/.46)));
            return;
        }
        bool compact=flights.Count>36 && lens>=.99;
        double crowd=Ease((flights.Count-30)*.015);
        halfHeight*=1-.53*crowd*stretch;
        double shear=Ease((q-.013)/(.19+body.z*.13));
        int pieces=lens==0?1:compact?6:10;
        double dx=0,dy=0;
        if(lens<1)
        {
            XY a=Image(f.Lane,0,0),b=Image(f.Lane,.012,0);
            double angle=Math.Atan2(b.Y-a.Y,b.X-a.X)*tilt;
            dx=baseW*perspective*Math.Cos(angle);dy=baseW*perspective*Math.Sin(angle);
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
                 Cool=(uint)(134*Math.Max(tilt,lens)),Behind=(uint)(228*Obscured(body,depth))};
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
        // Only the last exterior caustic remains. Use a direction from the
        // escaping branch and let its redshift take it below visibility.
        double pulse=Ease((q-.75)/.14)*Ease((1-q)/.115);
        if(pulse<=0)return;
        XY knot=Image(f.Lane,q,0);
        double x=knot.X-Cx,y=knot.Y-Cy;
        if(x*x+y*y<ViewRadius*ViewRadius){
            knot=Image(f.Lane,q,2);x=knot.X-Cx;y=knot.Y-Cy;
        }
        double norm=Math.Max(.001,Math.Sqrt(x*x+y*y));
        double d=ViewRadius+1.4+2.5*(1-q);
        double px=Cx+x*d/norm,py=Cy+y*d/norm;
        Glow(dst,px,py,6.4,.27*pulse,0xffff653a);
        Glow(dst,px,py,2.3,.83*pulse,0xffffdeb1);
    }
    void Advance(uint* dst,ref Flight f,double t)
    {
        double q=(t-f.Join)/(4.30-f.Join);
        XY center=q<0?Lift(ref f,t):Contract(Image(f.Lane,q,0),f.Drop);
        double lift=Ease((t-.18)/.5);
        double depth=Depth(f.Lane,q);
        Body body=BodyAt(f.Lane,q);
        double back=Ease((.1-depth)/.96);
        double redshift=Math.Sqrt(Math.Max(0,1-1/body.r));
        double power=Ease((1-q)/.105)*Math.Min(1,.12+1.13*redshift);
        // Start at the local tangent with a cap-sized footprint. Tidal shear
        // and foreshortening vary with actual elevation and orbital velocity.
        double spread=.8+.34*back+.67*Math.Abs(body.z)+.13*Math.Abs(body.x);
        // A foreshortened tangent can be almost stationary on screen. Match
        // the projected extent of the incoming cap before stretching its UVs.
        double span=.175*spread+.056*Ease((q-.52)/.37);
        if(q<.41){
            double t0=Math.Max(0,q);
            XY a=Image(f.Lane,t0-.024,0),b=Image(f.Lane,t0+.024,0);
            double vx=b.X-a.X,vy=b.Y-a.Y;
            double local=Math.Sqrt(vx*vx+vy*vy)/.048;
            double length=Math.Min(42,f.Key.W)*(1+.21*depth)*(1+.60*Ease(q/.25));
            span=Lerp(Math.Min(.235,Math.Max(.041,length/Math.Max(1,local))),span,Ease((q-.14)/.27));
        }
        double echo=(.12+.82*back+.37*Ease((q-.51)/.34))*Ease((q-.07)/.15);
        if(t>0 && t<f.Join+.32)
        {
            double eventTime=t/f.Join,head=Math.Min(1,eventTime);
            double tail=Math.Max(0,head-.38+Math.Max(0,eventTime-1));
            double density=flights.Count>44?.24:flights.Count>16?.51:1;
            uint tint=f.Key.Accent?Pearl:Cool;
            if(head>tail)
            {
                XY prev=Lift(ref f,tail*f.Join);
                for(int i=1;i<=14;i++)
                {
                    double u=i/14.0;
                    XY p=Lift(ref f,Lerp(tail,head,u)*f.Join);
                    double alpha=Ease(u)*Ease((1.40-eventTime)*2.6)*density;
                    Filament(dst,prev,p,tint,.61*alpha,.85);
                    if(i%2==0) Glow(dst,p.X,p.Y,6,.24*alpha,tint);
                    prev=p;
                }
            }
            double impact=Ease((eventTime-.80)/.24)*Ease((1.38-eventTime)/.34);
            if(impact>.001)
            {
                Glow(dst,f.JoinX,f.JoinY,17,.48*impact*density,tint);
                Glint(dst,new XY(f.JoinX,f.JoinY),Pearl,7,impact*density);
            }
        }
        // The outer cap is still legible. Inside the disk only its continuous
        // luminous profile follows the two precomputed optical paths.
        double light=Math.Max(Ease((q-.09)/(.126+.086*Math.Abs(body.z))),Ease(f.Drop/.23));
        if(f.Drop>0) power*=1-Ease((f.Drop-.78)/.22);
        if(light<1) KeyFace(dst,ref f,center,q,span,lift,1-light);
        if(light>0)
        {
            if(echo>.04) Arc(dst,ref f,q,span*1.06,echo*.91*light*power,true);
            Arc(dst,ref f,q,span,light*power,false);
        }
        if(q>.77 && f.Drop==0) LastLight(dst,ref f,q);
        if(Test!=null)
        {
            f.Frames++;
            double x=center.X-Cx,y=center.Y-Cy,r=Math.Sqrt(x*x+y*y);
            if(t<.14) f.Stages|=1;
            // Stage evidence follows world radius, not the apparent position
            // of a lensed point in a foreshortened view.
            if(q>=0 && q<.20 && body.r>6 && light<.5) f.Stages|=2;
            if(q>.18 && span>.1 && r>ViewRadius && power>.1) f.Stages|=4; // exterior tidal image
            if(light>.95 && echo>.1 && power>.3) f.Stages|=8;
            if(body.r<3 && body.r>1.45 && q>.55 && power>.3) f.Stages|=16;
            if(q>.90 && body.r>1 && body.r<1.85 && power<.75 && power>.003) f.Stages|=32;
        }
    }
}


