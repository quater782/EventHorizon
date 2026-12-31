using System;

// Material is stretched along both projected images. Texture coordinates
// follow the strip, so the hot part bends just like the thinner outer wisps.
internal sealed unsafe partial class Scene
{
    const int RibbonW=160,RibbonH=80;
    readonly uint[][] emission=new uint[4][];
    int arcPalette=-1;
    double LightScale {get{return .46+54.0/Math.Max(20,ViewSize);}}
    uint Tracer {get{return Palette==1?0xffff963aU:Palette==3?0xffffaa55U:0xff1ac9ffU;}}
    static double Bell(double x){return Math.Exp(-x*x);}
    void PrepareEmission()
    {
        if(arcPalette==Palette)return;
        arcPalette=Palette;
        for(int style=0;style<4;style++){
            bool hot=(style&2)!=0;
            uint edge=hot?0xffff9d4bu:Tracer;
            uint core=hot?0xffffc378u:Mix(edge,0xffffffff,151);
            uint vapour=hot?0xffff8428u:Mix((style&1)!=0?Warm:Cool,edge,97);
            uint[] tex=emission[style]??(emission[style]=new uint[RibbonW*RibbonH]);
            for(int x=0;x<RibbonW;x++){
                double t=x/(RibbonW-1.0);
                double body=Ease(t/.64)*Ease((1-t)/.36);
                double tip=Bell((t-.762)/.164);
                double tail=Ease(t/.54)*Ease((1-t)/.174);
                double thin=.053+.095*body+.039*tip;
                // Different transverse velocities leave two fine, diverging
                // filaments behind a continuous, tapered leading edge.
                double split=(1-t)*(.49+.14*Math.Sin(7*t));
                double mid=.057*Math.Sin(t*7)*body;
                for(int y=0;y<RibbonH;y++){
                    double s=2.0*y/(RibbonH-1)-1-mid;
                    double spine=Bell(s/(.051+.039*tip));
                    double gas=Bell(s/thin);
                    double outer=Bell((s-split)/(.041+.030*body));
                    double inner=Bell((s+split*.76)/.056);
                    double edgeLight=(.61*outer+.40*inner)*body;
                    double veil=Bell(s/.42);
                    double a=tail*(.86*gas+.44*Bell(s/(thin*1.73))+.24*veil+.21*spine)+edgeLight;
                    double heat=spine*(.42+.59*tip)+tip*gas*.28;
                    uint c=Mix(edge,vapour,(uint)(230*Clamp01(edgeLight+.69*(1-t)*(1-gas))));
                    c=Mix(c,core,(uint)(256*Clamp01(heat)));
                    tex[y*RibbonW+x]=Scale(c,(uint)(256*Clamp01(a)));
                }
            }
        }
    }

    // In the final plunge the last visible rays crowd onto the critical
    // curve. Collapse the entire strand to the rim, not just its centroid.
    XY Rim(XY p,double amount,double height)
    {
        if(amount<=0)return p;
        double dx=p.X-Cx,dy=p.Y-Cy,d=Math.Sqrt(dx*dx+dy*dy);
        double t=d-ViewRadius-height;
        double r=d+amount*.5*(Math.Sqrt(t*t+64)-t);
        double k=r/Math.Max(.00001,d);
        return new XY(Cx+dx*k,Cy+dy*k);
    }

    XY Swallow(XY p,double q,double u)
    {
        // The leading end slips behind the shadow first. Outer fibres
        // follow it on successive frames instead of blinking out together.
        if(q<.865)return p;
        double wind=Ease((q-.903+.038*u)/.088);
        double crossing=Ease((q-.968+.029*u)/.039);
        double x=p.X-Cx,y=p.Y-Cy;
        double r=ViewRadius+4+4*(1-u)-12*crossing;
        double k=Lerp(1,r/Math.Max(.01,Math.Sqrt(x*x+y*y)),wind);
        return new XY(Cx+x*k,Cy+y*k);
    }

