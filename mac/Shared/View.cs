using System;

// A unit quaternion carries the view through both poles. Euler angles are
// only used at the renderer and preferences boundaries, never interpolated.
internal sealed unsafe partial class Scene
{
    const double Rad=Math.PI/180;
    struct Pose
    {
        double x,y,z,w;
        Pose(double x,double y,double z,double w)
        {
            double d=1/Math.Sqrt(x*x+y*y+z*z+w*w);
            this.x=x*d; this.y=y*d; this.z=z*d; this.w=w*d;
        }
        internal static Pose Spin(double ax,double ay,double az)
        {
            double a=Math.Sqrt(ax*ax+ay*ay+az*az);
            double r=a*Rad*.5, s=a>0?Math.Sin(r)/a:0;
            return new Pose(ax*s,ay*s,az*s,Math.Cos(r));
        }
        public static Pose operator *(Pose a,Pose b)
        {
            return new Pose(a.w*b.x+a.x*b.w+a.y*b.z-a.z*b.y,
                a.w*b.y-a.x*b.z+a.y*b.w+a.z*b.x,
                a.w*b.z+a.x*b.y-a.y*b.x+a.z*b.w,
                a.w*b.w-a.x*b.x-a.y*b.y-a.z*b.z);
        }
        internal static Pose Angles(double pitch,double roll,double bearing)
        {
            return Spin(0,0,roll)*Spin(90-pitch,0,0)*Spin(0,0,bearing);
        }
        internal void Read(out double pitch,out double roll,out double bearing)
        {
            double a=2*(x*z+y*w),b=2*(x*w-y*z);
            double c=Math.Sqrt(a*a+b*b);
            pitch=Math.Atan2(1-2*(x*x+y*y),c)/Rad;
            if(c<1e-9){
                roll=Math.Atan2(2*(x*y+z*w),1-2*(y*y+z*z))/Rad;
                bearing=0;
            }else{
                roll=Math.Atan2(a,b)/Rad;
                bearing=Math.Atan2(2*(x*z-y*w),2*(y*z+x*w))/Rad;
            }
        }
        internal static double Angle(Pose a,Pose b)
        {
            return Math.Acos(Math.Min(1,Math.Abs(a.w*b.w+a.x*b.x+a.y*b.y+a.z*b.z)));
        }
        internal static Pose Between(Pose a,Pose b,double t)
        {
            double dot=a.w*b.w+a.x*b.x+a.y*b.y+a.z*b.z;
            double arc=Math.Acos(Math.Min(1,Math.Abs(dot)));
            double s=arc<1e-5?1-t:Math.Sin((1-t)*arc)/Math.Sin(arc);
            double r=arc<1e-5?t:Math.Sin(t*arc)/Math.Sin(arc);
            if(dot<0)r=-r;
            return new Pose(a.x*s+b.x*r,a.y*s+b.y*r,a.z*s+b.z*r,a.w*s+b.w*r);
        }
    }

    Pose fromPose,targetPose;
    double changeStart,changeLength;
    bool transitionView,grip,newPose;
    internal double TargetPitch,TargetRoll,TargetBearing;
    internal bool ViewBusy {get{return transitionView || newPose || Refining;}}
    internal bool Core(int x,int y)
    {
        int dx=x-Cx,dy=y-Cy;
        return dx*dx+dy*dy<=(Radius+5)*(Radius+5);
    }
    internal void Camera(double pitch,double roll,int palette,bool draft=false,double bearing=0)
    {
        transitionView=grip=newPose=false;
        TargetPitch=pitch; TargetRoll=roll; TargetBearing=bearing;
        Orient(pitch,roll,palette,draft,bearing);
    }
    internal void Preset(double pitch,double roll)
    {
        fromPose=Pose.Angles(Pitch,Roll,Bearing);
        targetPose=Pose.Angles(pitch,roll,0);
        TargetPitch=pitch;TargetRoll=roll;TargetBearing=0;
        grip=newPose=false;
        double arc=Pose.Angle(fromPose,targetPose);
        transitionView=arc>1e-6;
        if(!transitionView){FinishOrbit();return;}
        changeStart=double.NaN;
        changeLength=260+arc*232;
    }
    internal void Recolor(int palette)
    {
        Orient(Pitch,Roll,palette,Draft,Bearing);
        if(!transitionView && !grip)FinishOrbit();
    }
    internal void GrabView()
    {
        // Start exactly at the currently displayed pose, even mid-preset.
        transitionView=false;
        TargetPitch=Pitch; TargetRoll=Roll; TargetBearing=Bearing;
        targetPose=Pose.Angles(Pitch,Roll,Bearing);
        grip=true;
    }
    internal void MoveView(double dx,double dy,bool rollDrag)
    {
        if(!grip || dx==0 && dy==0)return;
        // Screen-space motion. Sensitivity stays usable at 20-40% size.
        // The outer disk gives a dedicated roll/elevation grip.
        if(rollDrag) {
            TargetPitch=Wrap(TargetPitch-.42*dy);
            TargetRoll=Wrap(TargetRoll+.56*dx);
            targetPose=Pose.Angles(TargetPitch,TargetRoll,TargetBearing);
        }else{
            targetPose=Pose.Spin(-dy*.49,dx*.49,0)*targetPose;
            targetPose.Read(out TargetPitch,out TargetRoll,out TargetBearing);
        }
        newPose=true;
    }
    internal void DropView()
    {
        grip=false;
        if(!newPose && !transitionView)FinishOrbit();
    }
    static double Wrap(double x){return ((x%360+540)%360)-180;}
    void UpdateView(double now)
    {
        if(transitionView){
            if(double.IsNaN(changeStart))changeStart=now-12;
            double t=Ease((now-changeStart)/changeLength);
            if(t<1) {
                double p,r,h;
                Pose.Between(fromPose,targetPose,t).Read(out p,out r,out h);
                Orient(p,r,Palette,true,h);
                return;
            }
            transitionView=false;
            newPose=true;
        }
        if(!newPose)return;
        Orient(TargetPitch,TargetRoll,Palette,true,TargetBearing);
        newPose=false;
        if(!grip)FinishOrbit();
    }
}
