using System;

internal sealed unsafe partial class Pet
{
    internal int Zoom=100;
    internal int W { get {return (Scene.Width*Zoom+50)/100;} }
    internal int H { get {return (Scene.DisplayHeight*Zoom+50)/100;} }
    int Logical(int p){ return (int)Math.Floor(p*100.0/Zoom); }
    // Read the full-resolution premultiplied buffer in place, moving only
    // towards the top left. UpdateLayeredWindow accepts the original stride.
    void Reduce()
    {
        if(Zoom==100) return;
        int width=W,height=H,stride=Scene.Width;
        for(int y=0;y<height;y++)
        {
            int sy=Zoom==50?y*2:y+y/3;
            uint fy=Zoom==50?128u:(uint)(y%3+1)*64;
            uint* a=Bits+sy*stride;
            uint* b=sy+1<Scene.DisplayHeight?a+stride:a;
            uint* d=Bits+y*stride;
            for(int x=0;x<width;x++)
            {
                int sx=Zoom==50?x*2:x+x/3;
                uint fx=Zoom==50?128u:(uint)(x%3+1)*64;
                d[x]=Scene.Mix(Scene.Mix(a[sx],a[sx+1],fx),Scene.Mix(b[sx],b[sx+1],fx),fy);
            }
        }
    }
    internal void Resize(int zoom,bool show)
    {
        Native.Rect rect;
        Native.Check(Native.GetWindowRect(Window,out rect));
        int cx=rect.Left+Scene.Cx*Zoom/100,cy=rect.Top+Scene.Cy*Zoom/100;
        Zoom=zoom;
        if(show==Scene.Hidden) Scene.ShowBoard(show);
        int x=Scene.Cx*Zoom/100,y=Scene.Cy*Zoom/100;
        Place(Window,cx-x,cy-y,x,y);
        dirty=true;
    }
}
