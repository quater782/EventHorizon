"""Map any radius and azimuth to the primary and secondary images of the disk."""
from pathlib import Path
import zlib
import numpy as np
from art import R, BC, lookup, keyboard
import struct


def lens():
    trace=lookup()
    inc,tilt=np.deg2rad([15.2,-12])
    a=np.arange(257)[None,:]*(2*np.pi/256)
    r=1+np.arange(73)[:,None]/8
    x=np.cos(a)
    y=np.sin(inc)*np.sin(a)
    psi=np.arccos(np.cos(inc)*np.sin(a))
    result=[]
    for side,angle in [(1,psi),(-1,2*np.pi-psi)]:
        lo=np.full((73,257),.002)
        hi=np.full_like(lo,14.5)
        for _ in range(20):
            b=(lo+hi)*.5
            near=trace(angle,b)>1/r
            lo,hi=np.where(near,b,lo),np.where(near,hi,b)
        rho=side*R*b/(BC*np.hypot(x,y))
        result.extend([(x*np.cos(tilt)-y*np.sin(tilt))*rho,
                       (x*np.sin(tilt)+y*np.cos(tilt))*rho])
    data=np.stack(result,axis=2)
    assert np.max(np.abs(data))<300
    data[:,-1]=data[:,0]
    return np.rint(data*64).astype('<i2')


if __name__=='__main__':
    grid=lens()
    # Keep the original high-resolution master just for the enlarged Esc.
    key=keyboard(escape_only=True)
    pixels=np.asarray(key.convert("RGBa"))[:,:,[2,1,0,3]].tobytes()
    payload=grid.tobytes()+struct.pack('<ii',*key.size)+pixels
    Path('escape.bin').write_bytes(zlib.compress(payload,9)[2:-4])
    print('projection grid',grid.shape)
