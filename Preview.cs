using System;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Drawing2D;

// All events below are process-local fixtures. The preview uses the live DIB,
// with the same real-time clocks as the desktop pet and no user input.
internal static unsafe class Preview
{
    static readonly int[] Keys={37,30,23,45,48,22,50,18,38,33,31,37,24,47,44,32,25,16,21,35,20,17,36,46,36,32,35};
    static readonly int[] At={700,6100,6260,6480,6665,6770,7020,7170,7300,7430,7660,7880,8020,
        8200,8252,8304,8356,8408,8460,8512,8564,8616,8668,8720,8772,8824,8876,8928,8980,9032,9084,9136,9188,9240,9292,9344,9396,9448,9500,9552,9604,9656,9708,9760};
    static readonly int[] Samples={0,25,36,44,60,80,99,123,139,153,240,275,285,289,293,298,302,306,311,315,318,323,328,331,336,343,349,353,358,363,369,376,382,388,392,397,401,409,414,419,423,429,434,441,448,456,470};
    internal const int Frames=480;
    internal static void Export(Pet p)
    {
        Run(p,null);
    }
    internal static void Run(Pet p,Action<Bitmap,int> encode)
    {
        var sc=p.Scene;
        sc.Clear();
        sc.ResetPhase();
        sc.Seed(5391);
        int w=sc.Width,h=sc.Height;
        Directory.CreateDirectory("evidence/current");
        using(var source=new Bitmap(w,h,w*4,PixelFormat.Format32bppPArgb,(IntPtr)p.Bits))
        using(var shot=new Bitmap(w,h,PixelFormat.Format32bppArgb))
        using(var g=Graphics.FromImage(shot))
        {
            int key=0;
            for(int n=0;n<Frames;n++)
            {
                double time=n*Pet.Period;
                while(key<At.Length && At[key]<=time+.000001)
                {
                    int code=Keys[key%Keys.Length];
                    sc.Make(code,0,0xe5,Math.Min(At[key],time));
                    sc.Make(code,1,0xe5,time);
                    key++;
                }
                bool sample=Array.IndexOf(Samples,n)>=0;

                p.Present(time,false);
                if(!sample && encode==null) continue;
                g.Clear(Color.FromArgb(15,20,32));
                g.DrawImageUnscaled(source,0,0);
                g.Flush();
                if(n==0) source.Save("evidence/current/transparent.png",ImageFormat.Png);
                if(n==80) shot.Save("evidence/current/preview.png",ImageFormat.Png);
                if(sample) shot.Save("evidence/current/frame-"+n+".png",ImageFormat.Png);
                if(encode!=null) encode(shot,n);
            }
        }
        if(sc.Active || sc.Captures!=1) throw new InvalidOperationException("preview incomplete");
        sc.Clear();
    }
    static double Ease(double t)
    {
        return t<=0?0:t>=1?1:t*t*(3-2*t);
    }
    // Move only the camera during the single key shot. Frame time never changes.
    internal static void Camera(Graphics g,Bitmap frame,int index,int width,int height)
    {
        double t=index/30.0;
        double close=Ease((t-.92)/.90)-Ease((t-5.0)/.88);
        double center=Ease((t-3.07)/1.12)-Ease((t-5.05)/.81);
        double cx=258+36*close-36*center,cy=219-67*close;
        double scale=height/(464-145*close-75*center);
        g.Clear(Color.FromArgb(15,20,32));
        g.InterpolationMode=InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode=PixelOffsetMode.Half;
        g.DrawImage(frame,new RectangleF((float)(width/2-cx*scale),(float)(height/2-cy*scale),
                     (float)(frame.Width*scale),(float)(frame.Height*scale)));
        g.Flush();
    }
}
