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
    int PickLane(XY origin)
    {
        // Spread recent strikes across the projected sky. Reject by position,
        // not projected velocity: a velocity threshold at grazing incidence
        // would funnel every cap to one of the two ends of the disk.
        int site=random.Next(EntryCount),stride=random.Next(2)==0?17:31;
        XY prev=previousLane>=0?Image(previousLane*321*5,0,0):new XY(-500,-500);
        int best=site;
        double score=-1;
        for(int i=0;i<EntryCount;i++,site=(site+stride)%EntryCount)
        {
            int track=site+random.Next(2)*EntryCount;
            XY p=Image(track*321*5,0,0);
            double x=p.X-prev.X,y=p.Y-prev.Y,dx=p.X-Cx,dy=p.Y-Cy;
            if(x*x+y*y<58*58 || dx*dx+dy*dy<(Radius+12)*(Radius+12))continue;
            double u=p.X-origin.X,v=p.Y-origin.Y;
            double space=Math.Min(82*82,.85*(u*u+v*v));
            for(int j=flights.Count-1;j>=Math.Max(0,flights.Count-8);j--)
            {
                Flight old=flights[j];
                double ax=p.X-old.JoinX,ay=p.Y-old.JoinY;
                space=Math.Min(space,ax*ax+ay*ay);
            }
            if(space>score){score=space;best=track;}
            if(space>=70*70 || (i>=10 && score>=42*42))break;
        }
        previousLane=best;
        return best;
    }
    // Keep the complete transfer curve. Only the clock changes with disk rate.
    // At rest the azimuth stops and the existing image contracts radially.
    const double StoppedFall=5200;
    double FlightTime(ref Flight f,double age)
    {
        // A resize can re-present an older timestamp. Once a face has
        // melted there is deliberately no key or lift to rewind to.
        age=Math.Max(age,f.LastAge);
        double join=f.Join*1000;
        double dt=age-Math.Max(join,f.LastAge);
        f.LastAge=age;
        if(dt>0)
        {
            if(Rate==0) f.Drop=Math.Min(1,f.Drop+dt/StoppedFall);
            f.Offset+=dt*(Rates[Rate]/Rates[2]-1);
        }
        return age+f.Offset;
    }
    static double PathIndex(ref Flight f,double time)
    {
        double age=(time-f.Join)/Infall;
        return age<=0?age:SampleAt(age);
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
        XY from=Launch(f.Key,f.Start);
        int track=PickLane(from);
        f.Accent=f.Key.Accent;
        f.Lane=track*321*5;
        f.Bend=(random.NextDouble()-.5)*192;
        f.Rise=65+random.NextDouble()*88;
        f.Join=.60+random.NextDouble()*.26;
        // Keep the pose and heating time local to this strike. A burst can
        // heat later arrivals sooner, never turn an old arc back into a key.
        double kick=f.Bend/96;
        f.RollIn=kick*1.31+(kick<0?-.28:.28);
        f.BankIn=(f.Rise-109)*.019;
        double scatter=.5+.5*Math.Sin(track*2.13+f.Bend);
        int recent=0;
        for(int i=flights.Count-1;i>=0 && recent<12 && f.Start-flights[i].Start<1500;i--)recent++;
        f.ShearTime=.42+.16*scatter-.14*Ease(recent/12.0);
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
        else
        {
            // A near-side intercept and a long sweep around the far limb
            // should not have to cover their very different lengths in lockstep.
            double start=Math.Sqrt(x*x+y*y);
            double travel=Math.Sqrt((start-d)*(start-d)+start*d*arc*arc);
            double scale=Rate==1?.0047:Rate==2?.0036:.00245;
            f.Join=Math.Min(MaxLaunch,.58+.41*f.Join+scale*travel);
        }
        f.Azimuth0=a;
        f.Radius0=Math.Sqrt(x*x+y*y);
        f.Radius3=d;
        f.JoinX=p.X;f.JoinY=p.Y;
        f.ArcAngle=arc;
        double dur=f.Join*256*4/(3*Infall)*Rates[Rate]/Rates[2];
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
        // Arc-length timing removes the pause where the last control
        // point folds back. Build once on release, or when re-aiming.
        if(f.Approach==null)f.Approach=new float[LaunchSteps+1];
        XY prev=Curve(ref f,0);
        double length=0;
        for(int i=1;i<=LaunchSteps;i++){
            XY at=Curve(ref f,(double)i/LaunchSteps);
            double ex=at.X-prev.X,ey=at.Y-prev.Y;
            length+=Math.Sqrt(ex*ex+ey*ey)+.005;
            f.Approach[i]=(float)length;
            prev=at;
        }
        f.ArrivalPace=Math.Max(.015,Math.Min(1.52,3*dur*Math.Sqrt(tx*tx+ty*ty)/length));
        double onset=LaunchDistance(ref f,f.ShearTime);
        XY l=ApproachPoint(ref f,onset-1),r=ApproachPoint(ref f,onset+1);
        double delta=Attitude(ref f,f.ShearTime)-Math.Atan2(r.Y-l.Y,r.X-l.X);
        f.Reverse=Math.Cos(delta)<0;
        f.Twist=delta-Math.PI*Math.Round(delta/Math.PI);
    }
    const int LaunchSteps=32;
    double Attitude(ref Flight f,double a)
    {
        return deckBank*(1-Ease(a))+f.RollIn*a*a*(2-a);
    }
    static double LaunchDistance(ref Flight f,double a)
    {
        double s=a+a*(1-a)*(.04*(1-a)+(1-f.ArrivalPace)*a);
        return s*f.Approach[LaunchSteps];
    }
    XY Lift(ref Flight f,double t)
    {
        return ApproachPoint(ref f,LaunchDistance(ref f,Clamp01(t/f.Join)));
    }
    XY ApproachPoint(ref Flight f,double d)
    {
        float[] table=f.Approach;
        d=Math.Max(0,Math.Min(table[LaunchSteps],d));
        int lo=0,hi=LaunchSteps;
        while(hi-lo>1){
            int m=(lo+hi)>>1;
            if(table[m]<d)lo=m;else hi=m;
        }
        return Curve(ref f,(lo+(d-table[lo])/(table[hi]-table[lo]))/LaunchSteps);
    }
    XY Curve(ref Flight f,double a)
    {
        double b=1-a;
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
                // Give hot material chroma over near-white gas, but screen
                // the transparent edges so they never leave a dark outline.
                uint bg=dst[pos];
                if(mat.Hot==null)dst[pos]=Over(bg,color);
                else{
                    uint radiance=Emit(bg,color);
                    uint tinted=Mix(radiance,Over(bg,color),Math.Min(226u,(color>>24)*2));
                    // Preserve the strongest emission channel even where the
                    // counter-image crosses a filament of the opposite hue.
                    uint channel=(radiance&255)>(radiance>>16&255)?255u:0xff0000u;
                    dst[pos]=(tinted&~channel)|(radiance&channel);
                }
            }
        }
    }
    void KeyFace(uint* dst,ref Flight f,XY p,double a,double heat,double power)
    {
        Cap k=f.Key;
        double rise=Ease(a),rock=Math.Sin(Math.PI*a);
        double depth=Depth(f.Lane,0);
        Body body=BodyAt(f.Lane,0);
        double scale=(1+.11*rock)*(1+.21*depth*rise);
        double w=Lerp(k.W,Math.Min(k.W,42),rise)*scale;
        double h0=k.H*Lerp(deckPitch,1,rise)*scale;
        double pitch=f.BankIn*rise+(.32+.42*body.z)*rock;
        uint behind=(uint)(150*Obscured(body,depth)*Ease((rise-.54)/.46));
        if(heat<=0)
        {
            Tile(dst,k,p,w,h0,Attitude(ref f,a),pitch,power,.36*rock,behind);
            return;
        }

        // The surface stretches on the actual incoming path. The rigid
        // face melts before contact, so it never snaps into the azimuth
        // of a nearly stationary or foreshortened ring tangent.
        double shear=Ease(heat/.61),tilt=Ease(heat/.58),lens=Ease(heat/.38);
        double stretch=Ease(heat/.53);
        double halfHeight=h0*.5*Math.Cos(pitch)*(1-(ViewSize<=50?.72:.79)*stretch);
        double length=Lerp(w,65+19*Math.Abs(body.z)+7*Math.Abs(body.x),stretch);
        double center=LaunchDistance(ref f,a);
        double total=f.Approach[LaunchSteps];
        length=Math.Min(length,total*.97);
        double offset=Math.Max(.5*length,Math.Min(total-.5*length,center));
        double sign=f.Reverse?-1:1;
        double drift=f.Twist*(1-tilt)+f.RollIn*.19*Math.Sin(tilt*Math.PI);
        double co=Math.Cos(drift),sn=Math.Sin(drift);
        double dx=0,dy=0;
        if(lens<1){
            XY l=ApproachPoint(ref f,center-1),r=ApproachPoint(ref f,center+1);
            double tx=r.X-l.X,ty=r.Y-l.Y;
            double factor=sign*length/Math.Max(.0001,Math.Sqrt(tx*tx+ty*ty));
            dx=factor*tx;dy=factor*ty;
        }
        // Trail behind the leading edge once it nears the disk. Never
        // wrap a still-readable glyph around a reversal of the orbit.
        int pieces=Math.Max(7,Math.Min(32,(int)(length/2.7)));
        XY* curve=stackalloc XY[33];
        for(int i=0;i<=pieces;i++)
        {
            double s=(double)i/pieces-.5;
            XY target=ApproachPoint(ref f,offset+sign*s*length);
            double x=Lerp(dx*s,target.X-p.X,lens),y=Lerp(dy*s,target.Y-p.Y,lens);
            curve[i]=new XY(p.X+co*x-sn*y,p.Y+sn*x+co*y);
        }
        fixed(uint* tex=k.Pixels)
        {
            var m=new Material {Tex=tex,W=k.W,H=k.H,Alpha=(uint)(256*power),
                 Cool=(uint)(38*rock+135*shear),Behind=behind,
                 Light=(uint)(214*shear),Tint=f.Accent?Warm:Pearl};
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
    void ApproachLight(uint* dst,ref Flight f,XY center,double a,double light)
    {
        // Melt the extended face into a strand on the incoming curve. Hand
        // it to the orbit before contact, while both share the leading ray.
        double travelled=LaunchDistance(ref f,a);
        double remaining=f.Approach[LaunchSteps]-travelled;
        double transfer=Ease((1-a)/.205);
        double density=Ease((flights.Count-6)/34.0);
        double length=Math.Min(travelled,(52+36*light)*(1-.32*density));
        double head=Math.Min(remaining,length*.20);
        if(transfer>.002 && length>1){
            int n=flights.Count>64?12:24;
            XY* points=stackalloc XY[25];
            for(int i=0;i<=n;i++)
                points[i]=ApproachPoint(ref f,travelled+head-length*(1.0-(double)i/n));
            double gas=Ease((a-.13)/.54)*(.20+.80*light);
            Stream(dst,points,n,(9+9*light)*(1-.33*density),transfer*gas,f.Accent?1:0,0,0);
        }
        if(transfer<.999)
            Arc(dst,ref f,0,light*(1-transfer),false,center.X-f.JoinX,center.Y-f.JoinY);
    }
    // Hundreds of live paths can coexist on the slow dial. Older faint
    // strands retain the projected tangent with just a few cross sections.
    void FaintArc(uint* dst,ref Flight f,double q,double power,bool secondary)
    {
        if(power<.016)return;
        int layer=secondary?2:0;
        double distance=AtLength(f.Lane,layer,q);
        int start=(f.Lane/1605*2+(layer>>1))*321,cursor=-1;
        double extent=secondary?8:12;
        XY a=Image(f.Lane,Parameter(start,distance-extent,ref cursor),layer);
        XY b=Image(f.Lane,q,layer);
        if(f.Drop>0){a=Contract(a,f.Drop);b=Contract(b,f.Drop);}
        double rim=secondary?1:Ease((q-.89)/.06);
        double h=2.4;
        double phase=CapturePhase(q,f.Drop);
        a=Rim(a,rim,h);b=Rim(b,rim,h);
        if(phase>.855){
            a=Swallow(a,phase,0);
            b=Swallow(b,phase,1);
        }
        double dx=b.X-a.X,dy=b.Y-a.Y;
        double length=Math.Sqrt(dx*dx+dy*dy);
        if(length<.4)return;
        uint color=Mix(Tracer,0xfffff6d8,99);
        double r=(secondary?1.24:1.58)*(.67+.33*LightScale);
        int count=Math.Max(2,(int)Math.Ceiling(.85*length));
        double flux=power*length/count;
        for(int i=0;i<count;i++){
            double u=(i+.5)/count;
            Glow(dst,a.X+dx*u,a.Y+dy*u,r,flux*u*(1-u*u),color,true);
        }
    }
    void Advance(uint* dst,ref Flight f,double t)
    {
        double q=PathIndex(ref f,t);
        XY center=q<0?Lift(ref f,t):Contract(Image(f.Lane,q,0),f.Drop);
        double heat=1,light=1,power=1,echo=0;
        Body body=BodyAt(f.Lane,Math.Max(0,q));
        if(q<0)
        {
            double a=Clamp01(t/f.Join);
            heat=Clamp01((a-f.ShearTime)/(1-f.ShearTime));
            light=Ease((heat-.37)/.57);
            if(t>0)ApproachLight(dst,ref f,center,a,light);
            if(light<1)KeyFace(dst,ref f,center,a,heat,1-light);
        }
        else
        {
            double depth=Depth(f.Lane,q);
            double redshift=Math.Sqrt(Math.Max(0,1-1/body.r));
            power=Math.Min(1,.86+.20*redshift);
            double back=Ease((.1-depth)/.96);
            double dx=center.X-Cx,dy=center.Y-Cy;
            double near=Ease((ViewRadius+18-Math.Sqrt(dx*dx+dy*dy))/19)*Ease((body.r-2.2)/.9);
            echo=Math.Max(near,(.08+.44*back+.32*Ease((q-.55)/.34))*Ease((q-.025)/.18));
            f.Peak=Math.Max(f.Peak,flights.Count);
            double crowded=Ease((f.Peak-12)/54.0);
            double seconds=Math.Max(0,f.LastAge*.001-f.Join);
            // Under exceptionally dense input, spend the fine mesh
            // budget on the latest keys. The projected orbit never skips.
            double pressure=Ease((f.Peak-64)/116.0);
            double old=crowded*Ease((seconds-Lerp(1.25,.18,pressure))/Lerp(3.1,.67,pressure));
            double detail=power*(1-old);
            if(detail>.009){
                Arc(dst,ref f,q,detail*echo*(.60+.45*near),true);
                Arc(dst,ref f,q,detail,false);
            }
            if(old>.001){
                double glow=power*old*(.17+.39*Math.Min(1,64.0/f.Peak));
                FaintArc(dst,ref f,q,glow*echo*.68,true);
                FaintArc(dst,ref f,q,glow,false);
            }
        }
        if(Test!=null)
        {
            f.Frames++;
            double x=center.X-Cx,y=center.Y-Cy,r=Math.Sqrt(x*x+y*y);
            if(t<.14) f.Stages|=1;
            // Stage evidence follows world radius, not the apparent position
            // of a lensed point in a foreshortened view.
            if(q>=0 && q<.20 && body.r>4.5 && light>.95) f.Stages|=2;
            if(heat>.30 && heat<.84 && r>ViewRadius && light<.88) f.Stages|=4; // exterior tidal image
            if(light>.95 && echo>.1 && power>.3) f.Stages|=8;
            if(body.r<3 && body.r>1.45 && q>.55 && power>.3) f.Stages|=16;
            if(q>.961 && body.r>1 && body.r<1.85 && power>.8) f.Stages|=32;
        }
    }
}


