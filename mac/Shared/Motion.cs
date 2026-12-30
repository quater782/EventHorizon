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
    // Accumulate apparent lengths for both images. Space the *surface*
    // samples by distance, while the centre still follows the disk clock.
    // This separates the stretch of a key from local foreshortening.
    readonly float[] lengths=new float[TrackCount*321*2];
    int imageStep;
    void MeasureLane(int i)
    {
        int step=imageStep;
        fixed(float* p=transfer)fixed(float* table=lengths)
        for(int layer=0;layer<2;layer++)
        {
            float* dst=table+(2*i+layer)*321;
            float* sample=p+i*321*5+2*layer;
            double length=0;
            dst[0]=0;
            for(int j=step;j<321;j+=step)
            {
                float* a=sample+(j-step)*5;
                float* b=a+step*5;
                double x=b[0]-a[0],y=b[1]-a[1];
                double d=Math.Sqrt(x*x+y*y);
                if(d>11 && a[0]*b[0]+a[1]*b[1]<.97*Math.Sqrt((a[0]*a[0]+a[1]*a[1])*(b[0]*b[0]+b[1]*b[1])))
                    d=Math.Max(d,Math.Abs(Math.Atan2(a[0]*b[1]-a[1]*b[0],a[0]*b[0]+a[1]*b[1]))*
                        .5*(Math.Sqrt(a[0]*a[0]+a[1]*a[1])+Math.Sqrt(b[0]*b[0]+b[1]*b[1])));
                length+=d+.001*step;
                dst[j]=(float)length;
            }
        }
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    double AtLength(int lane,int layer,double q)
    {
        RequireLane(lane);
        int start=(lane/(321*5)*2+(layer>>1))*321;
        double a=Math.Max(0,Math.Min(319.9999,32+256*q));
        int i=(int)a&-imageStep;
        return Lerp(lengths[start+i],lengths[start+i+imageStep],(a-i)/imageStep);
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    double Parameter(int start,double distance,ref int cursor)
    {
        // Vertices of a strip are ordered even if the projected curve
        // folds over itself. Find one interval, then walk in either direction.
        int step=imageStep,a=cursor;
        if(distance<=0)return -.125;
        if(distance>=lengths[start+320])return 1.125;
        if(a<0){
            int b=320;a=0;
            while(b-a>step){
                int m=((a+b)>>1)&-step;
                if(lengths[start+m]<distance)a=m;else b=m;
            }
        }else{
            while(a>0 && lengths[start+a]>=distance)a-=step;
            while(a<320-step && lengths[start+a+step]<distance)a+=step;
        }
        cursor=a;
        double u=(distance-lengths[start+a])/(lengths[start+a+step]-lengths[start+a]);
        return (a+step*u-32)/256;
    }
    static double Cubic(double a,double b,double c,double d,double f)
    {
        return b+.5*f*((c-a)+f*((2*a-5*b+4*c-d)+f*(3*(b-c)+d-a)));
    }
    // At a caustic, a small angular step can subtend a long arc. Both
    // disk tracers and key material must go around the critical circle.
    static XY InterpolateRay(double x,double y,double u,double v,double f)
    {
        double dx=u-x,dy=v-y;
        if(dx*dx+dy*dy<=121 || x*x+y*y<=100 || u*u+v*v<=100)
            return new XY(x+f*dx,y+f*dy);
        double r=Math.Sqrt(x*x+y*y),s=Math.Sqrt(u*u+v*v);
        double angle=f*Math.Atan2(x*v-y*u,x*u+y*v);
        double c=Math.Cos(angle),t=Math.Sin(angle),scale=Lerp(r,s,f)/r;
        return new XY(scale*(x*c-y*t),scale*(y*c+x*t));
    }
    XY Image(int lane,double q,int image)
    {
        RequireLane(lane);
        double a=Math.Max(0,Math.Min(319.99999,32+256*q));
        int step=imageStep,i=(int)a&-step,k=lane+i*5+image,h=5*step,j=k+h;
        double f=(a-i)/step;
        double x=transfer[k],y=transfer[k+1],u=transfer[j],v=transfer[j+1];
        if(f==0) return new XY(Cx+x,Cy+y);
        double dx=u-x,dy=v-y;
        if(dx*dx+dy*dy>121 || i<step || i+step*2>320)
        {
            XY p=InterpolateRay(x,y,u,v,f);
            return new XY(Cx+p.X,Cy+p.Y);
        }
        double bx=transfer[k-h],by=transfer[k-h+1],cx=transfer[j+h],cyy=transfer[j+h+1];
        // Do not inherit the tangent of a different image across alignment.
        if(Math.Abs(bx-x)+Math.Abs(by-y)>16){bx=x-dx;by=y-dy;}
        if(Math.Abs(cx-u)+Math.Abs(cyy-v)>16){cx=u+dx;cyy=v+dy;}
        return new XY(Cx+Cubic(bx,x,u,cx,f),Cy+Cubic(by,y,v,cyy,f));
    }
    double Depth(int lane,double q)
    {
        RequireLane(lane);
        double a=Math.Max(.0001,Math.Min(319.999,32+256*q));
        int i=(int)a&-imageStep,k=lane+i*5+4;
        return transfer[k]+(transfer[k+5*imageStep]-transfer[k])*(a-i)/imageStep;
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
    const int EntryCount=48,TrackCount=EntryCount*2;
    // Angular momentum projected on the line of sight. At zero the cap
    // approaches almost straight at the eye and its apparent path can stall.
    double Transverse(int track)
    {
        Body a=bodies[track*321+32],b=bodies[track*321+96];
        double x=a.y*b.z-a.z*b.y,y=a.z*b.x-a.x*b.z,z=a.x*b.y-a.y*b.x;
        return Math.Abs((sy*x+cy*y)*ci+si*z)/Math.Max(.001,Math.Sqrt(x*x+y*y+z*z));
    }
    int PickLane()
    {
        // Reject coincident entries in screen space, then select the bank
        // at that site. Keep that world line if the observer moves later.
        int site=random.Next(EntryCount);
        XY prev=previousLane>=0?Image(previousLane*321*5,0,0):new XY(-500,-500);
        int stride=random.Next(2)==0?17:31;
        int best=site;
        double score=-1;
        for(int i=0;i<EntryCount;i++,site=(site+stride)%EntryCount)
        {
            int track=site;
            double normal=Transverse(site),other=Transverse(site+EntryCount);
            if((normal>=.34 && other>=.34)?random.Next(2)==0:other>normal){
                track+=EntryCount;normal=other;
            }
            XY p=Image(track*321*5,0,0);
            double x=p.X-prev.X,y=p.Y-prev.Y,dx=p.X-Cx,dy=p.Y-Cy;
            if(x*x+y*y<58*58 || dx*dx+dy*dy<(Radius+10)*(Radius+10)) continue;
            if(normal>score){score=normal;best=track;}
            if(normal>=.26){best=track;break;}
        }
        previousLane=best;
        return best;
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
        // A straight chord can cross the shadow, briefly hiding a key before
        // it has even entered the disk. Approach in polar coordinates, with
        // the exit tangent and speed of the first lensed surface element.
        XY p=Image(f.Lane,0,0),b=Image(f.Lane,.00390625,0);
        double x=f.StartX-Cx,y=f.StartY-Cy,u=p.X-Cx,v=p.Y-Cy;
        double d=Math.Max(.5,Math.Sqrt(u*u+v*v));
        double a=Math.Atan2(y,x),arc=Math.Atan2(x*v-y*u,x*u+y*v);
        if(f.Radius0>0) arc+=Tau*Math.Round((f.ArcAngle-arc)/Tau);
        else f.Reverse=b.X<p.X;
        f.Azimuth0=a;
        f.Radius0=Math.Sqrt(x*x+y*y);
        f.Radius3=d;
        f.JoinX=p.X;f.JoinY=p.Y;
        f.ArcAngle=arc;
        double dur=f.Join*256/(3*(4.30-f.Join))*Rates[Rate]/Rates[2];
        double tx=b.X-p.X,ty=b.Y-p.Y;
        double radial=dur*(u*tx+v*ty)/d,spin=dur*(u*ty-v*tx)/(d*d);
        double limit=.34+.12*Math.Abs(arc);
        f.Azimuth2=arc-Math.Max(-limit,Math.Min(limit,spin));
        f.Radius2=Math.Max(Radius+26,d-Math.Max(-24,Math.Min(32,radial)));
        // Begin by clearing the switch well. Even a low, nearly face-on
        // approach gets some lateral velocity well before circularisation.
        double span=f.Radius0-d;
        double wide=Ease((Math.Abs(arc)-.26)/1.20);
        double pop=Math.Min(f.Rise,Math.Max(20,.62*span+wide*.70*Math.Max(0,d-121)));
        f.Radius1=Math.Max(Radius+38,f.Radius0-pop);
        f.Azimuth1=.15*arc+f.Bend*(.0009+.0009*wide);
    }
    XY Lift(ref Flight f,double t)
    {
        double a=Math.Max(0,Math.Min(1,t/f.Join)),b=1-a;
        double s=3*a*b*b,h=3*a*a*b,e=a*a*a;
        double angle=f.Azimuth0+s*f.Azimuth1+h*f.Azimuth2+e*f.ArcAngle;
        double radius=b*b*b*f.Radius0+s*f.Radius1+h*f.Radius2+e*f.Radius3;
        double u=Math.Cos(angle),v=Math.Sin(angle);
        // Keep the route inside the optical patch without a straight clipped
        // segment along its top edge. Endpoints remain unchanged.
        // The lower half includes the keyboard. Clamping it to the sky
        // pushed the cap ahead of its clock, then made it fall back to entry.
        double bottom=Hidden?CompactHeight-12:Lerp(f.StartY+26,SkyRows+8,Ease(a));
        double cap=(v<0?Cy-20:bottom-Cy)/Math.Max(.01,Math.Abs(v));
        cap=Math.Min(cap,(Cx-20)/Math.Max(.01,Math.Abs(u)));
        if(radius>cap-16){
            double over=radius-cap+16;
            double w=Ease(a/.38)*Ease((1-a)/.24);
            radius-=w*over*over/(16+over);
        }
        return new XY(Cx+radius*u,Cy+radius*v);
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
        public uint* Tex,Hot;
        public uint Red;
        public int W,H;
        public uint Alpha,Cool,Light,Tint,Behind;
        public bool Compact;
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static void Swap(ref Vertex a,ref Vertex b){Vertex c=a;a=b;b=c;}
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static int UpperPixel(double x)
    {
        int k=(int)x;
        return x>k?k+1:k;
    }
    void Triangle(uint* dst,ref Material mat,Vertex a,Vertex b,Vertex c)
    {
        if(a.Y>b.Y) Swap(ref a,ref b);
        if(b.Y>c.Y) Swap(ref b,ref c);
        if(a.Y>b.Y) Swap(ref a,ref b);
        int top=Math.Max(0,UpperPixel(a.Y)),bottom=Math.Min(Height,UpperPixel(c.Y));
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
            int left=UpperPixel(x0),right=UpperPixel(x1);
            if(left>right){int swap=left;left=right;right=swap;}
            if(left<0)left=0;
            if(right>Width)right=Width;
            if(left>=right)continue;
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
                    if(mat.Red!=0)c0=Mix(c0,mat.Hot[ty0*w+tx0],mat.Red);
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
                uint color=Bilinear(tex,w,frac,(uint)(py>>8)&255);
                if(color==0) continue;
                if(mat.Red!=0) color=Mix(color,mat.Hot[j*w+i],mat.Red);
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
    void KeyFace(uint* dst,ref Flight f,XY p,double q,double length,double lift,double power)
    {
        Cap k=f.Key;

        double tilt=Ease((q+.018)/.082);
        double stretch=Ease((q-.009)/.244);
        double lens=Ease((q+.001)/.085);
        double baseW=k.W+(Math.Min(k.W,42)-k.W)*lift;
        double depth=Depth(f.Lane,q);
        Body body=BodyAt(f.Lane,q);
        double perspective=1+depth*.21*lift;
        double halfHeight=k.H*.5*(1.0-.71*stretch)*perspective;
        if(ViewSize<=50)halfHeight*=1+.24*stretch;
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
        halfHeight*=1-.39*crowd*stretch;
        double shear=Ease((q+.005)/(.146+body.z*.038));
        int pieces=lens==0?1:Math.Min(32,Math.Max(9,(int)(length/(compact?5.2:2.9))));
        double sgn=f.Reverse?-1:1;
        double center=AtLength(f.Lane,0,q);
        double dx=0,dy=0;
        if(lens<1)
        {
            XY a=Image(f.Lane,0,0),b=Image(f.Lane,.012,0);
            double angle=Math.Atan2(sgn*(b.Y-a.Y),sgn*(b.X-a.X))*tilt;
            dx=length*Math.Cos(angle);dy=length*Math.Sin(angle);
        }
        // Each part of the printed face has its own apparent sky coordinate.
        // The leading edge falls sooner, so it can be inside while the back
        // of the same key is still tracing the outside of the ring.
        XY* curve=stackalloc XY[36];
        int cursor=-1,baseIndex=f.Lane/(321*5)*642;
        for(int i=0;i<=pieces;i++)
        {
            double s=(double)i/pieces-.5;
            double local=Parameter(baseIndex,center+sgn*s*length,ref cursor);
            XY target=lens>0?Contract(Image(f.Lane,local,0),f.Drop):p;
            curve[i]=new XY((1-lens)*(p.X+dx*s)+lens*target.X,
                            (1-lens)*(p.Y+dy*s)+lens*target.Y);
        }
        fixed(uint* tex=compact?k.Refracted:k.Pixels)
        {
            var m=new Material {Compact=compact,Tex=tex,W=k.W,H=k.H,Alpha=(uint)(256*power*(1-.075*shear)),
                 Cool=(uint)(48*tilt+48*shear),Behind=(uint)(120*Obscured(body,depth))};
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
                double h=halfHeight*(1+shear*(.28-1.15*s*s))/Math.Max(.1,norm);
                double u=(k.W-1.001)*(x+shear*.133*s*(1-s*s));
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
        double pulse=Ease((q-.865)/.074)*Ease((1-q)/.066);
        if(pulse<=0)return;
        XY knot=Image(f.Lane,q,0);
        double x=knot.X-Cx,y=knot.Y-Cy;
        if(x*x+y*y<ViewRadius*ViewRadius){
            knot=Image(f.Lane,q,2);x=knot.X-Cx;y=knot.Y-Cy;
        }
        double norm=Math.Max(.001,Math.Sqrt(x*x+y*y));
        double d=ViewRadius+1.4+2.5*(1-q);
        double px=Cx+x*d/norm,py=Cy+y*d/norm;
        Glow(dst,px,py,3.3,.21*pulse,0xffff653a);
        Glow(dst,px,py,1.28,.72*pulse,0xffffdeb1);
    }
    static double TidalLength(double footprint,double q,Body body,double back)
    {
        double peak=68+20*Math.Abs(body.z)+13*back+6*Math.Abs(body.x);
        double stretched=Lerp(footprint,peak,Ease((q+.008)/.177));
        return stretched*(1-.39*Ease((q-.78)/.19));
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
        // Tides separate the front and back edge by an apparent distance,
        // even when the centre travels nearly along the observer's ray.
        double footprint=Lerp(f.Key.W,Math.Min(f.Key.W,42),lift)*(1+.21*depth*lift);
        double extent=TidalLength(footprint,q,body,back);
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
                // Bound the angular step on long sweeps. Short strokes
                // need few vertices, and the halo follows the whole curve.
                int steps=8+(int)((head-tail)*(18+22*Math.Abs(f.ArcAngle)));
                for(int i=1;i<=steps;i++)
                {
                    double u=(double)i/steps;
                    XY p=Lift(ref f,Lerp(tail,head,u)*f.Join);
                    double alpha=Ease(u)*Ease((1.40-eventTime)*2.6)*density;
                    Filament(dst,prev,p,tint,.61*alpha,.85);
                    if((i&1)==0) Glow(dst,p.X,p.Y,3.7,.11*alpha,tint);
                    prev=p;
                }
            }
            double impact=Ease((eventTime-.80)/.24)*Ease((1.38-eventTime)/.34);
            if(impact>.001)
            {
                Glow(dst,f.JoinX,f.JoinY,8.5,.31*impact*density,tint);
                Glint(dst,new XY(f.JoinX,f.JoinY),Pearl,3.65,.72*impact*density);
            }
        }
        // The outer cap is still legible. Inside the disk only its continuous
        // luminous profile follows the two precomputed optical paths.
        double light=Math.Max(Ease((q-.161)/(.142+.041*Math.Abs(body.z))),Ease(f.Drop/.23));
        if(f.Drop>0) power*=1-Ease((f.Drop-.78)/.22);
        if(light<1) KeyFace(dst,ref f,center,q,extent,lift,1-light);
        if(light>0)
        {
            // Around conjunction the primary can cross the silhouette.
            // Trace the thin opposite image as it grazes the outside of the
            // photon ring. It is still masked by the same foreground rays.
            double dx=center.X-Cx,dy=center.Y-Cy;
            double near=Ease((ViewRadius+18-Math.Sqrt(dx*dx+dy*dy))/19)*Ease((body.r-2.2)/.9);
            echo=Math.Max(echo,.83*near);
            if(echo>.04) Arc(dst,ref f,q,extent*1.06,echo*.91*light*power,true);
            Arc(dst,ref f,q,extent,light*power,false);
        }
        if(q>.865 && f.Drop==0) LastLight(dst,ref f,q);
        if(Test!=null)
        {
            f.Frames++;
            double x=center.X-Cx,y=center.Y-Cy,r=Math.Sqrt(x*x+y*y);
            if(t<.14) f.Stages|=1;
            // Stage evidence follows world radius, not the apparent position
            // of a lensed point in a foreshortened view.
            if(q>=0 && q<.20 && body.r>6 && light<.5) f.Stages|=2;
            if(q>.18 && extent>24 && r>ViewRadius && power>.1) f.Stages|=4; // exterior tidal image
            if(light>.95 && echo>.1 && power>.3) f.Stages|=8;
            if(body.r<3 && body.r>1.45 && q>.55 && power>.3) f.Stages|=16;
            if(q>.90 && body.r>1 && body.r<1.85 && power<.75 && power>.003) f.Stages|=32;
        }
    }
}


