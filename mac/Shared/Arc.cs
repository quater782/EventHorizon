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
                // Match the resident disk knots. Measure backwards from the
                // luminous front, with a long falloff and a soft nose.
                double trail=Clamp01(t/.853);
                double tail=trail*trail*Ease((1-t)/.147);
                double thin=.038+.118*trail;
                for(int y=0;y<RibbonH;y++){
                    double s=2.0*y/(RibbonH-1)-1;
                    double spine=Bell(s/(.041+.036*trail));
                    double gas=Bell(s/thin);
                    double veil=Bell(s/(.23+.16*trail));
                    double a=tail*(1.13*gas+.58*veil+.34*spine)+.22*trail*Ease((1-t)/.22)*gas;
                    double heat=spine*(.33+.62*tail)+.16*gas;
                    uint c=Mix(edge,vapour,(uint)(206*(1-trail)));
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

    // Order the crossing along the trail. The emitting material keeps
    // drawing on both sides until the opaque shadow removes it. Each
    // trailing sample has its own lag, radius and projected winding.
    static double CapturePhase(double q,double drop)
    {
        return Math.Max(q,.70+.30*drop);
    }
    XY Swallow(XY p,double phase,double u)
    {
        if(phase<=.855)return p;
        double x=p.X-Cx,y=p.Y-Cy,d=Math.Max(.01,Math.Sqrt(x*x+y*y));
        double wind=Ease((phase-.855)/.084);
        double lag=1-u;
        double turn=wind*lag*(.16+.56*lag)*si/Math.Sqrt(.052+si*si);
        double co=Math.Cos(turn),sn=Math.Sin(turn);
        double remaining=(1-phase)/.066;
        double delta=remaining-u;
        double edge=21*delta/Math.Sqrt(1+1.36*delta*delta)-1.1;
        double r=Lerp(d,ViewRadius+edge,wind);
        return new XY(Cx+(x*co-y*sn)*r/d,Cy+(y*co+x*sn)*r/d);
    }

    // points run from trailing to leading end. No radial sprite is painted
    // at the centre. Derive width and orientation from neighbouring rays.
    void Stream(uint* dst,XY* points,int n,double width,double power,int style,double red,double behind,double phase=0)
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
        if(phase>.855)
            for(int i=0;i<=n;i++)points[i]=Swallow(points[i],phase,(double)i/n);
        double* span=stackalloc double[65];
        span[0]=0;
        for(int i=1;i<=n;i++){
            double x=points[i].X-points[i-1].X,y=points[i].Y-points[i-1].Y;
            span[i]=span[i-1]+Math.Sqrt(x*x+y*y);
        }
        double total=span[n];
        if(total<.65)return;
        // As the lead passes behind the limb, the remaining exposed
        // section carries the streak to the crossing. Do not fade a quad.
        double remaining=Clamp01((1-phase)/.066);
        double squeeze=Ease((phase-.919)/.033);
        width*=(.40+.60*LightScale)*(1-.34*squeeze*(1-remaining));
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
                double visible=Math.Min(.85,.85*i/(n*Math.Max(.07,remaining)));
                double texU=Lerp(u,visible,squeeze);
                double w=width*(.60+.40*texU);
                // Pinch the strip where a line of sight reverses direction.
                double k=w/Math.Max(.001,Math.Max(.89*(span[r]-span[l]),norm));
                double x=ty*k,y=-tx*k;
                Vertex va=new Vertex(p.X+x,p.Y+y,texU*(RibbonW-1.001),0);
                Vertex vb=new Vertex(p.X-x,p.Y-y,texU*(RibbonW-1.001),RibbonH-1.001);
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
        // Recover the actual recent arc length from the same delayed
        // phase samples as the orbit. Faster parts unspool a longer tail.
        double now=TimeAt(q);
        double swept=c-AtLength(lane,layer,SampleAt(Math.Max(0,now-.041)));
        double moving=Ease(now/.041);
        length*=Lerp(1,.60+.72*swept/(swept+44),moving);
        double low=c-length*.88;
        // Curve the still arriving end backward along the entry tangent.
        // The pre-entry bank is unrelated to the motion of the gas.
        double limit=AtLength(lane,layer,SampleAt(TimeAt(q)-.109));
        low=Lerp(low,Math.Max(low,limit),Ease((c-birth)/length));
        double high=Math.Min(AtLength(lane,layer,SampleAt(Math.Min(1,TimeAt(q)+.052))),c+length*.12);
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
            points[i]=new XY(p.X+offsetX,p.Y+offsetY);
        }
        double width=(secondary?10.1:17.6)*(1-.18*near-.28*fall)*(1-.34*crowd);
        width*=1+.115*depth+.18*Math.Abs(b.z);
        double behind=secondary?.48:Obscured(b,depth)*.78;
        Stream(dst,points,n,width,power*(1-.19*crowd),f.Accent?1:0,Ease((q-.68)/.28),behind,CapturePhase(q,f.Drop));
    }
}
