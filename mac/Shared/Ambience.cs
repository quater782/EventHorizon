using System;
using System.IO;

// Local non-musical ambience. Finite, deterministic PCM loops; no microphone,
// media files, streaming, system mixer changes, or callback on the render thread.
internal static class Ambience
{
    const int Hz=24000,Seconds=24;
    internal const int Bytes=Hz*Seconds*2+44;
    static double White(ref uint x)
    {
        x^=x<<13;x^=x>>17;x^=x<<5;
        return x*(2.0/4294967296.0)-1;
    }
    internal static byte[] Wave(int mode)
    {
        if(mode<1 || mode>4) return null;
        const int count=Hz*Seconds,cross=Hz/2;
        byte[] wav=new byte[count*2+44];
        using(var w=new BinaryWriter(new MemoryStream(wav)))
        {
            w.Write(0x46464952);w.Write(wav.Length-8);w.Write(0x45564157);
            w.Write(0x20746d66);w.Write(16);w.Write((short)1);w.Write((short)1);
            w.Write(Hz);w.Write(Hz*2);w.Write((short)2);w.Write((short)16);
            w.Write(0x61746164);w.Write(count*2);
        }
        uint seed=0x491fa707u;
        double mid=0,bass=0,air=0,rumble=0,drift=0,patter=0;
        double[] tail=new double[cross];
        double swell=1;
        for(int i=0;i<count+cross;i++)
        {
            double n=White(ref seed);
            mid+=.112*(n-mid);bass+=.023*(n-bass);air+=.39*(n-air);
            rumble+=.006*(bass-rumble);
            if((i&255)==0)
            {
                double t=2*Math.PI*i/count;
                swell=.70+.19*Math.Sin(3*t+.57*Math.Sin(2*t))+.10*Math.Cos(5*t);
            }
            drift=.99992*drift+.00008*n;
            patter*=.993;
            if(n>.997) patter+=.33;
            double v;
            switch(mode)
            {
                case 1: v=(.82*mid+.29*air+.11*(n-air))*(.92+.20*patter);break;
                case 2: v=(2.65*(bass-rumble)+.65*mid+.17*air)*swell;break;
                case 3: v=(2.85*rumble+.84*bass+.21*mid)*(.95+Math.Min(.2,Math.Abs(drift)*19));break;
                default:v=n*.33;break;
            }
            if(i<cross){tail[i]=v;continue;}
            int j=i-cross;
            if(j>=count-cross)
            {
                double f=(j-count+cross)/(double)cross;
                v=v*(1-f)+tail[j-count+cross]*f;
            }
            int pcm=(int)(Math.Max(-1,Math.Min(1,v))*1920);
            wav[44+2*j]=(byte)pcm;wav[45+2*j]=(byte)(pcm>>8);
        }
        return wav;
    }
}
