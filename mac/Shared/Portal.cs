using System;


internal sealed unsafe partial class Scene
{
    uint[] portal;
    internal void Portal(uint* dst,double closed,double white)
    {
        if(portal==null) portal=new uint[Width*Height];
        double disk=Ease((closed-.20)/.73);
        double burst=white*Ease(closed/.40);
        double tide=Ease(closed/.36);
        double spin=Ease((closed-.03)/.72);
        bool detached=!Hidden && !escaping && separateDeck!=null;
        fixed(uint* deck=separateDeck)
        fixed(uint* src=portal)
        {
            Native.Copy(src,dst,Width*Height*4);
            // Filter compressed legends before projecting the mesh. Read only live pixels.
            if(detached && tide>0)
            {
                uint f=(uint)(tide*202);
                for(int y=DeckLimit;y<Height-1;y++)
                for(int x=1;x<Width-1;x++)
                {
                    int k=y*Width+x;
                    if(deck[k]==0)continue;
                    uint a=Mix(deck[k-1],deck[k+1],128),b=Mix(deck[k-Width],deck[k+Width],128);
                    uint color=Mix(deck[k],Mix(a,b,128),f);
                    double dx=x-Cx,dy=y-Cy;
                    double q=Fall(closed,dx,Math.Sqrt(dx*dx+dy*dy));
                    // Preserve the key faces, then wash out fine type and redshift at the throat.
                    if(q>.30)
                    {
                        uint rim=Mix(Warm,Pearl,(uint)(white*256));
                        uint light=Mix(rim,0xfffffcf0,(uint)(128+112*Math.Sin(q*12+dy*.21)));
                        color=Mix(color,Scale(light,color>>24),(uint)(245*Ease((q-.30)/.49)));
                        color=Scale(color,(uint)(256*Ease((.94-q)/.23)));
                    }
                    deck[k]=color;
                }
            }
            for(int i=0;i<Width*Height;i++) dst[i]=0;
            var m=new Material{Tex=src,W=Width,H=Height,Alpha=256};
            // Warp the live surface. The centre of the keyboard falls before the corners.
            const int cols=96;
            Vertex* prev=stackalloc Vertex[cols+1];
            for(int layer=0;layer<(detached?2:1);layer++)
            {
                int rows=layer==0?50:28;
                m.Tex=layer==0?src:deck;
                double top=layer==0?0:DeckLimit,end=Height-1.001;
                if(layer==0 && disk>=1 || layer==1 && closed>=.93) continue;
                for(int j=0;j<=rows;j++)
                {
                    double y=top+(end-top)*j/rows,dy=y-Cy;
                    Vertex left=new Vertex(),above=new Vertex();
                    for(int i=0;i<=cols;i++)
                    {
                        double x=(Width-1.001)*i/cols,dx=x-Cx;
                        double px,py;
                        if(layer==0)
                        {
                            double r2=(dx*dx+dy*dy)/21000;
                            double s=(1-disk)*(1+disk*.56*r2/(1+r2));
                            double a=3.5*disk/(1+2.9*r2);
                            double c=Math.Cos(a)*s,b=Math.Sin(a)*s;
                            px=c*dx-b*dy;py=b*dx+c*dy;
                        }
                        else
                        {
                            // Travel along a spiral, with the leading rows closer to the throat.
                            double r=Math.Sqrt(dx*dx+dy*dy);
                            double q=Fall(closed,dx,r);
                            double u=dx*(1-q)*(1-.30*q),v=dy*(1-q);
                            double a=3.85*q/(1+(u*u+v*v)/10900);
                            double c=Math.Cos(a),b=Math.Sin(a);
                            px=u*c-v*b;
                            py=(u*b+v*c)*(1-.38*q);
                        }
                        Vertex p=new Vertex(Cx+px,Cy+py,x,y);
                        if(i>0 && j>0)
                        {
                            Triangle(dst,ref m,above,prev[i],left);
                            Triangle(dst,ref m,prev[i],p,left);
                        }
                        if(j>0) above=prev[i];prev[i]=p;left=p;
                    }
                }
            }
        }
        // The last orange glint contracts to a point. A white core pushes a blue rim outward.
        double spark=Ease((closed-.66)/.31);
        double flareLife=Ease(closed/.29)*Ease((1-closed)/.24);
        if(flareLife>0) Threads(dst,spin,flareLife,white,disk);
        if(burst+spark<=0) return;
        double core=2+ViewRadius*(1-disk)*burst*.91,ring=3+134*(1-closed);
        double flare=spark+burst*Ease((closed-.22)/.56);
        int span=Math.Min(150,(int)(ring+core+36));
        for(int y=-Math.Min(Cy,span);y<=Math.Min(Height-Cy-1,span);y++)
        for(int x=-155;x<=155;x++)
        {
            double r=Math.Sqrt(x*x+y*y),d=r-ring;
            double wave=burst*.15/(1+d*d*.62);
            double lip=(r-core)/2.3;
            wave+=burst*.50/(1+lip*lip);
            double axis=y*cr-sr*x;
            double ray=flare*.48/((1+axis*axis*.46)*(1+x*x*.0012));
            double rr=r*r/(core*core);
            double light=(spark+burst)*.98/(1+rr*rr*rr)+
                flare*.44/(1+r*r*.007)+ray;
            double fade=Ease((span-Math.Abs(y))/26.0)*Ease((155-Math.Abs(x))/26.0);
            wave*=fade;light*=fade;
            uint* pixel=dst+(Cy+y)*Width+Cx+x;
            uint tint=Mix(Warm,Pearl,(uint)(white*256));
            if(burst>0 && *pixel!=0)
            {
                uint c=*pixel;
                uint lum=(c>>16)&255;
                uint ice=(c&0xff000000)|(lum<<8)|lum|((lum*4/5)<<16);
                *pixel=Mix(c,ice,(uint)(196*burst*Ease(closed/.75)*fade));
            }
            if(wave+light>.004) *pixel=Over(*pixel,Scale(tint,(uint)(256*Math.Min(1,wave+light))));
            if(light>.01) *pixel=Over(*pixel,Scale(0xffffffff,(uint)(256*Math.Min(1,light*light))));
        }
    }

