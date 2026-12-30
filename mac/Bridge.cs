using System;
using System.Runtime.InteropServices;

internal static class Pet { internal const double Period=1000.0/30; }
internal static unsafe class Native
{
    internal static void Copy(void* dst,void* src,int count) =>
        Buffer.MemoryCopy(src,dst,count,count);
}
internal sealed class Probe
{
    internal int starts,first,completed;
    internal void Begin(int n) { starts++; }
    internal void First(double time) { first++; }
    internal void End(int frames,int stages) { if(stages==63 && frames>=110) completed++; }
}

public static unsafe class Bridge
{
    static Scene scene;
    // macOS virtual hardware positions to the shared scan-code layout.
    static readonly int[] keys = {
        30,31,32,33,35,34,44,45,46,47,41,48,16,17,18,19,
        21,20,2,3,4,5,7,6,13,10,8,12,9,11,27,24,
        22,26,23,25,28,38,36,40,37,39,43,51,53,49,50,52,
        15,57,41,14,284,1,312,56,42,58,347,29,54,285,29,349,
        87,83,0,55,0,78,0,69,0,0,0,309,284,0,74,88,
        0,13,82,79,80,81,75,76,77,71,0,72,73,43,13,83,
        63,64,65,61,66,67,0,87,57,311,0,70,0,68,349,88,
        0,581,338,327,329,339,62,335,60,337,59,331,333,336,328,0
    };
    [UnmanagedCallersOnly(EntryPoint="eh_init")]
    public static int Init(int test)
    {
        try {
            scene=new Scene();
            if(test!=0) {
                foreach(int key in keys)
                    if(key!=0 && scene.Map[key]==null) return 0;
                scene.Seed(5391); scene.Test=new Probe();
            }
            return 1;
        } catch(Exception ex) { Console.Error.WriteLine(ex); return 0; }
    }
    [UnmanagedCallersOnly(EntryPoint="eh_key")]
    public static int Key(int code,int up,double now)
    {
        if((uint)code>=keys.Length || keys[code]==0 || scene.Paused) return 0;
        int k=keys[code];
        scene.Make(k&127,(k==581?4:k>=256?2:0)|(up&1),0,now);
        return up==0?1:0;
    }
    [UnmanagedCallersOnly(EntryPoint="eh_options")]
    public static void Options(int rate,int hide,int pause,double now)
    {
        if(scene.Hidden!=(hide!=0)) scene.ShowBoard(hide==0);
        if(scene.Paused!=(pause!=0)) {
            scene.Clear(); scene.SyncClock(now); scene.Paused=pause!=0;
        }
        scene.Rate=rate;
    }
    [UnmanagedCallersOnly(EntryPoint="eh_frame")]
    public static int Frame(uint* data,double now,int x,int y,double closing,double white,int pan)
    {
        scene.Hover=scene.Hit(x,y);
        scene.Draw(data,now,closing,white,pan!=0);
        if(scene.CanSlide)scene.Slide(data);
        return scene.Animating?1:0;
    }
    [UnmanagedCallersOnly(EntryPoint="eh_button")]
    public static int Button(int x,int y) => scene.Control(x,y);
    [UnmanagedCallersOnly(EntryPoint="eh_count")]
    public static int Count(int n) => n==0?scene.Test.starts:n==1?scene.Test.first:scene.Test.completed;

    [UnmanagedCallersOnly(EntryPoint="eh_view")]
    public static void View(double pitch,double roll,double bearing,int palette,int draft)
    {
        if(draft==3){scene.Preset(pitch,roll);return;}
        if(draft==4){scene.Recolor(palette);return;}
        scene.Camera(pitch,roll,palette,draft!=0,bearing);
        if(draft==2)scene.FinishOrbit();
    }
    [UnmanagedCallersOnly(EntryPoint="eh_drag")]
    public static void Drag(int mode,double dx,double dy,int rollDrag,double* pitch,double* roll,double* bearing)
    {
        if(mode==0)scene.GrabView();
        else if(mode==1)scene.MoveView(dx,dy,rollDrag!=0);
        else scene.DropView();
        *pitch=scene.TargetPitch;*roll=scene.TargetRoll;*bearing=scene.TargetBearing;
    }
    [UnmanagedCallersOnly(EntryPoint="eh_tap")]
    public static void Tap(int x,int y,double now) => scene.Tap(x,y,now);
    [UnmanagedCallersOnly(EntryPoint="eh_surface")]
    public static int Surface(int x,int y,int margin)
    {
        for(int j=y-margin;j<=y+margin;j++)
        for(int i=x-margin;i<=x+margin;i++)
            if(scene.Surface(i,j)) return 1;
        return 0;
    }
    [UnmanagedCallersOnly(EntryPoint="eh_clear")]
    public static void Clear() => scene.Clear();
    [UnmanagedCallersOnly(EntryPoint="eh_size")]
    public static void Size(int zoom) => scene.ViewSize=zoom;
    [UnmanagedCallersOnly(EntryPoint="eh_patch")]
    public static void Patch(uint* data,int w,int h,int stride,int dx,int dy) => scene.Backdrop(data,w,h,stride,dx,dy);
    [UnmanagedCallersOnly(EntryPoint="eh_patch_age")]
    public static int PatchAge(double age)
    {
        if(age<0){scene.LensWeight=256;return 1;}
        return scene.AgeBackdrop(age)?1:0;
    }
    [UnmanagedCallersOnly(EntryPoint="eh_slide")]
    public static int Slide(uint* data)
    {
        if(!scene.CanSlide) return 0;
        scene.Slide(data);
        return 1;
    }
    [UnmanagedCallersOnly(EntryPoint="eh_audio")]
    public static int Audio(int mode,byte* target,int capacity)
    {
        if(mode<1 || mode>4) return 0;
        int bytes=Ambience.Bytes;
        if(target!=null && capacity>=bytes)
        {
            var wav=Ambience.Wave(mode);
            fixed(byte* source=wav) Native.Copy(target,source,bytes);
        }
        return bytes;
    }
}
