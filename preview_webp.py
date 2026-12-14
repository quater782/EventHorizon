"""Daily motion in the 0.1x setting. Export 15 samples/s from the 30 Hz renderer. Only needs Python and Pillow for encoding."""
import os
from pathlib import Path
import subprocess
from tempfile import TemporaryDirectory
from PIL import Image

base = Path(__file__).resolve().parent
out = base / 'evidence' / 'current'
out.mkdir(parents=True, exist_ok=True)
cc = Path(os.environ['WINDIR']) / 'Microsoft.NET' / 'Framework64' / 'v4.0.30319' / 'csc.exe'
helper = """
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
class Loop
{
    static unsafe void Main(string[] args)
    {
        using(var pet=new Pet())
        using(var stream=File.Create("loop.dat"))
        {
            pet.Open(true);
            var data=new byte[516*438*4];
            var sc=pet.Scene;
            sc.Clear();sc.ResetPhase();sc.Rate=1;sc.Seed(5391);
            int[] scans={37,30,16,31,44,18,30,25,38,24,50,37,38};
            using(var source=new Bitmap(516,438,516*4,PixelFormat.Format32bppPArgb,(System.IntPtr)pet.Bits))
            using(var frame=new Bitmap(516,438,PixelFormat.Format32bppArgb))
            using(var g=Graphics.FromImage(frame))
            for(int i=0;i<480;i++)
            {
                double now=i*Pet.Period;
                int k=i==9?0:i>=100 && i<=144 && (i-100)%4==0?1+(i-100)/4:-1;
                if(k>=0){sc.Make(scans[k],0,0xe5,now);sc.Make(scans[k],1,0xe5,now);}
                pet.Present(now,false);
                if(i%2!=0)continue;
                g.Clear(Color.FromArgb(15,20,32));
                g.DrawImageUnscaled(source,0,0);g.Flush();
                if(i==120 || i==144 || i==204 || i==246 || i==300)
                    frame.Save(Path.Combine(args[0],"daily-"+i+".png"),ImageFormat.Png);
                var b=frame.LockBits(new Rectangle(0,0,516,438),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
                try { System.Runtime.InteropServices.Marshal.Copy(b.Scan0,data,0,data.Length); }
                finally { frame.UnlockBits(b); }
                stream.Write(data,0,data.Length);
            }
            if(sc.Active || sc.Captures!=0)System.Environment.ExitCode=1;
        }
    }
}
"""
with TemporaryDirectory(dir=out) as tmp:
    folder=Path(tmp)
    (folder/'Loop.cs').write_text(helper,encoding='utf-8')
    src='Native Scene Orbit Motion Arc Speed Escape Resize Settings Check Pet Probe Preview'.split()
    args=[cc,'/nologo','/unsafe+','/optimize+','/target:winexe','/platform:x64','/main:Loop',
          '/out:Loop.exe','/r:System.Drawing.dll','/resource:'+str(base/'scene.bin')+',scene',
          '/resource:'+str(base/'lens.bin')+',lens','/resource:'+str(base/'escape.bin')+',escape','Loop.cs',*[base/(s+'.cs') for s in src]]
    for cmd in (args,[folder/'Loop.exe',out]):
        subprocess.run(cmd,cwd=folder,timeout=190,check=True,creationflags=subprocess.CREATE_NO_WINDOW)
    count=240
    size=(516,438)
    def frames():
        with (folder/'loop.dat').open('rb') as f:
            for _ in range(count):
                yield Image.frombytes('RGBA',size,f.read(516*438*4),'raw','BGRA')
    seq=frames()
    dt=[round((i+1)*1000/15)-round(i*1000/15) for i in range(count)]
    dest=out/'daily.webp'
    next(seq).save(dest,format='WEBP',save_all=True,append_images=list(seq),
                   duration=dt,loop=0,quality=86,method=3)
    with Image.open(dest) as clip:
        assert clip.n_frames==count and clip.size==size and clip.info['loop']==0
        total=0
        for i in range(count):
            clip.seek(i)
            clip.load()
            total+=clip.info['duration']
        assert total==16000
        print('verified loop',clip.n_frames,clip.size,total,dest.stat().st_size)
