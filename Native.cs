using System;
using System.Runtime.InteropServices;
using System.ComponentModel;

internal static unsafe class Native
{
    const string U="user32.dll",G="gdi32.dll",K="kernel32.dll";
    internal delegate IntPtr Proc(IntPtr hwnd,uint msg,IntPtr wp,IntPtr lp);
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    internal struct Class
    {
        public uint style;
        public Proc procedure;
        public int cbCls,cbWnd;
        public IntPtr instance,icon,cursor,brush;
        public string menu,name;
    }
    [StructLayout(LayoutKind.Sequential)] internal struct Point
    {
        public int X,Y;
        public Point(int x,int y){ X=x; Y=y; }
    }
    [StructLayout(LayoutKind.Sequential)] internal struct Rect { public int Left,Top,Right,Bottom; }
    [StructLayout(LayoutKind.Sequential)] internal struct Msg
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wp,lp;
        public uint time;
        public Point pt;
        public uint reserved;
    }
    [StructLayout(LayoutKind.Sequential)] internal struct Device
    {
        public ushort page,usage;
        public uint flags;
        public IntPtr target;
    }
    [StructLayout(LayoutKind.Sequential)] internal struct Input
    {
        public uint type,size;
        public IntPtr device,wp;
        public ushort make,flags,reserved,vk;
        public uint message,extra;
    }
    [StructLayout(LayoutKind.Sequential)] internal struct Track
    {
        public uint size,flags;
        public IntPtr hwnd;
        public uint ms;
    }
    [StructLayout(LayoutKind.Sequential)] internal struct BitmapInfo
    {
        public uint size;
        public int width,height;
        public ushort planes,bits;
        public uint compression,bytes,xres,yres,used,important;
    }
    [StructLayout(LayoutKind.Sequential)] internal struct Power
    {
        public byte AC,Flags,Percent,Saver;
        public int Life,Full;
    }
    [StructLayout(LayoutKind.Sequential)] internal struct Memory
    {
        public uint Size,Faults;
        public UIntPtr Peak,Working,pp,npp,pnp,np,page,peakPage,Private;
    }
    [DllImport(K,EntryPoint="RtlMoveMemory")] static extern void Move(void* to,void* from,UIntPtr size);
    internal static void Copy(void* to,void* from,int size){ Move(to,from,(UIntPtr)(uint)size); }
    [DllImport(K)] internal static extern bool GetSystemPowerStatus(out Power s);
    [DllImport("avrt.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    internal static extern IntPtr AvSetMmThreadCharacteristics(string task,ref uint index);
    [DllImport("avrt.dll")]
    internal static extern bool AvRevertMmThreadCharacteristics(IntPtr handle);
    [DllImport(K)]
    internal static extern bool GetSystemTimes(out long idle,out long kernel,out long user);
    [DllImport(K)] internal static extern IntPtr GetCurrentProcess();
    [DllImport(K)] internal static extern bool K32GetProcessMemoryInfo(IntPtr process,ref Memory mem,uint size);
    [DllImport(K)] internal static extern bool GetProcessTimes(IntPtr process,out long start,out long exit,out long kernel,out long user);
    [DllImport(K,CharSet=CharSet.Unicode)] internal static extern IntPtr GetModuleHandle(string name);
    [DllImport(K,CharSet=CharSet.Unicode,SetLastError=true)] internal static extern IntPtr CreateWaitableTimerEx(IntPtr attr,string name,uint flags,uint access);
    [DllImport(K,SetLastError=true)] internal static extern bool SetWaitableTimer(IntPtr timer,ref long due,int period,IntPtr cb,IntPtr arg,bool resume);
    [DllImport(K)] internal static extern bool CancelWaitableTimer(IntPtr timer);
    [DllImport(K)] internal static extern bool CloseHandle(IntPtr handle);
    [DllImport(U,CharSet=CharSet.Unicode,SetLastError=true)] internal static extern ushort RegisterClass(ref Class c);
    [DllImport(U,CharSet=CharSet.Unicode,SetLastError=true)] internal static extern IntPtr CreateWindowEx(uint ex,string cls,string title,uint style,int x,int y,int w,int h,IntPtr parent,IntPtr menu,IntPtr instance,IntPtr p);
    [DllImport(U,CharSet=CharSet.Unicode)] internal static extern IntPtr LoadCursor(IntPtr h,IntPtr id);
    [DllImport(U,CharSet=CharSet.Unicode)] internal static extern IntPtr DefWindowProc(IntPtr h,uint m,IntPtr w,IntPtr l);
    [DllImport(U)] internal static extern bool DestroyWindow(IntPtr h);
    [DllImport(U)] internal static extern bool IsWindowVisible(IntPtr h);
    [DllImport(U)] internal static extern IntPtr GetForegroundWindow();
    [DllImport(U)] internal static extern int GetWindowLong(IntPtr h,int which);
    [DllImport(U,CharSet=CharSet.Unicode)] internal static extern bool PeekMessage(out Msg msg,IntPtr hwnd,uint lo,uint hi,uint flags);
    [DllImport(U,CharSet=CharSet.Unicode)] internal static extern IntPtr DispatchMessage(ref Msg msg);
    [DllImport(U,SetLastError=true)] internal static extern uint MsgWaitForMultipleObjectsEx(uint count,IntPtr* handles,uint timeout,uint wake,uint flags);
    [DllImport(U,SetLastError=true)] internal static extern bool SetWindowPos(IntPtr h,IntPtr order,int x,int y,int w,int height,uint flags);
    [StructLayout(LayoutKind.Sequential)] internal struct MonitorInfo
    {
        public uint size;
        public Rect bounds,work;
        public uint flags;
    }
    [DllImport(U)] internal static extern IntPtr MonitorFromPoint(Point point,uint flags);
    [DllImport(U)] internal static extern bool GetMonitorInfo(IntPtr monitor,ref MonitorInfo info);
    [DllImport(U)] internal static extern bool GetWindowRect(IntPtr h,out Rect r);
    [DllImport(U)] internal static extern bool TrackMouseEvent(ref Track track);
    [DllImport(U)] internal static extern IntPtr SetCapture(IntPtr h);
    [DllImport(U)] internal static extern bool ReleaseCapture();
    [DllImport(U)] internal static extern bool SystemParametersInfo(uint action,uint param,out Rect rect,uint flags);
    [DllImport(U)] internal static extern bool SetProcessDPIAware();
    [DllImport(U,SetLastError=true)] internal static extern bool RegisterRawInputDevices(ref Device device,uint count,uint size);
    [DllImport(U)] internal static extern uint GetRawInputData(IntPtr handle,uint cmd,Input* input,ref uint size,uint header);
    [DllImport(U,SetLastError=true)] internal static extern bool UpdateLayeredWindow(IntPtr h,IntPtr dc,IntPtr dest,ref Point size,IntPtr source,ref Point zero,uint key,ref uint blend,uint flags);
    [DllImport(G)] internal static extern IntPtr CreateCompatibleDC(IntPtr source);
    [DllImport(G)] internal static extern bool DeleteDC(IntPtr dc);
    [DllImport(G)] internal static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
    [DllImport(G)] internal static extern bool DeleteObject(IntPtr obj);
    [DllImport(G)] internal static extern IntPtr CreateDIBSection(IntPtr dc,ref BitmapInfo info,uint usage,out IntPtr bits,IntPtr section,uint offset);
    internal static void Check(bool ok){if(!ok) throw new Win32Exception(Marshal.GetLastWin32Error());}
}