    static double Fall(double closed,double x,double r)
    {
        return Ease((closed-Math.Max(0,.00104*(r-145)+.00024*x))/.49);
    }
    // Project tapered strands into the disk plane, leaving its far side behind the shadow.
    void Threads(uint* dst,double spin,double life,double white,double disk)
    {
        double span=(1-disk)*163*ViewRadius/Radius+6;
        uint hot=Mix(Warm,Cool,(uint)(white*256));
        for(int i=0;i<16;i++)
        {
            double start=i*2.39996+spin*4.4;
            double length=1.2+.47*(i%5);
            double radius=span*(.39+.049*(i%13));
            int count=(int)(radius*length*1.65)+8;
            double tilt=si+(.038*(i%4)-.04)*ci;
            uint col=Mix(hot,0xfffff8df,(uint)(i%3*52));
            for(int j=0;j<count;j++)
            {
                double t=(double)j/count,angle=start+t*length;
                double r=radius*(1.16-.46*t);
                double x=r*Math.Cos(angle),y=r*Math.Sin(angle)*tilt;
                double z=sr*x+cr*y,depth=Math.Sqrt(x*x+y*y);
                double a=life*4*t*(1-t)*(.35+.14*(i%4));
                if(y<0) a*=Ease((depth-ViewRadius*(1-disk))/15);
                if(a<.006) continue;
                double px=Cx+cr*x-sr*y,py=Cy+z;
                int ix=(int)px,iy=(int)py;
                if(ix<1 || ix>=Width-2 || iy<1 || iy>=Height-2) continue;
                double fx=px-ix,fy=py-iy;
                uint* p=dst+iy*Width+ix;
                for(int k=-1;k<=2;k++)
                {
                    double v=k-fy;
                    double weight=a/(1+v*v*3.4);
                    uint* row=p+k*Width;
                    row[0]=Over(row[0],Scale(col,(uint)(weight*(1-fx)*256)));
                    row[1]=Over(row[1],Scale(col,(uint)(weight*fx*256)));
                }
            }
        }
    }
}
