using System;

// The two image branches share one emission texture. Draw only the live
// ribbon, in order along the orbit. Crossings can then occupy the same pixel
// at different ages without either side erasing the other from a cached path.
internal sealed unsafe partial class Scene
{
    const int RibbonW=128,RibbonH=80;
    readonly uint[][] emission=new uint[8][];
    int arcPalette=-1;
    void PrepareEmission()
    {
        if(arcPalette==Palette)return; // orientation-independent
        arcPalette=Palette;
        for(int style=0;style<8;style++)
        {
            uint[] pixels=emission[style]??(emission[style]=new uint[RibbonW*RibbonH]);
            bool dense=(style&2)!=0,accent=(style&1)!=0;
            uint edge=accent?Warm:Cool,core=accent?Mix(Warm,0xffffffff,178):Pearl;
            if((style&4)!=0){edge=0xffc84632;core=0xffffad79;}
            // A dark inner filament and a thin bright edge keep the ribbon
            // readable against white windows as well as a black sky.
            uint ink=Mix(0xff091229,edge,24);
            for(int x=0;x<RibbonW;x++)
            for(int y=0;y<RibbonH;y++)
            {
                double t=x/(RibbonW-1.0),s=2.0*y/(RibbonH-1)-1;
                double envelope=Math.Sin(Math.PI*t);
                double head=Math.Exp(-272*(t-.73)*(t-.73));
                double width=(.08+.123*t+.052*head)*envelope*(dense?.75:1);
                double d=s/(.018+width);
                double beam=Ease((1.08-Math.Abs(d))/.59);
                double edgeLight=Math.Exp(-14*(d+.51)*(d+.51));
                double fine=Math.Exp(-15*(d-.68)*(d-.68));
                double shade=Ease((1.6-Math.Abs(d))/.83);
                double glow=Math.Exp(-12*s*s)*envelope;
                double alpha=Ease(t/.23)*Ease((1-t)/.15)*(.88*shade+.18*beam+.083*glow+.07*head*glow);
                uint color=Mix(ink,edge,(uint)(55*shade));
                color=Mix(color,core,(uint)(256*Clamp01(.12*beam+.94*edgeLight+.68*fine)));
                color=Mix(color,0xffffffff,(uint)(174*head*beam*beam));
                pixels[y*RibbonW+x]=Scale(color,(uint)(256*Math.Min(1,alpha)*(dense?.88:1)));
            }
            // Prefilter the narrow cross-section in texture space so a
            // diagonal streak does not pop between isolated bright pixels.
            uint[] row=new uint[RibbonH];
            for(int x=0;x<RibbonW;x++){
                for(int y=0;y<RibbonH;y++)row[y]=pixels[y*RibbonW+x];
                for(int y=2;y<RibbonH-2;y++)
                    pixels[y*RibbonW+x]=Mix(Mix(row[y-2],row[y+2],128),
                        Mix(Mix(row[y-1],row[y+1],128),row[y],161),210);
            }
        }
    }
    void Arc(uint* dst,ref Flight f,double q,double extent,double power,bool secondary)
    {
        if(power<.009)return;
        int lane=f.Lane,layer=secondary?2:0;
        bool dense=flights.Count>36;
        // Use both a time window and a spatial length. A sharp lens alignment
        // no longer makes a single key cover the whole Einstein ring.
        double c=AtLength(lane,layer,q);
        double length=extent*(secondary?.73:1);
        // The projected speed vanishes at a tangent. Shorten the emitting
        // segment there instead of folding a long, sharp V over the tip.
        double winding=secondary?0:Ease((q-.20)/.13);
        double low=Math.Max(AtLength(lane,layer,Math.Max(0,q-Lerp(.22,.027,winding))),c-.67*length);
        double high=Math.Min(AtLength(lane,layer,Math.Min(1,q+Lerp(.20,.014,winding))),c+.33*length);
        if(high-low<.74)return;
        int n=Math.Max(4,(int)Math.Ceiling((high-low)/(dense?5.3:2.85)));
        // One extra sample on either side gives the correct end tangents.
        XY* points=stackalloc XY[64];
        double* param=stackalloc double[64];
        n=Math.Min(60,n);
        int cursor=-1,baseIndex=(lane/(321*5)*2+(layer>>1))*321;
        for(int i=0;i<=n+2;i++){
            double u=Parameter(baseIndex,low+(high-low)*(i-1)/n,ref cursor);
            points[i]=Image(lane,u,layer);
            param[i]=u;
        }
        int style=(dense?2:0)+(f.Key.Accent?1:0);
        uint red=(uint)(212*Ease((q-.735)/.204));
        double shrink=Ease(f.Drop);
        fixed(uint* tex=emission[style])fixed(uint* hot=emission[style|4])
        {
            var m=new Material{Tex=tex,Hot=hot,Red=red,W=RibbonW,H=RibbonH,Compact=dense};
            m.Alpha=(uint)(256*Clamp01(power));
            Vertex pa=new Vertex(),pb=new Vertex();
            for(int i=0;i<=n;i++){
                XY a=points[i],b=points[i+2],p=points[i+1];
                double t=param[i+1];
                double tx=b.X-a.X,ty=b.Y-a.Y;
                double norm=Math.Sqrt(tx*tx+ty*ty);
                if(shrink>0)p=Contract(p,f.Drop);
                Body body=BodyAt(lane,t);
                double depth=Depth(lane,t);
                double width=(secondary?4.6:7.2)*(.78+.26*Ease((body.r-1)/5)+.17*depth+.13*Math.Abs(body.z));
                if(ViewSize<=50)width*=1.18;
                double k=width/Math.Max((high-low)*1.22/n,norm);
                double x=ty*k,y=-tx*k;
                double u=i*(RibbonW-1.001)/n;
                Vertex va=new Vertex(p.X+x,p.Y+y,u,0);
                Vertex vb=new Vertex(p.X-x,p.Y-y,u,RibbonH-1.001);
                if(i!=0 && norm>.01){
                    m.Behind=(uint)(secondary?138:98*Obscured(body,depth));
                    Triangle(dst,ref m,pa,pb,va);
                    Triangle(dst,ref m,pb,vb,va);
                }
                pa=va;pb=vb;
            }
        }
    }
}
