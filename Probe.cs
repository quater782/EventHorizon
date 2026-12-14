using System;
using System.IO;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;

internal sealed unsafe class Probe
{
    // Test data consists exclusively of synthetic make codes and timings.
    static readonly int[] Pattern={30,18,21,50,22,35,49,36,17,37,24,38,19,33,34,31,
        2,3,20,16,25,32,47,48,46,45,44,23,26,39,51,52};
    readonly List<double> starts=new List<double>(1024);
    readonly List<double> frames=new List<double>(1024);
    readonly List<double> costs=new List<double>(1024);
    readonly List<double> pending=new List<double>(128);
    readonly List<double> latencies=new List<double>(2048);
    int events,ended,complete,maxActive,minFrames=int.MaxValue;
    internal void Begin(int n){ events++; maxActive=Math.Max(maxActive,n); }
    internal void First(double t){ pending.Add(t); }
    internal void Frame(double start,double end)
    {
        starts.Add(start); frames.Add(end); costs.Add(end-start);
        foreach(double t in pending) latencies.Add(end-t);
        pending.Clear();
    }
    internal bool FullSingle { get {return complete==1;} }
    int paired,central,stages;
    static int incomplete;
    internal void End(int n,int mask)
    {
        ended++;
        minFrames=Math.Min(n,minFrames);
        if((mask&8)!=0) paired++;
        if((mask&32)!=0) central++;
        if(mask==63) stages++;
        if(mask==63 && n>=110) complete++;
    }
    static void Require(bool pass,string what)
    {
        if(!pass) throw new InvalidOperationException(what);
    }
    static string Summary(List<double> data)
    {
        if(data.Count==0) return "none";
        double[] a=data.ToArray();
        Array.Sort(a);
        return string.Format("p50={0:F3} p95={1:F3} p99={2:F3} max={3:F3}",
            a[(int)Math.Ceiling(a.Length*.50)-1],a[(int)Math.Ceiling(a.Length*.95)-1],
            a[(int)Math.Ceiling(a.Length*.99)-1],a[a.Length-1]);
    }
    static double Cpu()
    {
        long st,ex,k,u;
        Native.Check(Native.GetProcessTimes(Native.GetCurrentProcess(),out st,out ex,out k,out u));
        return (k+u)*.0001;
    }
    static string Memory()
    {
        var m=new Native.Memory {Size=(uint)sizeof(Native.Memory)};
        Native.Check(Native.K32GetProcessMemoryInfo(Native.GetCurrentProcess(),ref m,m.Size));
        return string.Format("working_MiB={0:F2} peak_working_MiB={1:F2} private_MiB={2:F2}",
            m.Working.ToUInt64()/1048576.0,m.Peak.ToUInt64()/1048576.0,m.Private.ToUInt64()/1048576.0);
    }
    static string Power()
    {
        Native.Power p;
        if(!Native.GetSystemPowerStatus(out p)) return "power=unknown";
        return string.Format("ACLineStatus={0} BatteryFlag={1} BatteryPercent={2} SystemStatusFlag={3}",
            p.AC,p.Flags,p.Percent,p.Saver);
    }
    static void CheckOrbit(Pet p,TextWriter report)
    {
        Scene s=p.Scene;
        var unique=new HashSet<Scene.Cap>();
        foreach(var cap in s.Map) if(cap!=null) unique.Add(cap);
        Require(unique.Count==63,"physical cap count");
        int[] num={82,79,80,81,75,76,77,71,72,73,83,284,309,55,74,78,69};
        int[] main={11,2,3,4,5,6,7,8,9,10,52,28,53,9,12,13,1};
        for(int i=0;i<num.Length;i++)
            Require(s.Map[num[i]]!=null && s.Map[num[i]]==s.Map[main[i]],"numpad alias "+i);
        report.WriteLine("visible_caps=63 numpad_aliases=17/17");
        int w=s.Width,h=s.Height;
        var first=new uint[w*h];
        int minAlpha=255,changedMin=int.MaxValue,margin=999;
        s.ResetPhase();
        for(int frame=0;frame<=360;frame++)
        {
            p.Present(frame*48000.0/360,false);
            if(frame==0) fixed(uint* ptr=first) Native.Copy(ptr,p.Bits,first.Length*4);
            int changed=0;
            for(int y=0;y<h;y++)
            for(int x=0;x<w;x++)
            {
                int offset=y*w+x;
                uint color=p.Bits[offset];
                if(y>=s.KeyboardTop-10 || frame==360)
                    Require(color==first[offset],"loop or keyboard mismatch");
                if(y>=s.KeyboardTop-10) continue;
                int dx=x-s.Cx,dy=y-s.Cy,alpha=(int)(color>>24);
                if(dx*dx+dy*dy<=76*76) minAlpha=Math.Min(minAlpha,alpha);
                if(alpha>=16) margin=Math.Min(margin,Math.Min(Math.Min(x,w-1-x),y));
                if(Math.Abs((int)(color>>8&255)-(int)(first[offset]>>8&255))>=15) changed++;
            }
            if(frame>0 && frame<360) changedMin=Math.Min(changedMin,changed);
        }
        report.WriteLine("orbit_cycle_ms=48000 orbit_samples=360 min_core_alpha={0} min_changed_green15_vs_first={1} top_and_side_margin_px={2} loop_and_keyboard=OK",
                          minAlpha,changedMin,margin);
        Require(minAlpha==255 && changedMin>=1000 && margin>=8,"coverage and motion");
    }
    static void CheckLayout(Pet p)
    {
        int seen=0;
        Scene s=p.Scene;
        foreach(var key in s.Map) if(key!=null) seen++;
        Require(seen==104 && Scene.Position(0x1e,0,0xe5)==30 &&
            Scene.Position(28,2,13)==284 && Scene.Position(28,0,13)==28 &&
            Scene.Position(0x1d,2,17)==285 && Scene.Position(0x1d,0,17)==29 &&
            Scene.Position(0x48,0,38)==72 && Scene.Position(0x48,2,38)==328 &&
            Scene.Position(0x45,2,144)==69 && Scene.Position(29,4,19)==581 &&
            Scene.Position(55,2,44)==311 && Scene.Position(30,1,0)==-1 &&
            Scene.Position(255,0,0)==-1 && Scene.Position(42,2,255)==-1,"scan mapping");
        Require(s.Control(443,s.KeyboardTop+13)==1 && s.Control(470,s.KeyboardTop+13)==2 && s.Control(90,345)==0,"controls");
        p.Toggle(); s.Make(30,0,0,0);
        Require(!s.Active && s.Paused,"pause");
        p.Toggle();
        p.Schedule(Pet.Now,true);
        uint[] clean=new uint[s.Width*s.Height];
        fixed(uint* ptr=clean) Native.Copy(ptr,p.Bits,clean.Length*4);
        // Verify each physical socket independently. The 104 full trajectories
        // then share a single disk clock, including keys that share one cap.
        double now=1000;
        for(int slot=0;slot<s.Map.Length;slot++)
        {
            var k=s.Map[slot];
            if(k==null) continue;
            s.Make(slot==581?29:slot&255,slot==581?4:(slot&256)>>7,0,now);
            p.Present(now,false);
            int pixel=(k.Y+k.H/2)*s.Width+k.X+k.W/2;
            Require(p.Bits[pixel]!=clean[pixel],"first-frame displacement "+slot);
            s.Clear();
            s.Make(30,1,0,now+1);
            Require(!s.Active,"break should be ignored");
        }
        var probe=new Probe();
        s.Test=probe;
        for(int slot=0;slot<s.Map.Length;slot++)
            if(s.Map[slot]!=null) s.Make(slot==581?29:slot&255,slot==581?4:(slot&256)>>7,0,now);
        for(int i=0;i<=139;i++) p.Present(now+i*Pet.Period,false);
        Require(!s.Active,"all positions restored");
        Require(probe.events==104 && probe.complete==104,"all-key flight stages "+probe.complete);
        for(int i=s.Width*(s.KeyboardTop-9);i<clean.Length;i++) Require(clean[i]==p.Bits[i],"keyboard contamination");
        s.Test=null;
        s.Clear();
    }
    static void CheckStall(Pet p,TextWriter report)
    {
        var s=p.Scene;
        var probe=new Probe();
        s.Clear(); s.Seed(513); s.Test=probe;
        double time=0;
        for(int i=0;i<32;i++) s.Make(Pattern[i],0,0xe5,time);
        for(int i=0;i<150;i++)
        {
            if(i>0) time+=i==26 || i==127 ? 515.576 : Pet.Period;
            if(i==26) s.Make(37,0,0xe5,time);
            p.Present(time,false);
            if(i==26) Require(probe.pending.Count==33,"new hit delayed by stall");
        }
        Require(probe.ended==32 && probe.complete==32,"old flight lost during injected stalls");
        for(int i=0;i<19;i++) p.Present(time+=Pet.Period,false);
        Require(!s.Active && probe.complete==33,"new hit lost during stall");
        report.WriteLine("fixed_clock_gaps_ms=515.576,515.576 flights=33 complete=33 fresh_painted_on_return=OK");
        s.Test=null; s.Clear(); s.ResetPhase();
    }
    static void FirstFrame(Pet p,TextWriter report)
    {
        var obs=new Probe();
        p.Scene.Test=obs;
        for(int i=0;i<30;i++)
        {
            // No active flights. The independent disk timer must not delay a fresh make.
            p.Scene.Clear();
            p.Schedule(Pet.Now,true);
            double now=Pet.Now;
            p.Scene.Make(Pattern[i],0,0xe5,now);
            p.Schedule(Pet.Now,true);
            Require(obs.latencies.Count==i+1,"fresh key waited for the disk");
        }
        p.Scene.Clear();
        p.Scene.Test=null;
        p.Schedule(Pet.Now,true);
        report.WriteLine("first_after_clear_hidden_ms n=30 "+Summary(obs.latencies));
        using(var file=File.CreateText("evidence/current/first.csv"))
        {
            file.WriteLine("ms");
            foreach(double t in obs.latencies) file.WriteLine("{0:F6}",t);
        }
    }
    void Bench(Pet p,TextWriter report,string name,int count,double rate,bool same,bool submit)
    {
        p.Scene.Test=this;
        long idle0,k0,u0,idle1,k1,u1; Native.GetSystemTimes(out idle0,out k0,out u0);
        double start=Pet.Now, firstCpu=Cpu();
        int issued=0;
        double until=count==0?start+3000:0;
        // A deterministic, non-periodic stream avoids bias from 30 Hz phase locking.
        double due=start;
        var random=new Random(57719);
        bool burst=name=="slowDial" || name=="irregular" || name=="typing" || name=="size75" || name=="hiddenKeys50";
        for(;;)
        {
            p.Pump();
            double now=Pet.Now;
            if(now-start>35000) throw new TimeoutException(name);
            if(count==0 && now>=until) break;
            while(issued<count && now>=due)
            {
                int code=same?30:Pattern[issued%Pattern.Length];
                p.Scene.Make(code,0,0xe5,Pet.Now);
                p.Scene.Make(code,1,0xe5,Pet.Now);
                issued++;
                due+=burst ? 2+random.NextDouble()*2*(1000/rate-2) : 1000/rate;
            }
            double wake=p.Schedule(Pet.Now,submit);
            if(count>0 && issued==count && !p.Scene.Active) break;
            if(issued<count) wake=Math.Min(wake,due);
            if(count==0) wake=Math.Min(until,wake);
            p.Wait(wake);
        }
        double span=Pet.Now-start, cpu=Cpu()-firstCpu;
        Native.GetSystemTimes(out idle1,out k1,out u1);
        p.Scene.Test=null;
        report.WriteLine("\n[{0}] ms={1:F2} requested_rate={2:F1}/s submit_hidden={3}",name,span,rate,submit);
        report.WriteLine("system_total_busy_pct={0:F1}",100-100.0*(idle1-idle0)/Math.Max(1,k1-k0+u1-u0));
        report.WriteLine("cpu_ms={0:F2} cpu_one_core_pct={1:F3} cpu_machine_pct={2:F3} {3}",
            cpu,cpu*100/span,cpu*100/span/Environment.ProcessorCount,Memory());
        if(count==0)
        {
            Require(frames.Count>=2,"idle orbit stopped");
            report.WriteLine("idle_frames={0} idle_fps={1:F3} render_ms {2}",frames.Count,(frames.Count-1)*1000.0/(frames[frames.Count-1]-frames[0]),Summary(costs));
            return;
        }
        List<double> delta=new List<double>();
        int longFrames=0;
        for(int i=1;i<frames.Count;i++)
        {
            delta.Add(frames[i]-frames[i-1]);
            if(delta[i-1]>50) longFrames++;
        }
        report.WriteLine("events={0} first={1} ended={2} complete={3} peak_concurrent={4} min_samples={5}",
            events,latencies.Count,ended,complete,maxActive,minFrames);
        report.WriteLine("paired_images={0} central_infall={1} all_motion_stages={2}",paired,central,stages);
        report.WriteLine("frames={0} fps={1:F3} intervals_gt_50ms={2}",frames.Count,
            (frames.Count-1)*1000.0/(frames[frames.Count-1]-frames[0]),longFrames);
        report.WriteLine("frame_interval_ms "+Summary(delta));
        report.WriteLine("render_ms "+Summary(costs));
        report.WriteLine("make_to_first_render_end_ms "+Summary(latencies));
        using(var csv=File.CreateText(Path.Combine("evidence/current",name+"-frames.csv")))
        {
            csv.WriteLine("start_ms,end_ms");
            for(int i=0;i<frames.Count;i++) csv.WriteLine("{0:F6},{1:F6}",starts[i]-start,frames[i]-start);
        }
        using(var csv=File.CreateText(Path.Combine("evidence/current",name+"-latency.csv")))
        {
            csv.WriteLine("synthetic_to_first_render_end_ms");
            foreach(double v in latencies) csv.WriteLine("{0:F6}",v);
        }
        if(events!=count || latencies.Count!=count || ended!=count || complete!=count) incomplete++;
    }
    internal static void Run(Pet p,bool full)
    {
        Thread.CurrentThread.CurrentCulture=CultureInfo.InvariantCulture;
        Directory.CreateDirectory("evidence/current");
        p.CheckOptions();
        p.Scene.Seed(7521);
        if(full)
        {
            using(var report=File.CreateText("evidence/current/metrics.txt"))
            {
                report.AutoFlush=true;
                report.WriteLine("{0:o} logical_processors={1} high_resolution_timer={2}",DateTimeOffset.Now,Environment.ProcessorCount,p.Precise);
                report.WriteLine("hidden_layered_window=OK raw_input_register_unregister=OK noactivate_style_and_handler=OK");
                report.WriteLine(Power());
                CheckOrbit(p,report);
                CheckLayout(p);
                CheckStall(p,report);
                report.WriteLine("synthetic_all_keys=104/104 make_break_E0_E1_pause_restore=OK");
                report.WriteLine("windows_playback_scheduling="+p.BeginPlayback());
                FirstFrame(p,report);
                GC.Collect(); GC.WaitForPendingFinalizers();
                new Probe().Bench(p,report,"idle",0,0,false,true);
                new Probe().Bench(p,report,"offscreen",360,45,false,false);
                new Probe().Bench(p,report,"hidden",480,60,false,true);
                new Probe().Bench(p,report,"repeat",360,60,true,true);
                new Probe().Bench(p,report,"irregular",240,24,false,true);
                new Probe().Bench(p,report,"typing",42,6,false,true);
                p.Scene.Rate=1;
                new Probe().Bench(p,report,"slowDial",42,6,false,true);
                p.Scene.Rate=2;
                p.Resize(75,true);
                new Probe().Bench(p,report,"size75",24,6,false,true);
                p.Resize(50,false);
                new Probe().Bench(p,report,"hiddenKeys50",24,6,false,true);
                p.Resize(100,true);
                report.WriteLine(Power());
                p.EndPlayback();
                report.WriteLine("incomplete_groups="+incomplete);
                report.WriteLine("Synthetic makes only. No visible desktop, display scanout, GPU or wattage measurement.");
            }
        }
        Preview.Export(p);
        Require(incomplete==0,"full frame coverage; see evidence/current/metrics.txt");
    }
}