    // points run from trailing to leading end. No radial sprite is painted
    // at the centre. Derive width and orientation from neighbouring rays.
    void Stream(uint* dst,XY* points,int n,double width,double power,int style,double red,double behind)
    {
        if(power<.009 || n<2)return;
        // A projected caustic can turn inside the width of one strip.
        // Smooth the centreline over a small footprint, never the frame.
        if(n>5){
            int passes=n>18?3:1;
            for(int pass=0;pass<passes;pass++){
                XY prev=points[0];
                for(int i=1;i<n;i++){
                    XY p=points[i],next=points[i+1];
                    points[i]=new XY(p.X+.25*(prev.X+next.X-2*p.X),p.Y+.25*(prev.Y+next.Y-2*p.Y));
                    prev=p;
                }
            }
        }
        double* span=stackalloc double[65];
        span[0]=0;
        for(int i=1;i<=n;i++){
            double x=points[i].X-points[i-1].X,y=points[i].Y-points[i-1].Y;
            span[i]=span[i-1]+Math.Sqrt(x*x+y*y);
        }
        double total=span[n];
        if(total<.65)return;
        width*=.40+.60*LightScale;
        width=Math.Min(width,3.1+.37*total);
        fixed(uint* tex=emission[style])fixed(uint* hot=emission[style|2]){
            var m=new Material{Tex=tex,Hot=hot,Red=(uint)(236*Clamp01(red)),W=RibbonW,H=RibbonH,
                Behind=(uint)(122*behind),Alpha=(uint)(256*Clamp01(power))};
            Vertex pa=new Vertex(),pb=new Vertex();
            for(int i=0;i<=n;i++){
                int l=i==0?0:i-1,r=i==n?n:i+1;
                XY a=points[l],b=points[r],p=points[i];
                double tx=b.X-a.X,ty=b.Y-a.Y;
                double norm=Math.Sqrt(tx*tx+ty*ty);
                double u=span[i]/total;
                double w=width*(1.08-.25*u)*(.58+.42*Ease((1-u)/.24));
                // Pinch the strip where a line of sight reverses direction.
                double k=w/Math.Max(.001,Math.Max(.89*(span[r]-span[l]),norm));
                double x=ty*k,y=-tx*k;
                Vertex va=new Vertex(p.X+x,p.Y+y,u*(RibbonW-1.001),0);
                Vertex vb=new Vertex(p.X-x,p.Y-y,u*(RibbonW-1.001),RibbonH-1.001);
                if(i!=0){
                    Triangle(dst,ref m,pa,pb,va);
                    Triangle(dst,ref m,pb,vb,va);
                }
                pa=va;pb=vb;
            }
        }
    }
    void Arc(uint* dst,ref Flight f,double q,double power,bool secondary,double offsetX=0,double offsetY=0)
    {
        if(power<.014)return;
        int lane=f.Lane,layer=secondary?2:0;
        double c=AtLength(lane,layer,q);
        double depth=Depth(lane,q);
        Body b=BodyAt(lane,q);
        double near=Ease((6.6-b.r)/3.6),fall=Ease((q-.85)/.134);
        double crowd=Ease((f.Peak-4)/30.0);
        double length=(74+38*near+47*fall+21*Math.Abs(b.z))*(1-.46*crowd);
        if(secondary) length*=.77;
        // Use a finite window of orbital phase. Stretch more as material
        // falls inward, with independent foreshortening on either branch.
        double birth=AtLength(lane,layer,0);
        double low=c-length*.78;
        // Curve the still arriving end backward along the entry tangent.
        // The pre-entry bank is unrelated to the motion of the gas.
        double limit=AtLength(lane,layer,SampleAt(TimeAt(q)-.109));
        low=Lerp(low,Math.Max(low,limit),Ease((c-birth)/length));
        double high=Math.Min(AtLength(lane,layer,SampleAt(Math.Min(1,TimeAt(q)+.052))),c+length*.22);
        if(high-low<.65)return;
        int n=Math.Max(7,Math.Min(60,(int)Math.Ceiling((high-low)/(2.05+1.09*crowd))));
        XY* points=stackalloc XY[61];
        int cursor=-1,start=(lane/(321*5)*2+(layer>>1))*321;
        double rim=secondary?1:Ease((q-.87)/.073);
        double height=(secondary?3.4:4.8)*(.80+.20*LightScale);
        double x=0,y=0,d=0,radial=0,omega=0;
        if(low<birth){
            XY origin=Image(lane,0,layer),next=Image(lane,.0078125,layer);
            x=origin.X-Cx;y=origin.Y-Cy;d=Math.Max(1,Math.Sqrt(x*x+y*y));
            double u=next.X-origin.X,v=next.Y-origin.Y;
            double k=1/(d*Math.Max(.0001,Math.Sqrt(u*u+v*v)));
            radial=(x*u+y*v)*k;
            omega=(x*v-y*u)*k/d;
        }
        for(int i=0;i<=n;i++){
            double u=(double)i/n;
            double along=Lerp(low,high,u);
            XY p;
            if(along<birth){
                double z=along-birth,a=omega*z,co=Math.Cos(a),sn=Math.Sin(a);
                double r=1+z*radial/(1-.014*z)/d;
                p=new XY(Cx+r*(co*x-sn*y),Cy+r*(sn*x+co*y));
            }else p=Image(lane,Parameter(start,along,ref cursor),layer);
            if(f.Drop>0)p=Contract(p,f.Drop);
            p=Rim(p,rim,height);
            p=Swallow(p,q,u);
            points[i]=new XY(p.X+offsetX,p.Y+offsetY);
        }
        double width=(secondary?10.1:17.6)*(1-.18*near-.28*fall)*(1-.34*crowd);
        width*=1+.115*depth+.18*Math.Abs(b.z);
        double behind=secondary?.48:Obscured(b,depth)*.78;
        Stream(dst,points,n,width,power*(1-.19*crowd),f.Accent?1:0,Ease((q-.68)/.28),behind);
    }
}
