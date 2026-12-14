using System;
using System.IO;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

internal sealed unsafe partial class Pet : IDisposable
{
    const uint Topmost=0x8;
    const uint Styles=0x08000000|0x80000|0x80|Topmost; // NOACTIVATE | LAYERED | TOOLWINDOW | TOPMOST
    static readonly IntPtr Front=new IntPtr(-1);
    const uint PinFlags=0x13; // NOMOVE | NOSIZE | NOACTIVATE
    bool orderChanged;
    IntPtr lastFront;
    double orderCheck;
    void MaintainOrder(double now)
    {
        if(!orderChanged && now<orderCheck) return;
        orderChanged=false;
        orderCheck=now+750;
        // Only compare handles. No titles, process details or input are queried.
        IntPtr front=Native.GetForegroundWindow();
        bool switched=front!=lastFront;
        lastFront=front;
        if(switched || (Native.GetWindowLong(Window,-20)&Topmost)==0)
            Native.SetWindowPos(Window,Front,0,0,0,0,PinFlags);
        if(panel!=IntPtr.Zero && (switched || (Native.GetWindowLong(panel,-20)&Topmost)==0))
            Native.SetWindowPos(panel,Front,0,0,0,0,PinFlags);
    }
    internal const double Period=1000.0/30;
    internal static double Now { get { return Stopwatch.GetTimestamp()*(1000.0/Stopwatch.Frequency); } }
    internal readonly Scene Scene = new Scene();
    internal IntPtr Window;
    internal uint* Bits;
    internal bool Precise;
    IntPtr dc,bitmap,old,timer;
    Native.Proc callback;
    bool raw,testing,done,tracking,dirty,drag;
    int anchorX,anchorY,pressed;
    double next;
    bool inFlight;
    internal void Open(bool test)
    {
        testing=test;
        Native.SetProcessDPIAware();
        if(!test) LoadSettings(SettingsPath);
        var instance=Native.GetModuleHandle(null);
        callback=Handle;
        var cls=new Native.Class { procedure=callback,instance=instance,name="EventHorizon.Pet",
            cursor=Native.LoadCursor(IntPtr.Zero,new IntPtr(32512)) };
        Native.Check(Native.RegisterClass(ref cls)!=0);
        Native.Rect area;
        Native.Check(Native.SystemParametersInfo(0x30,0,out area,0));
        Window=Native.CreateWindowEx(Styles,cls.name,"Event Horizon",0x80000000,
            Math.Max(area.Left,area.Right-W-18),Math.Max(area.Top,area.Bottom-H-14),
            W,H,IntPtr.Zero,IntPtr.Zero,instance,IntPtr.Zero);
        Native.Check(Window!=IntPtr.Zero);
        dc=Native.CreateCompatibleDC(IntPtr.Zero);
        var b=new Native.BitmapInfo { size=(uint)sizeof(Native.BitmapInfo),
            width=Scene.Width,height=-Scene.Height,planes=1,bits=32 };
        IntPtr pixels;
        bitmap=Native.CreateDIBSection(dc,ref b,0,out pixels,IntPtr.Zero,0);
        Native.Check(dc!=IntPtr.Zero && bitmap!=IntPtr.Zero && pixels!=IntPtr.Zero);
        Bits=(uint*)pixels;
        old=Native.SelectObject(dc,bitmap);
        Native.Check(old!=IntPtr.Zero);
        timer=Native.CreateWaitableTimerEx(IntPtr.Zero,null,2,0x100002);
        Precise=timer!=IntPtr.Zero;
        if(!Precise) timer=Native.CreateWaitableTimerEx(IntPtr.Zero,null,0,0x100002);
        Native.Check(timer!=IntPtr.Zero);
        Present(Now,true);
        Listening(true);
        if(test)
        {
            // Do not pump or examine real input during testing. Unregister immediately.
            Listening(false);
            if(Native.IsWindowVisible(Window) || (Native.GetWindowLong(Window,-20)&Styles)!=Styles ||
               Handle(Window,0x21,IntPtr.Zero,IntPtr.Zero).ToInt32()!=3)
                throw new InvalidOperationException("Hidden launch check");
        }
        Native.Check(Native.SetWindowPos(Window,Front,0,0,0,0,PinFlags|(test?0u:0x40u)));
    }
    void Listening(bool enabled)
    {
        var d=new Native.Device {page=1,usage=6,flags=enabled?0x100u:1u,
            target=enabled?Window:IntPtr.Zero}; // INPUTSINK or REMOVE, never NOLEGACY
        Native.Check(Native.RegisterRawInputDevices(ref d,1,(uint)sizeof(Native.Device)));
        raw=enabled;
    }
    internal void Toggle()
    {
        if(!testing) { Listening(Scene.Paused); if(Scene.Paused) BeginPlayback(); else EndPlayback(); }
        Scene.SyncClock(Now);
        Scene.Paused=!Scene.Paused;
        Scene.Clear();
        dirty=true;
    }
    void Place(IntPtr h,int left,int top,int gripX,int gripY)
    {
        var cursor=new Native.Point(left+gripX,top+gripY);
        var area=new Native.MonitorInfo { size=(uint)sizeof(Native.MonitorInfo) };
        if(Native.GetMonitorInfo(Native.MonitorFromPoint(cursor,2),ref area))
        {
            left=Math.Max(area.work.Left,Math.Min(left,area.work.Right-W));
            top=Math.Max(area.work.Top,Math.Min(top,area.work.Bottom-H));
        }
        Native.SetWindowPos(h,IntPtr.Zero,left,top,0,0,0x15);
    }
    IntPtr Handle(IntPtr h,uint m,IntPtr w,IntPtr l)
    {
        int x=(short)l.ToInt64(),y=(short)(l.ToInt64()>>16);
        if(panel!=IntPtr.Zero && h==panel) return PanelMessage(h,m,w,l,x,y);
        switch(m)
        {
            case 0x47: // WM_WINDOWPOSCHANGED. Repair after DefWindowProc, without recursion.
            case 0x18: // WM_SHOWWINDOW
            case 0x218: // WM_POWERBROADCAST
                orderChanged=true;
                break;
            case 0x7e: // A monitor has been removed or resized.
                orderChanged=true;
                Native.Rect current;
                if(!testing && Native.GetWindowRect(h,out current))
                    Place(h,current.Left,current.Top,Scene.Cx*Zoom/100,Scene.Cy*Zoom/100);
                return IntPtr.Zero;
            case 0x21: return new IntPtr(3); // WM_MOUSEACTIVATE / MA_NOACTIVATE
            case 0x84: // Do not block clicks in the halo or gap between disk and keyboard.
                Native.Rect r;
                if(Bits!=null && Native.GetWindowRect(h,out r))
                {
                    x-=r.Left; y-=r.Top;
                    if(x<0||y<0||x>=W||y>=H||
                      (Bits[y*Scene.Width+x]>>24)<34) return new IntPtr(-1);
                }
                return new IntPtr(1);
            case 0xff:
                if(raw && !testing)
                {
                    double arrival=Now;
                    Native.Input data;
                    uint size=(uint)sizeof(Native.Input);
                    if(Native.GetRawInputData(l,0x10000003,&data,ref size,(uint)(8+2*IntPtr.Size))==sizeof(Native.Input)
                        && data.type==1)
                        Scene.Make(data.make,data.flags,data.vk,arrival);
                }
                break; // DefWindowProc releases the foreground raw input buffer
            case 0x200:
                if(drag)
                {
                    Native.Rect rect;
                    if(Native.GetWindowRect(h,out rect))
                        Place(h,rect.Left+x-anchorX,rect.Top+y-anchorY,anchorX,anchorY);
                }
                else
                {
                    if(!tracking)
                    {
                        var t=new Native.Track {size=(uint)sizeof(Native.Track),flags=2,hwnd=h};
                        tracking=Native.TrackMouseEvent(ref t);
                    }
                    int hover=Scene.Hit(Logical(x),Logical(y));
                    if(Scene.Hover!=hover){ Scene.Hover=hover; dirty=true; }
                }
                return IntPtr.Zero;
            case 0x2a3: tracking=false; dirty|=Scene.Hover!=0; Scene.Hover=0; return IntPtr.Zero;
            case 0x205: // right button up
                if(panel==IntPtr.Zero) OpenPanel(); else ClosePanel();
                return IntPtr.Zero;
            case 0x201:
                ClosePanel();
                pressed=Scene.Control(Logical(x),Logical(y));
                drag=pressed==0; anchorX=x; anchorY=y;
                Native.SetCapture(h);
                return IntPtr.Zero;
            case 0x202:
                int choice=pressed;
                bool drop=drag;
                pressed=0; drag=false;
                Native.ReleaseCapture();
                if(!drop && choice!=0 && choice==Scene.Control(Logical(x),Logical(y)))
                {
                    if(choice==1) Toggle();
                    if(choice==2) done=true;
                }
                return IntPtr.Zero;
            case 0x215: pressed=0; drag=false; return IntPtr.Zero;
            case 0x10: case 2: done=true; return IntPtr.Zero;
        }
        return Native.DefWindowProc(h,m,w,l);
    }
    internal void Present(double at,bool submit)
    {
        Scene.Draw(Bits,at);
        Reduce();
        if(!submit) return;
        Native.Point size=new Native.Point(W,H),origin=new Native.Point();
        uint blend=0x01ff0000; // AC_SRC_OVER, opaque global alpha, AC_SRC_ALPHA
        Native.Check(Native.UpdateLayeredWindow(Window,IntPtr.Zero,IntPtr.Zero,ref size,dc,ref origin,0,ref blend,2));
    }
    internal void Pump()
    {
        Native.Msg msg;
        for(int count=0;count<128 && !done && Native.PeekMessage(out msg,IntPtr.Zero,0,0,1);count++)
        {
            if(msg.message==0x12) done=true;
            else Native.DispatchMessage(ref msg);
        }
    }
    // Pausing disarms the frame loop. Deadlines follow QPC, not render cost.
    internal void Wait(double deadline)
    {
        IntPtr handle=timer;
        bool active=!double.IsPositiveInfinity(deadline);
        if(active)
        {
            long due=(long)((Now-deadline)*10000);
            if(due>=0) return;
            Native.Check(Native.SetWaitableTimer(timer,ref due,0,IntPtr.Zero,IntPtr.Zero,false));
        }
        Native.Check(Native.MsgWaitForMultipleObjectsEx(active?1u:0u,&handle,0xffffffff,0x4ff,4)!=0xffffffff);
    }
    internal double Schedule(double now,bool submit)
    {
        if(!testing) MaintainOrder(now);
        if(!inFlight && Scene.Active) next=0;
        bool moving=!Scene.Paused && (Scene.Active || Scene.Rate!=0);
        if(moving && now>=next)
        {
            if(next==0 || now-next>=Period) next=now;
            next+=Period;
            Present(now,submit);
            if(Scene.Test!=null) Scene.Test.Frame(now,Now);
            dirty=false;
        }
        else if(dirty) { Present(now,submit); dirty=false; }
        inFlight=Scene.Active;
        if(Scene.Paused || (!Scene.Active && Scene.Rate==0)) next=0;
        return next==0?double.PositiveInfinity:next;
    }
    // Request the Windows playback scheduling class for the timed message
    // loop only. No system-wide timer resolution or power-policy changes.
    IntPtr playback;
    internal bool BeginPlayback()
    {
        if(playback==IntPtr.Zero)
        {
            uint index=0;
            playback=Native.AvSetMmThreadCharacteristics("Playback",ref index);
        }
        return playback!=IntPtr.Zero;
    }
    internal void EndPlayback()
    {
        if(playback!=IntPtr.Zero) Native.AvRevertMmThreadCharacteristics(playback);
        playback=IntPtr.Zero;
    }
    internal void Run()
    {
        if(!testing) BeginPlayback();
        while(!done)
        {
            Pump();
            if(!done) Wait(Schedule(Now,true));
        }
    }
    public void Dispose()
    {
        EndPlayback();
        if(raw) Listening(false);
        if(timer!=IntPtr.Zero) { Native.CancelWaitableTimer(timer); Native.CloseHandle(timer); }
        ClosePanel();
        if(Window!=IntPtr.Zero) Native.DestroyWindow(Window);
        if(old!=IntPtr.Zero) Native.SelectObject(dc,old);
        if(bitmap!=IntPtr.Zero) Native.DeleteObject(bitmap);
        if(dc!=IntPtr.Zero) Native.DeleteDC(dc);
        GC.KeepAlive(callback);
    }
    [STAThread]
    static int Main(string[] args)
    {
        bool test=args.Length==1 && (args[0]=="--test" || args[0]=="--render");
        if(args.Length!=0 && !test) return 2;
        using(var app=new Pet())
        {
            try
            {
                if(test)
                {
                    app.Open(true);
                    Probe.Run(app,args[0]=="--test");
                    return 0;
                }
                bool first;
                bool check=Environment.GetEnvironmentVariable("EVENTHORIZON_VERIFY_HIDDEN")=="1";
                using(var one=new Mutex(true,check?null:@"Local\EventHorizon.Pet.3",out first))
                {
                    if(!first) return check?3:0;
                    app.Open(check);
                    if(check)
                    {
                        app.Pump();
                        if(Native.IsWindowVisible(app.Window)) return 4;
                        app.Handle(app.Window,0x10,IntPtr.Zero,IntPtr.Zero);
                    }
                    app.Run();
                }
                return 0;
            }
            catch(Exception ex)
            {
                if(test) File.WriteAllText("probe-error.txt",ex.ToString());
                return 1;
            }
        }
    }
}
