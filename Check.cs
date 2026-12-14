using System;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using System.Collections.Generic;

internal sealed unsafe partial class Pet
{
    static void Verify(bool ok,string label)
    {
        if(!ok) throw new InvalidOperationException(label);
    }
    void PanelClick(int x,int y)
    {
        var here=new IntPtr(((int)(y*dpi)<<16)+(int)(x*dpi));
        Handle(panel,0x201,IntPtr.Zero,here);
        Handle(panel,0x202,IntPtr.Zero,here);
    }
    internal void CheckOptions()
    {
        const string dir="evidence/current/";
        if(!testing) throw new InvalidOperationException("Only hidden checks");
        using(var log=File.CreateText(dir+"options.txt"))
        {
            MaintainOrder(Now);
            Verify((Native.GetWindowLong(Window,-20)&Styles)==Styles,"initial topmost");
            Native.Check(Native.SetWindowPos(Window,new IntPtr(-2),0,0,0,0,PinFlags));
            Verify((Native.GetWindowLong(Window,-20)&Topmost)==0,"hidden demotion");
            Verify(orderChanged,"z-order event");
            MaintainOrder(Now);
            Verify(!Native.IsWindowVisible(Window) && (Native.GetWindowLong(Window,-20)&Styles)==Styles &&
                Native.GetForegroundWindow()!=Window,"topmost recovery without activation");
            log.WriteLine("hidden TOPMOST / external demotion / restore / NOACTIVATE OK");
            Handle(Window,0x205,IntPtr.Zero,IntPtr.Zero);
            Verify(panel!=IntPtr.Zero && !Native.IsWindowVisible(panel) &&
                (Native.GetWindowLong(panel,-20)&Styles)==Styles &&
                Handle(panel,0x21,IntPtr.Zero,IntPtr.Zero).ToInt32()==3,"hidden nonactivating panel");
            PaintPanel(dir+"settings.png");
            log.WriteLine("hidden WM_RBUTTONUP / panel NOACTIVATE / settings drawing OK");
            Scene.Clear();
            for(int i=0;i<3;i++)
            {
                PanelClick(62+i*92,99);
                for(int j=0;j<2;j++)
                {
                    Verify(Zoom==Sizes[i] && Scene.Hidden==(j==1),"size or keyboard switch");
                    Present(0,true);
                    Native.Rect r;
                    Verify(Native.GetWindowRect(Window,out r) && r.Right-r.Left==W && r.Bottom-r.Top==H,"layered size");
                    Verify((Native.GetWindowLong(Window,-20)&Styles)==Styles &&
                        (Native.GetWindowLong(panel,-20)&Styles)==Styles,"topmost after resize");
                    int centerX=Scene.Cx*Zoom/100,centerY=Scene.Cy*Zoom/100;
                    Verify((Bits[centerY*Scene.Width+centerX]>>24)==255,"opaque centre");
                    Verify(!Scene.Hidden || Scene.Control(443,322)==0,"hidden controls");
                    using(var image=new Bitmap(W,H,4*Scene.Width,PixelFormat.Format32bppPArgb,(IntPtr)Bits))
                        image.Save(dir+"size-"+Zoom+(Scene.Hidden?"-hidden":"")+".png",ImageFormat.Png);
                    log.WriteLine("size={0}% keyboard={1} pixels={2}x{3} centre=OK",Zoom,!Scene.Hidden,W,H);
                    PanelClick(270,220);
                }
            }
            PanelClick(45,99);
            PanelClick(264,225);
            Verify(Scene.Hidden,"hide");
            Scene.Seed(906);
            Scene.Make(37,0,0xe5,1);
            Present(1,false);
            int dots=0;
            for(int y=249;y<Scene.CompactHeight;y++)
            for(int x=0;x<W;x++) if((Bits[y*Scene.Width+x]>>24)>220)dots++;
            Verify(dots>100 && Scene.Active,"hidden launches");
            Scene.Clear();
            for(int j=0;j<5;j++)
            {
                PanelClick(44+j*56,170);
                Scene.ResetPhase();
                Present(0,true);
                Present(1000,true);
                Verify(Scene.Rate==j && Math.Abs(Scene.PhaseTime-1000*Scene.Rates[j])<.001,"speed");
                double phase=Scene.PhaseTime;
                PanelClick(44+((j+1)%5)*56,170);
                Verify(phase==Scene.PhaseTime,"phase discontinuity");
                log.WriteLine("speed={0}x phase_after_1s_ms={1}",Scene.Rates[j],phase);
            }
            PanelClick(44,170);
            Verify(double.IsInfinity(Schedule(Now,true)),"stopped disk timer");
            PanelClick(144,170);
            PanelClick(162,95);
            SaveSettings(dir+"roundtrip.ini");
            Resize(100,true); Scene.Rate=4;
            LoadSettings(dir+"roundtrip.ini");
            Verify(Zoom==75 && Scene.Rate==2 && Scene.Hidden,"roundtrip");
            PanelClick(70,270);
            Verify(Scene.Paused,"pause via hidden panel");
            PanelClick(70,270);
            Verify(!Scene.Paused,"resume");
            PanelClick(270,225);
            PanelClick(45,95);
            PanelClick(280,25);
            Verify(!Scene.Hidden && Zoom==100 && panel==IntPtr.Zero && !Native.IsWindowVisible(Window),"restore");
            Scene.ResetPhase();
            Scene.CheckSpeed(log);
            Scene.CheckSync(Bits,log);
            Scene.Clear(); Scene.ResetPhase();
            MaintainOrder(Now);
            Verify((Native.GetWindowLong(Window,-20)&Styles)==Styles,"initial topmost");
            Native.Check(Native.SetWindowPos(Window,new IntPtr(-2),0,0,0,0,PinFlags));
            Verify((Native.GetWindowLong(Window,-20)&Topmost)==0,"hidden demotion");
            Verify(orderChanged,"z-order event");
            MaintainOrder(Now);
            Verify(!Native.IsWindowVisible(Window) && (Native.GetWindowLong(Window,-20)&Styles)==Styles &&
                Native.GetForegroundWindow()!=Window,"topmost recovery without activation");
            log.WriteLine("hidden TOPMOST / external demotion / restore / NOACTIVATE OK");
            Handle(Window,0x205,IntPtr.Zero,IntPtr.Zero);
            PanelClick(230,270);
            Verify(done,"panel exit");
            done=false;
            ClosePanel();
            log.WriteLine("hidden launch / stop timer / persistence / pause / resume / close / exit OK");
        }
    }
}

