using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;

internal sealed unsafe partial class Pet
{
    const int PanelW=316, PanelH=310;
    static readonly int[] Sizes={100,75,50};
    static readonly string[] Speeds={"静止","0.1×","0.25×","0.5×","1×"};
    IntPtr panel;
    float dpi=1;
    int over,held;
    bool panelTrack,saveError;
    static string SettingsPath {get{return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"EventHorizon.ini");}}
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);

    void LoadSettings(string file)
    {
        try
        {
            if(!File.Exists(file) || new FileInfo(file).Length>512) return;
            foreach(string line in File.ReadAllLines(file))
            {
                string[] pair=line.Split('=');
                int n;
                if(pair.Length!=2 || !int.TryParse(pair[1],out n)) continue;
                if(pair[0]=="size" && Array.IndexOf(Sizes,n)>=0) Zoom=n;
                if(pair[0]=="rate" && n>=0 && n<Speeds.Length) Scene.Rate=n;
                if(pair[0]=="keyboard" && (n==0 || n==1)) Scene.ShowBoard(n==1);
            }
        }
        catch(IOException){} catch(UnauthorizedAccessException){}
    }
    void SaveSettings(string file)
    {
        try
        {
            File.WriteAllText(file,"size="+Zoom+"\r\nrate="+Scene.Rate+"\r\nkeyboard="+(Scene.Hidden?0:1)+"\r\n");
            saveError=false;
        }
        catch(IOException){saveError=true;}
        catch(UnauthorizedAccessException){saveError=true;}
    }
    void OpenPanel()
    {
        Native.Rect r;
        if(!Native.GetWindowRect(Window,out r)) return;
        try { dpi=Math.Max(1,GetDpiForWindow(Window)/96f); }
        catch(EntryPointNotFoundException){dpi=1;}
        int w=(int)Math.Ceiling(PanelW*dpi),h=(int)Math.Ceiling(PanelH*dpi);
        int x=r.Left-w-6,y=r.Top;
        var area=new Native.MonitorInfo {size=(uint)sizeof(Native.MonitorInfo)};
        if(Native.GetMonitorInfo(Native.MonitorFromPoint(new Native.Point(r.Left+W/2,r.Top+H/2),2),ref area))
        {
            if(x<area.work.Left) x=r.Right+6;
            x=Math.Max(area.work.Left,Math.Min(x,area.work.Right-w));
            y=Math.Max(area.work.Top,Math.Min(y,area.work.Bottom-h));
        }
        panel=Native.CreateWindowEx(Styles,"EventHorizon.Pet","黑洞设置",0x80000000,
            x,y,w,h,Window,IntPtr.Zero,Native.GetModuleHandle(null),IntPtr.Zero);
        Native.Check(panel!=IntPtr.Zero);
        PaintPanel(null);
        if(!testing) Native.Check(Native.SetWindowPos(panel,Front,0,0,0,0,PinFlags|0x40u));
    }
    void ClosePanel()
    {
        if(panel==IntPtr.Zero) return;
        Native.DestroyWindow(panel);
        panel=IntPtr.Zero;
        over=held=0;panelTrack=false;
    }
    int PanelHit(int x,int y)
    {
        x=(int)(x/dpi);y=(int)(y/dpi);
        if(y>=9 && y<43 && x>=264 && x<304) return 1;
        if(x<18 || x>=298) return 0;
        if(y>=81 && y<117) return 10+(x-18)*3/280;
        if(y>=155 && y<191) return 20+(x-18)*5/280;
        if(y>=200 && y<242) return 30;
        if(y>=254 && y<292) return x<153?31:x>=163?32:0;
        return 0;
    }
    void Choose(int id)
    {
        if(id==1){ClosePanel();return;}
        if(id>=10 && id<13) Resize(Sizes[id-10],!Scene.Hidden);
        else if(id>=20 && id<25)
        {
            Scene.SyncClock(Now);
            Scene.Rate=id-20;
            dirty=true;
        }
        else if(id==30) Resize(Zoom,Scene.Hidden);
        else if(id==31) Toggle();
        else if(id==32){done=true;return;}
        else return;
        if(id!=31 && !testing) SaveSettings(SettingsPath);
        PaintPanel(null);
    }
    IntPtr PanelMessage(IntPtr h,uint m,IntPtr w,IntPtr l,int x,int y)
    {
        switch(m)
        {
            case 0x21: return new IntPtr(3);
            case 0x84: return new IntPtr(1);
            case 0x10: case 0x205: ClosePanel(); break;
            case 0x200:
                if(!panelTrack)
                {
                    var t=new Native.Track {size=(uint)sizeof(Native.Track),flags=2,hwnd=h};
                    panelTrack=Native.TrackMouseEvent(ref t);
                }
                int item=PanelHit(x,y);
                if(over!=item){ over=item; PaintPanel(null); }
                break;
            case 0x2a3:
                panelTrack=false;
                if(over!=0){ over=0; PaintPanel(null); }
                held=0;
                break;
            case 0x201: held=PanelHit(x,y); break;
            case 0x202:
                int id=held;
                held=0;
                if(id!=0 && id==PanelHit(x,y)) Choose(id);
                break;
            default: return Native.DefWindowProc(h,m,w,l);
        }
        return IntPtr.Zero;
    }
    static Color Ink(int rgb){return Color.FromArgb(255,(rgb>>16)&255,(rgb>>8)&255,rgb&255);}
    static void Round(Graphics g,int rgb,float x,float y,float w,float h,float radius)
    {
        float d=2*radius;
        using(var path=new GraphicsPath())
        using(var b=new SolidBrush(Ink(rgb)))
        {
            path.AddArc(x,y,d,d,180,90);path.AddArc(x+w-d,y,d,d,270,90);
            path.AddArc(x+w-d,y+h-d,d,d,0,90);path.AddArc(x,y+h-d,d,d,90,90);
            path.CloseFigure();g.FillPath(b,path);
        }
    }
    static void Label(Graphics g,string text,int rgb,float x,float y,float w,float h,float size,bool center,bool bold)
    {
        using(var f=new Font("Microsoft YaHei UI",size,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel))
        using(var b=new SolidBrush(Ink(rgb)))
        using(var fmt=new StringFormat {Alignment=center?StringAlignment.Center:StringAlignment.Near,
                                      LineAlignment=StringAlignment.Center,FormatFlags=StringFormatFlags.NoWrap})
            g.DrawString(text,f,b,new RectangleF(x,y,w,h),fmt);
    }
    void Segments(Graphics g,int y,int start,int count,int active)
    {
        Round(g,0x10151f,18,y,280,36,9);
        float step=280f/count;
        for(int i=0;i<count;i++)
        {
            float x=18+step*i;
            bool on=active==i;
            if(on || over==start+i) Round(g,on?0x9bdeff:0x303c51,x+2,y+2,step-4,32,7);
            Label(g,start==10?Sizes[i]+"%":Speeds[i],on?0x102236:0xd2dce9,x,y,step,36,13,true,on);
        }
    }
    void DrawPanel(Graphics g)
    {
        g.Clear(Color.Transparent);
        g.ScaleTransform(dpi,dpi);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
        Round(g,0x455064,.5f,.5f,315,309,17);
        Round(g,0x1b2230,1.5f,1.5f,313,307,16);
        Label(g,"黑洞设置",0xf4f7ff,18,10,110,32,17,false,true);
        if(saveError) Label(g,"本次有效，未保存",0xffc286,132,10,132,32,12,false,false);
        if(over==1) Round(g,0x394359,268,11,30,30,8);
        using(var pen=new Pen(Ink(0xcbd8e8),1.6f))
        {
            g.DrawLine(pen,278,21,288,31);g.DrawLine(pen,288,21,278,31);
        }
        Label(g,"桌宠大小",0xdae5f4,18,50,210,26,14,false,false);
        Segments(g,81,10,3,Array.IndexOf(Sizes,Zoom));
        Label(g,"吸积盘转速",0xdae5f4,18,124,210,26,14,false,false);
        Segments(g,155,20,5,Scene.Rate);
        Label(g,"显示键盘",0xdae5f4,18,201,190,39,14,false,false);
        Round(g,Scene.Hidden?(over==30?0x738197:0x526178):(over==30?0xc7efff:0x9bdeff),254,209,44,24,12);
        using(var b=new SolidBrush(Ink(Scene.Hidden?0xf2f6ff:0x152337)))
            g.FillEllipse(b,Scene.Hidden?257:277,212,18,18);
        Round(g,over==31?0x384961:0x29364a,18,254,135,38,9);
        Round(g,over==32?0x523442:0x293140,163,254,135,38,9);
        Label(g,Scene.Paused?"恢复桌宠":"暂停桌宠",0xd9edff,18,254,135,38,14,true,false);
        Label(g,"退出",0xffbdba,163,254,135,38,14,true,false);
    }
    void PaintPanel(string file)
    {
        if(panel==IntPtr.Zero) return;
        int w=(int)Math.Ceiling(PanelW*dpi),h=(int)Math.Ceiling(PanelH*dpi);
        using(var image=new Bitmap(w,h,PixelFormat.Format32bppPArgb))
        {
            using(var g=Graphics.FromImage(image)) DrawPanel(g);
            if(file!=null) image.Save(file,ImageFormat.Png);
            var info=new Native.BitmapInfo {size=(uint)sizeof(Native.BitmapInfo),width=w,height=-h,planes=1,bits=32};
            IntPtr bits,context=Native.CreateCompatibleDC(IntPtr.Zero);
            IntPtr bmp=Native.CreateDIBSection(context,ref info,0,out bits,IntPtr.Zero,0);
            IntPtr before=Native.SelectObject(context,bmp);
            try
            {
                Native.Check(before!=IntPtr.Zero && bits!=IntPtr.Zero);
                var data=image.LockBits(new Rectangle(0,0,w,h),ImageLockMode.ReadOnly,PixelFormat.Format32bppPArgb);
                try { Native.Copy((void*)bits,(void*)data.Scan0,w*h*4); }
                finally {image.UnlockBits(data);}
                Native.Point size=new Native.Point(w,h),zero=new Native.Point();
                uint blend=0x01ff0000;
                Native.Check(Native.UpdateLayeredWindow(panel,IntPtr.Zero,IntPtr.Zero,ref size,context,ref zero,0,ref blend,2));
            }
            finally
            {
                Native.SelectObject(context,before);Native.DeleteObject(bmp);Native.DeleteDC(context);
            }
        }
    }
}
