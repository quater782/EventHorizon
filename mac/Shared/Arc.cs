using System;
using System.Collections.Generic;

internal sealed unsafe partial class Scene
{
    // Once a key reaches the disk its two optical images become streams of
    // light. The trajectory and coverage are immutable and shared by all hits.
    struct ArcPixel
    {
        internal int Offset;
        internal ushort Time;
        internal byte Distance,Transmission;
    }
    sealed class PathImage
    {
        internal ArcPixel[] Pixels;
        internal int[] Row=new int[257];
    }
    readonly PathImage[] paths=new PathImage[TrackCount*2];
    readonly uint[][] emission=new uint[8][];

    int arcPalette=-1,arcBudget;
    // Rebuild a bounded number of coverage tables per presentation. A view
    // change can invalidate every lane at once while hundreds of keys are aloft.
    // Keeping a continuous projected stroke avoids delaying any other cap.
    void BeginArcs()
    {
        arcBudget=Draft?0:Refining?1:3;
    }
    void InvalidateArcs(bool moved=true)
    {
        if(moved)foreach(var p in paths) if(p!=null) p.Row[0]=-1;
        if(arcPalette==Palette) return;
        arcPalette=Palette;
        // Precompute the appearance of a cool, tapered caustic. The toe of
        // each profile is wider than its wake. Source age only selects a slice.
        for(int style=0;style<8;style++)
        {
            var palette=emission[style]??(emission[style]=new uint[128*64]);
            bool dense=(style&2)!=0,accent=(style&1)!=0;
            for(int x=0;x<128;x++)
            for(int y=0;y<64;y++)
            {
                double t=(x+.5)/128,d=y/63.0;
                double wave=Math.Sin(Math.PI*t);
                double head=Math.Exp(-80*(t-.69)*(t-.69));
                double core=(.10+.22*t+.20*head)*wave;
                if(dense) core*=.53;
                double q=d/(core+.012);
                double lobe=Ease((1.26-q)/.85);
                double halo=wave*Math.Exp(-5.6*d*d);
                double alpha=Ease(t/.29)*Ease((1-t)/.19)*
                    (.76*lobe+.12*halo+.24*head*halo);
                if(dense) alpha*=.86;
                uint rim=accent?Warm:Cool;
                uint ice=accent?Mix(Warm,0xffffffff,178):Pearl;
                if((style&4)!=0){rim=0xffca4a36;ice=0xffffad79;}
                uint color=Mix(rim,ice,(uint)(256*Ease(1.2-q)));
                color=Mix(color,0xffffffff,(uint)(220*head*Ease(1-q)));
                palette[(x<<6)+y]=Scale(color,(uint)Math.Min(256,256*alpha));
            }
        }
    }
    readonly float[] distance=new float[516*438],coordinate=new float[516*438];
    readonly List<int> touched=new List<int>(16384);
    PathImage PreparePath(int j)
    {
            var path=paths[j]??(paths[j]=new PathImage());
            if(path.Pixels!=null && path.Row[0]==0) return path;
            Array.Clear(path.Row,0,path.Row.Length);
            bool mirror=(j&1)!=0;
            int lane=(j/2)*321*5;
            double baseRadius=mirror?4.5:9.2;
            touched.Clear();
            for(int k=0;k<256;k++)
            {
                XY a=Image(lane,k/256.0,mirror?2:0),b=Image(lane,(k+1)/256.0,mirror?2:0);
                Body body=BodyAt(lane,k/256.0);
                double depth=Depth(lane,k/256.0);
                double r=baseRadius*(.74+.31*Ease((body.r-1)/5)+.25*depth+.23*Math.Abs(body.z));
                double dx=b.X-a.X,dy=b.Y-a.Y;
                double inv=1/Math.Max(.000001,dx*dx+dy*dy);
                int l=Math.Max(0,(int)(Math.Min(a.X,b.X)-r));
                int right=Math.Min(Width-1,(int)(Math.Max(a.X,b.X)+r));
                int top=Math.Max(0,(int)(Math.Min(a.Y,b.Y)-r));
                int bottom=Math.Min(Height-1,(int)(Math.Max(a.Y,b.Y)+r));
                for(int y=top;y<=bottom;y++)
                for(int x=l;x<=right;x++)
                {
                    double u=x+.5-a.X,v=y+.5-a.Y;
                    double f=Math.Max(0,Math.Min(1,(u*dx+v*dy)*inv));
                    u-=f*dx;v-=f*dy;
                    float d=(float)(1-(u*u+v*v)/(r*r));
                    int index=y*Width+x;
                    if(d<=distance[index]) continue;
                    if(distance[index]==0) touched.Add(index);
                    distance[index]=d;
                    coordinate[index]=(float)Math.Min(255.999,k+f);
                }
            }
            // Counting sort by time, so the paint loop visits only covered pixels.
            if(path.Pixels==null || path.Pixels.Length<touched.Count) path.Pixels=new ArcPixel[touched.Count+512];
            foreach(int p in touched) path.Row[1+(int)coordinate[p]]++;
            for(int i=1;i<257;i++) path.Row[i]+=path.Row[i-1];
            int[] cursor=(int[])path.Row.Clone();
            foreach(int p in touched)
            {
                int row=(int)coordinate[p];
                byte d=(byte)Math.Min(63,Math.Sqrt(Math.Max(0,1-distance[p]))*63);
                double q=coordinate[p]/256;
                Body body=BodyAt(lane,q);
                double behind=Obscured(body,Depth(lane,q));
                double block=mirror?Math.Max(foreground[p]*.75,coverage[p]*.43):
                    Math.Max(foreground[p]*.38,coverage[p]*behind*.89);
                path.Pixels[cursor[row]++]=new ArcPixel {Offset=p,Distance=d,Time=(ushort)(coordinate[p]*256),
                    Transmission=(byte)(255-block)};
                distance[p]=0;
            }
            return path;
    }
    void Stroke(uint* dst,XY a,XY b,uint tint,double power)
    {
        if(power<.012)return;
        double x=b.X-a.X,y=b.Y-a.Y;
        int count=1+(int)(Math.Sqrt(x*x+y*y)*.58);
        for(int k=0;k<count;k++)
        {
            double t=(double)k/count;
            Glow(dst,a.X+t*x,a.Y+t*y,2.4,power,tint);
        }
    }
    void Arc(uint* dst,ref Flight f,double q,double span,double power,bool secondary)
    {
        int indexPath=f.Lane/(321*5)*2+(secondary?1:0);
        var ready=paths[indexPath];
        bool cold=ready==null || ready.Row[0]!=0;
        if(Draft || cold && arcBudget==0)
        {
            int layer=secondary?2:0;
            uint tint=f.Key.Accent?Warm:Cool;
            tint=Mix(tint,0xffff945b,(uint)(200*Ease((q-.77)/.185)));
            XY prev=Image(f.Lane,q-.53*span,layer);
            int steps=flights.Count>68?9:18;
            double width=secondary?.80:flights.Count>36?.96:1.28;
            for(int n=1;n<=steps;n++)
            {
                double u=n/(double)steps,t=q+(u-.53)*span;
                XY next=Image(f.Lane,t,layer);
                if(t>=0 && t<=1)
                {
                    double strength=.47*power*Math.Sin(Math.PI*u);
                    int px=(int)next.X,py=(int)next.Y;
                    if((uint)px<Width && (uint)py<SkyRows)
                        strength*=1-coverage[py*Width+px]*(secondary?.48:Obscured(BodyAt(f.Lane,t),Depth(f.Lane,t))*.89)/255;
                    if(flights.Count>68) Stroke(dst,prev,next,tint,strength);
                    else Filament(dst,prev,next,tint,strength,width);
                }
                prev=next;
            }
            return;
        }
        if(cold) arcBudget--;
        var path=cold?PreparePath(indexPath):ready;
        double start=q-span*.53;
        int begin=Math.Max(0,(int)(start*256)),last=Math.Min(256,(int)((start+span)*256)+1);
        if(last<=begin || power<.003) return;
        int from=path.Row[begin],end=path.Row[last];
        int origin=(int)(start*65536),scale=(int)(128/span);
        uint alpha=(uint)Math.Min(256,256*power);
        int style=(flights.Count>36?2:0)+(f.Key.Accent?1:0);
        uint red=(uint)(205*Ease((q-.77)/.185));
        fixed(ArcPixel* pixels=path.Pixels)
        fixed(uint* light=emission[style])
        fixed(uint* tail=emission[style|4])
        for(ArcPixel* p=pixels+from;p<pixels+end;p++)
        {
            int x=((p->Time-origin)*scale)>>16;
            if((uint)x>=128) continue;
            int addr=(x<<6)+p->Distance;
            uint fg=red==0?light[addr]:Mix(light[addr],tail[addr],red);
            if(fg==0) continue;
            uint opacity=(alpha*(p->Transmission+1u))>>8;
            int index=p->Offset;
            if(f.Drop>0)
            {
                int y=index/Width;
                double x0=index-y*Width-Cx,y0=y-Cy;
                double k=Lerp(1,Math.Min(1,ViewRadius/Math.Max(.1,Math.Sqrt(x0*x0+y0*y0))),Ease(f.Drop));
                index=(Cy+(int)((y-Cy)*k))*Width+Cx+(int)((index-y*Width-Cx)*k);
            }
            dst[index]=Over(dst[index],Scale(fg,opacity));
        }
    }
}