internal sealed unsafe partial class Scene
{
    internal void CheckSync(uint* dst,TextWriter log)
    {
        Clear(); ResetPhase(); Seed(209);
        Rate=2;
        Make(37,0,0xe5,0);
        var f=flights[0];
        double now=f.Join*1000;
        FlightTime(ref f,now);
        double elapsed=0;
        foreach(int rate in new int[]{2,4,0,3,1})
        {
            Rate=rate;
            double prev=f.Drop;
            for(int i=0;i<6;i++)
            {
                now+=Pet.Period;
                elapsed+=Pet.Period*Rates[rate]/.25;
                double phase=FlightTime(ref f,now)-f.Join*1000;
                if(Math.Abs(phase-elapsed)>.00001) throw new InvalidOperationException("rate jump");
            }
            if(rate==0 && f.Drop<=prev) throw new InvalidOperationException("radial infall");
            log.WriteLine("rate={0}x unwrapped_optical_time_ms={1:F3} stopped_fall={2:F3}",Rates[rate],elapsed,f.Drop);
        }
        Clear(); Seed(610);
        Rate=1;
        Make(37,0,0xe5,0);
        var slow=new Probe();Test=slow;
        for(int i=0;i<360;i++) Draw(dst,i*Pet.Period);
        if(Active || !slow.FullSingle) throw new InvalidOperationException("0.1x incomplete");
        Test=null;
        log.WriteLine("0.1x full lens path / paired images / centre OK");
        Rate=2;
        Clear();
        Make(37,0,0xe5,0);
        var entry=flights[0];
        entry.Lane=16*321*5;
        entry.Join=.86;
        flights[0]=entry;
        Test=new Probe();
        DrawFlights(dst,859);
        DrawFlights(dst,924);
        if((flights[0].Stages&2)==0 || flights[0].Offset!=0)
            throw new InvalidOperationException("missed outer rim after a long frame");
        Test=null;
        log.WriteLine("65ms entry gap / outer rim sampled / optical clock unchanged OK");
        foreach(int scan in new int[]{30,38})
        {
            Clear();
            for(int i=0;i<12;i++){
                Make(scan,0,0,i*87); Make(scan,1,0,i*87+1);
                Relax(i*87+47);
            }
            double left=366-Warp(130,366,1030,0).Y;
            double right=366-Warp(403,366,1030,0).Y;
            if((scan==30?left-right:right-left)<24) throw new InvalidOperationException("local bend");
            log.WriteLine("local impulse side={0} left_rise_px={1:F2} right_rise_px={2:F2}",scan==30?"left":"right",left,right);
        }
        Clear();
        for(int i=0;i<12;i++)
        {
            Make(35,0,0,i*87); Make(35,1,0,i*87+1);
            Relax(i*87+47);
        }
        double peak=0;
        for(int x=89;x<428;x++) peak=Math.Max(peak,366-Warp(x,366,1030,0).Y);
        int width=0;
        for(int x=89;x<428;x++)
            if(366-Warp(x,366,1030,0).Y>=peak*.5) width++;
        log.WriteLine("centre repeat peak_px={0:F2} half_height_width_px={1}",peak,width);
        Clear();
        double maxSlope=0,maxTurn=0;
        for(int frame=0;frame<120;frame++)
        {
            double time=frame*Pet.Period;
            if(frame%2==0)
            {
                int code=new int[]{16,42,37,21,45,38,30,18,24,47,35}[(frame/2)%11];
                Make(code,0,0xe5,time); Make(code,1,0xe5,time);
            }
            UpdateSpeed(time,false);
            Relax(time);
            for(int x=89;x<430;x++)
                for(int y=310;y<430;y+=20)
                    {
                        double h=Warp(x,y,time,0).Y;
                        maxSlope=Math.Max(maxSlope,Math.Abs(h-Warp(x-1,y,time,0).Y));
                        if(x%4==0 && x>=92 && x<=424)
                        {
                            double left=Math.Atan((h-Warp(x-4,y,time,0).Y)*.25);
                            double right=Math.Atan((Warp(x+4,y,time,0).Y-h)*.25);
                            maxTurn=Math.Max(maxTurn,Math.Abs(right-left)*180/Math.PI);
                        }
                    }
        }
        log.WriteLine("alternating keys maximum neighbouring vertical step px={0:F3}",maxSlope);
        log.WriteLine("alternating keys max_turn_deg_per_4px={0:F3}",maxTurn);
        if(peak<48 || width<245 || width>315) throw new InvalidOperationException("keyboard peak or width");
        if(maxSlope>.65 || maxTurn>2) throw new InvalidOperationException("discontinuous keyboard edge");
        var gates=new HashSet<int>();
        for(int i=0;i<60;i++)
        {
            int prev=gate;
            ChoosePull();
            if(gate==prev) throw new InvalidOperationException("capture repeated");
            gates.Add(gate);
        }
        if(gates.Count!=10) throw new InvalidOperationException("gate coverage");
        log.WriteLine("capture sectors=10/10 adjacent repeats=0");
        Clear(); ResetPhase();
    }
    internal void CheckSpeed(TextWriter log)
    {
        Seed(4041);
        Clear();
        for(int i=0;i<100;i++) Make(37,0,0xe5,i*28);
        if(Captures!=0) throw new InvalidOperationException("OS repeat charged");
        Clear();
        var lanes=new HashSet<int>();
        int prior=-1, left=0, right=0;
        double spacing=1000,px=0,py=0;
        var angles=new HashSet<int>();
        int[] samples={3,7,11,12,15,17};
        double[] amounts=new double[samples.Length];
        for(int k=0;k<samples.Length;k++)
        {
            Clear();
            int rate=samples[k];
            for(int t=0;t<3000;t+=10)
            {
                if(t*rate/1000!=(t+10)*rate/1000)
                {
                    Make(37,0,0xe5,t);Make(37,1,0xe5,t+1);
                }
                UpdateSpeed(t,false);
            }
            if(Captures!=0)throw new InvalidOperationException("premature trigger");
            amounts[k]=Heat;
            log.WriteLine("fresh_taps/s={0} warp={1:F3}",rate,Heat);
        }
        for(int j=1;j<amounts.Length;j++)
            if(amounts[j]<=amounts[j-1]) throw new InvalidOperationException("response curve");
        if(amounts[3]<.98 || amounts[5]<1.36) throw new InvalidOperationException("insufficient overdrive");
        Clear();
        for(int i=0;i<30;i++) {Make(37,0,0xe5,i*32);Make(37,1,0xe5,i*32+1);}
        if(Captures!=0) throw new InvalidOperationException("brief burst");
        Clear();
        for(int i=0;i<30;i++) {Make(37,0,0xe5,(i/3)*150);Make(37,1,0xe5,(i/3)*150+1);}
        if(Captures!=0) throw new InvalidOperationException("simultaneous chord");
        Clear();
        for(int i=0;i<240;i++)
        {
            Make(37,0,0xe5,i*55);Make(37,1,0xe5,i*55+1);
            var f=flights[i];
            if(prior==f.Lane) throw new InvalidOperationException("duplicate adjacent lane");
            if(prior!=-1) spacing=Math.Min(spacing,Math.Sqrt((f.JoinX-px)*(f.JoinX-px)+(f.JoinY-py)*(f.JoinY-py)));
            px=f.JoinX;py=f.JoinY;
            angles.Add((int)(px/52));
            prior=f.Lane;
            lanes.Add(f.Lane);
            if(f.JoinX<Cx) left++; else right++;
            if(i==25 && Captures!=0 || i==26 && Captures!=1 || i==100 && Captures!=1)
                throw new InvalidOperationException("threshold/cooldown");
        }
        log.WriteLine("minimum_adjacent_spacing_px={0:F2} horizontal_bins={1}/10",spacing,angles.Count);
        if(lanes.Count<42 || left<75 || right<75 || spacing<57.99 || angles.Count<9 || Captures!=2) throw new InvalidOperationException("distribution/cooldown");
        log.WriteLine("same_switch_taps=240 lanes={0}/48 left={1} right={2} adjacent_repeat=0 trigger_on_27th=OK short_burst_rejected=OK chords_rejected=OK cooldown=OK",lanes.Count,left,right);
        Clear(); ShowBoard(false);
        for(int i=0;i<40;i++){ Make(37,0,0xe5,i*53);Make(37,1,0xe5,i*53+1); }
        if(Captures!=0) throw new InvalidOperationException("hidden trigger");
        ShowBoard(true);
        log.WriteLine("100 held makes and 40 hidden fast taps did not activate the board effect");
    }
}
