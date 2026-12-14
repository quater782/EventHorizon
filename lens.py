"""Project orbiting key material through the same Schwarzschild solver as the disk."""
import math, zlib, struct
from pathlib import Path
import numpy as np
from art import R, BC, lookup, smooth

def lens():
    trace=lookup()
    inc=math.radians(15.2)
    tilt=math.radians(-12)
    # Sixteen ranges of angular momentum on each side. Sample the winding path
    # including a margin at the endpoints for the front and back of the key.
    leading=np.r_[np.linspace(.04,1.09,16),np.linspace(2.34,3.11,16)]
    # Preserve every original caustic. Sixteen additional azimuths reach
    # the front edge and the upper left/right arcs using the same solver.
    leading=np.r_[leading, np.linspace(-.98,-.18,4), np.linspace(1.19,2.24,8), np.linspace(3.32,4.13,4)]
    times=np.arange(-32,289)/256.
    tracks=[]
    for lane,start in enumerate(leading):
        v=np.linspace(-.35,1.18,2049)
        a=start-(start+1.5*np.pi+.53*np.cos(lane*2.4))*v
        screen=np.unwrap(np.arctan2(np.sin(inc)*np.sin(a),np.cos(a)))
        z0,z1=np.interp([0,1],v,screen)
        # Redistribute time so the far image travels smoothly across the upper rim.
        clock=.47*v+.53*(screen-z0)/(z1-z0)
        az=np.interp(times,clock,a)
        x=np.cos(az)
        y=np.sin(inc)*np.sin(az)
        psi=np.arccos(np.sin(az)*np.cos(inc))
        outer=8.64+.64*np.sin(lane*3.89+.5)
        r=np.clip(outer-(outer-1.05)*times+.78*np.sin(lane*2.4)*np.sin(np.pi*times),1.006,10.14)
        nx=(x*np.cos(tilt)-y*np.sin(tilt))/np.hypot(x,y)
        ny=(x*np.sin(tilt)+y*np.cos(tilt))/np.hypot(x,y)
        points=[]
        for order,angle in enumerate((psi,2*np.pi-psi)):
            lo=np.full_like(r,.002)
            hi=np.full_like(r,14.5)
            for _ in range(20):
                b=(lo+hi)*.5
                near=trace(angle,b)>1/r
                lo,hi=np.where(near,b,lo),np.where(near,hi,b)
            radius=(1 if order==0 else -1)*b*R/BC
            if order==0:
                # Smooth the last few projected pixels into the centre of the shadow.
                radius*=smooth(1.012,.93,times)
            points.extend((radius*nx,radius*ny))
        points.append(smooth(-.03,.995,-np.sin(az)))
        tracks.append(np.stack(points,axis=1))
    return np.stack(tracks).astype('<f4')

if __name__=='__main__':
    data=lens()
    Path('lens.bin').write_bytes(zlib.compress(data.tobytes(),9)[2:-4])
    for i in (0,7,15,16,24,31):
        print(i,np.round(data[i,32::32,:2],1).tolist())
