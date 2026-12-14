"""Offline optical map and physical key layout. All coordinates are design pixels."""
from pathlib import Path
import math, struct, zlib
import numpy as np
from PIL import Image, ImageDraw, ImageFilter, ImageFont

PAD=18
W,H = 516,420+PAD
CX,CY,R = 258,134+PAD,60
SS = 4
BC = 1.5*math.sqrt(3)
def smooth(a,b,x):
    t = np.clip((x-a)/(b-a),0,1)
    return t*t*(3-2*t)

def lookup():
    # Null geodesics in Schwarzschild geometry. Length in Schwarzschild radii.
    # u = 1/r, u'' = 1.5*u*u - u, asymptotic observer at phi=0.
    b=np.linspace(0.002,15,10001)
    step=np.pi/540
    u=np.zeros_like(b)
    du=1/b
    table=np.zeros((1622,len(b)),np.float32)
    live=np.ones_like(b,dtype=bool)
    for i in range(1,len(table)):
        du+=step*.5*(1.5*u*u-u)
        u+=step*du
        du+=step*.5*(1.5*u*u-u)
        live &= (u>0)&(u<1)
        du[~live]=u[~live]=0
        table[i]=np.where(live,u,np.where(b<BC,2.,0.))
    def sample(angle,impact):
        a=angle/step
        b=(impact-.002)*(10000/14.998)
        ia=a.astype(np.int32)
        ib=np.clip(b.astype(np.int32),0,9999)
        fa=a-ia
        fb=b-ib
        return ((1-fa)*((1-fb)*table[ia,ib]+fb*table[ia,ib+1])+
                    fa*((1-fb)*table[ia+1,ib]+fb*table[ia+1,ib+1]))
    return sample

def texture(r,a):
    # Coherent, sheared filaments with a periodic azimuthal seam.
    rng=np.random.default_rng(834)
    def noise(rate,n):
        grid=rng.standard_normal((2048,n))
        x=(r*rate)%2046
        y=(a/(2*np.pi)+.092*r)*n
        i=np.floor(x).astype(int)
        j=np.floor(y).astype(int)
        p=smooth(0,1,x-i)
        q=smooth(0,1,y-j)
        return ((1-p)*((1-q)*grid[i,j%n]+q*grid[i,(j+1)%n])+
                    p*((1-q)*grid[i+1,j%n]+q*grid[i+1,(j+1)%n]))
    return np.exp(.27*noise(1.8,9)+.32*noise(6,15)+.37*noise(14,26)+.23*noise(38,55)
                    +.19*noise(85,140)+.14*noise(115,260))

SKY=268+PAD
ROWS=192
COLS=512

def plasma():
    # A periodic texture in disk coordinates, shared by direct and bent rays.
    row,col=np.mgrid[:ROWS,:COLS]
    r=2.94+row*(9.76-2.94)/(ROWS-1)
    a=2*np.pi*col/COLS
    n=np.log(texture(r,a))
    n=.5*n+.25*np.roll(n,1,axis=0)+.25*np.roll(n,-1,axis=0)
    f=.61*n+.50*np.sin(3*a+2.7*r)+.31*np.sin(8*a+4.8*r+.74*n)+.13*np.sin(27*a-7*r)
    for rc,ac,span in [(3.7,1.4,.41),(4.9,4.7,.5),(6.7,2.9,.35),(7.9,5.3,.53),(3.26,3.25,.28)]:
        da=(a-ac+np.pi)%(2*np.pi)-np.pi
        f+=2.3*np.exp(-(da/span)**2-((r-rc+.33*da)/.134)**2)
    return np.uint8(np.clip(255/(1+np.exp(-2.7*(f-.07))),0,255))

def orbits(trace,inc,tilt):
    # Invert the direct ray for a set of plasma clumps. Equal angle steps on
    # the disk project to very different distances across the foreground and rim.
    a=np.arange(1024)[None,:]*(2*np.pi/1024)
    r=3.38+((np.arange(24)[:,None]*13)%24)*.187
    x=np.cos(a)
    y=np.sin(inc)*np.sin(a)
    angle=np.arccos(np.cos(inc)*np.sin(a))
    low=np.zeros((24,1024))+.002
    high=np.full_like(low,14.)
    for _ in range(18):
        mid=(low+high)*.5
        near=trace(angle,mid)>1/r
        low,high=np.where(near,mid,low),np.where(near,high,mid)
    scale=R*mid/(BC*np.hypot(x,y))
    mx=(x*np.cos(tilt)-y*np.sin(tilt))*scale
    my=(y*np.cos(tilt)+x*np.sin(tilt))*scale
    return np.rint(64*np.stack((mx,my),-1)).astype('<i2').tobytes()

def sky():
    trace=lookup()
    s=3
    inc=np.deg2rad(15.2)
    tilt=np.deg2rad(-12)
    y,x=np.mgrid[0:SKY*s,0:W*s].astype(np.float32)/s+.5/s
    x-=CX
    y-=CY
    xx=x*np.cos(tilt)+y*np.sin(tilt)
    yy=y*np.cos(tilt)-x*np.sin(tilt)
    d=np.hypot(xx,yy)
    b=d*BC/R
    ca=xx/d
    sa=yy/d
    angle=np.arctan2(np.sin(inc),sa*np.cos(inc))
    lum=np.zeros_like(d)
    heat=np.zeros_like(d)
    occ=np.zeros_like(d)
    rayR=np.full_like(d,3.)
    rayA=np.arctan2(yy,xx)
    for order in (2,1,0):
        phi=angle+order*np.pi
        u=trace(phi,b)
        hit=(u>1/9.76)&(u<1/2.94)&((b>BC-.02)|(phi<2.9))
        r=1/u[hit]
        az=np.arctan2(np.cos(phi[hit])/np.cos(inc),np.sin(phi[hit])*ca[hit])
        g=np.sqrt(1-1.5/r)/(1+b[hit]*ca[hit]*np.cos(inc)/np.sqrt(2*r**3))
        # Subpixel radial strands. Azimuthal details are advected at run time.
        cloud=np.exp(.33*np.sin(25*r)+.22*np.sin(63*r)+.16*np.cos(142*r))
        fade=smooth(2.94,3.16,r)*smooth(9.76,7.6,r)
        energy=1.63*(3.8/r)**2.06*g**1.55*cloud
        edge=fade*(.99 if order==0 else .89)
        lum[hit]=(1-edge)*lum[hit]+energy*edge
        heat[hit]=(1-edge)*heat[hit]+(3.7/r)**.75*g**.78*edge
        rayR[hit]=np.where(edge>.055,r,rayR[hit])
        rayA[hit]=np.where(edge>.055,az,rayA[hit])
        if order==0:occ[hit]=edge
    # A connected opaque shadow on every wallpaper. The foreground disk lies
    # across it, while the photon ring has a separate, continuous emission term.
    ring=(np.exp(-np.abs(d-R)/.71)*3.55+.24*np.exp(-np.abs(d-R)/3.15))*(1-.23*ca)*(1-.85*occ)
    heat+=ring*.32
    def avg(a):
        return a.reshape(SKY,s,W,s).mean(axis=(1,3))
    def blur(radius):
        gray=Image.fromarray(np.uint8(np.minimum(avg(lum+ring),4)*63))
        return np.asarray(gray.filter(ImageFilter.GaussianBlur(radius)),np.float32)/63
    glow=sum(blur(k)*w for k,w in [(1.5,.18),(4.6,.17),(11,.16),(21,.20)])
    glow=np.repeat(np.repeat(glow,s,axis=0),s,axis=1)
    glow*=smooth(R-10,R+3,d)+.12*smooth(R-20,R,d)
    taper=smooth(CX-6,CX-37,np.abs(x))*smooth(CY-9,CY-32,-y)*smooth(127,101,y)
    # Dense inner region and a soft, continuous silhouette beyond the outer rim.
    shell=np.hypot(xx/228,yy/74)
    cover=np.maximum(smooth(R+57,R+19,d),smooth(1.11,.75,shell))
    cover=np.maximum(cover,.99*occ)*taper
    def expose(strength):
        light=lum*strength+ring*(.76+.18*strength)+glow*(.96+.04*strength)
        hot=np.clip(.94*heat+.175*light,0,1.85)
        def film(c):
            return avg(np.clip((1-np.exp(-light*c))**.80*taper,0,1))
        red=film(1.49)
        green=film(.285+.46*hot)
        blue=film(.069+.23*hot**1.65)
        alpha=np.maximum.reduce((red,green,blue,avg(cover)))
        return np.uint8(255*np.stack((blue,green,red,alpha),-1)+.5)
    low,high=expose(.13),expose(2.75)
    med=expose(1.05)
    mask=np.max(np.abs(high.astype(int)-low),axis=2)>=6
    # Store a compact lookup per visible pixel instead of a sequence of images.
    u=np.rint((rayA[1::s,1::s]/(2*np.pi)%1)*COLS).astype(int)%COLS
    v=np.rint(np.clip((rayR[1::s,1::s]-2.94)/6.82,0,1)*(ROWS-1)).astype(int)
    samples=np.stack((np.flatnonzero(mask),(v*COLS+u)[mask],
                      low.view('<u4')[:,:,0][mask],high.view('<u4')[:,:,0][mask]),1).astype('<u4')
    foreground=np.zeros((H,W),np.uint8)
    foreground[:SKY]=np.uint8(avg(occ*smooth(.05,.55,np.cos(angle)))*210)
    blob=struct.pack('<i',len(samples))+samples.tobytes()+plasma().tobytes()+orbits(trace,inc,tilt)+foreground.tobytes()
    rgba=med[:,:,[2,1,0,3]].copy()
    rgba[:,:,:3]=np.minimum(255,rgba[:,:,:3].astype(float)*255/np.maximum(1,rgba[:,:,3:]))
    return Image.fromarray(rgba),blob

def layout():
    """Set-1 make codes. Extended keys use bit 8, Pause has its own E1 slot."""
    out=[]
    def key(c,x,y,t,w=1,h=1,kind=0):
        out.append((c,x,y,w,h,t,kind))
    def row(x,y,seq,kind=0):
        for item in seq:
            c,t=item[:2]
            w=item[2] if len(item)>2 else 1
            k=item[3] if len(item)>3 else kind
            key(c,x,y,t,w,1,k)
            x+=w
    row(0,0,[(1,'Esc',1,2)]+list(zip(range(2,14),'1234567890-='))+[(14,'←',2,1)])
    row(0,1,[(15,'Tab',1.5,1)]+list(zip(range(16,28),'QWERTYUIOP[]'))+[(43,chr(92),1.5)])
    row(0,2,[(58,'Caps',1.75,1)]+list(zip(range(30,41),"ASDFGHJKL;'"))+[(28,'Enter',2.25,2)])
    row(0,3,[(42,'Shift',2.25,1)]+list(zip(range(44,54),'ZXCVBNM,./'))+[(54,'Shift',1.75,1),(328,'↑',1,2)])
    row(0,4,[(29,'Ctrl',1.25),(347,'Win',1.25),(56,'Alt',1.25),(57,'',6.25,0),
             (312,'Alt'),(285,'Ctrl'),(331,'←',1,2),(336,'↓',1,2),(333,'→',1,2)],1)
    assert len(out)==len({k[0] for k in out})==63
    return out

def aliases():
    # Physical Set-1 slots absent from the 60% board share a matching cap.
    num={82:11,79:2,80:3,81:4,75:5,76:6,77:7,71:8,72:9,73:10,
         83:52,284:28,309:53,55:9,74:12,78:13,69:1}
    fn=dict(zip([*range(59,69),87,88],range(2,14)))
    nav={41:1,348:347,349:285,311:14,70:15,581:1,
         338:15,339:14,327:331,335:333,329:328,337:336}
    result={**num,**fn,**nav}
    assert len(result)==41
    return result

def keyboard(escape_only=False):
    s=SS
    def box(x,y,w,h):
        return (round(x*s),round(y*s),round((x+w)*s)-1,round((y+h)*s)-1)
    def rr(draw,rect,r,fill,edge=None,l=1):
        draw.rounded_rectangle(box(*rect),round(r*s),fill,edge,width=round(l*s))
    def clear():
        return Image.new('RGBA',(W*s,H*s))
    body=clear()
    pen=ImageDraw.Draw(body)
    rr(pen,(91,298,334,111),11,'#040813b0')
    body=body.filter(ImageFilter.GaussianBlur(5*s))
    pen=ImageDraw.Draw(body)
    rr(pen,(87,294,342,114),11,'#111727','#0c1222',1.1)
    rr(pen,(87,292,342,114),11,'#394053','#6c7b95',.9)
    rr(pen,(87.6,291,340.8,113),10.4,'#242c3e','#96a5ba',1)
    rr(pen,(90,293.3,336,108),9,'#192135','#364056',.85)
    rr(pen,(92,294.7,332,105),7,'#111727','#0d1424')
    colors=[('#e3e9f2','#8190a6','#b9c6d8','#222b43','#758297','#ffffff'),
            ('#56657e','#293247','#404e67','#f5f8ff','#303949','#8a9bb1'),
            ('#8dceee','#427799','#609bbb','#0d304f','#4a7492','#c8edff')]
    keys=[]
    for code,col,line,units,rows,label,palette in layout():
        x=93.75+col*22
        y=296+line*20.5
        w=units*22-1.55
        h=rows*20.5-1.45
        rr(pen,(x,y+.7,w,h),3.45,'#080e1d')
        rr(pen,(x+2,y+2,w-4,h-5),2.5,'#212b40')
        rr(pen,(x+w/2-3,y+h/2-3,6,6),1.3,'#374057')
        cap=clear()
        a=ImageDraw.Draw(cap)
        top,foot,edge,ink,outline,highlight=colors[palette]
        rr(a,(x,y,w,h),3.2,foot,outline,.5)
        rr(a,(x+.27,y+.04,w-.54,h-1.8),3,edge)
        rr(a,(x+.85,y+.03,w-1.70,h-3.15),2.85,highlight)
        rr(a,(x+1.08,y+.62,w-2.16,h-3.95),2.52,top)
        if label:
            size={1:10.3,2:8.35,3:7.55,4:8,5:8}.get(len(label),8)
            if label in '←↑↓→↵≡':size=12
            f=ImageFont.truetype('C:/Windows/Fonts/seguisb.ttf',round(s*size))
            a.text((round((x+w/2)*s),round((y+(h-3.5)/2-.6)*s)),label,font=f,fill=ink,anchor='mm')
        else:
            rr(a,(x+w/2-7,y+11,14,.85),.4,'#9caec3')
        left,upper=math.floor(x)-1,math.floor(y)-1
        right,bottom=math.ceil(x+w)+1,math.ceil(y+h)+1
        sprite=cap.crop(tuple(s*i for i in (left,upper,right,bottom)))
        if escape_only and code==1:
            return sprite
        keys.append((code,left,upper,sprite.resize((right-left,bottom-upper),Image.Resampling.LANCZOS)))
    art=Image.new("RGBA",(W,H))
    art.alpha_composite(body.resize((W,H),Image.Resampling.LANCZOS),(0,PAD))
    return art,[(code,x,y+PAD,cap) for code,x,y,cap in keys]

def pack():
    base,keys=keyboard()
    disk,optical=sky()
    base.alpha_composite(disk)
    def pixels(im):
        rgba=np.asarray(im.convert('RGBa'))
        return rgba[:,:,[2,1,0,3]].tobytes()
    data=bytearray(struct.pack('<6i',W,H,CX,CY,R,len(keys)))
    data+=pixels(base)
    for code,x,y,cap in keys:
        data+=struct.pack('<5i',code,x,y,*cap.size)
        data+=pixels(cap)

    extra=aliases()
    data+=struct.pack('<i',len(extra))
    for a,b in extra.items():
        data+=struct.pack('<ii',a,b)
    data+=optical
    Path('scene.bin').write_bytes(zlib.compress(data,9)[2:-4])
    icon=Image.new('RGBA',(146,146))
    icon.alpha_composite(disk.crop((CX-73,CY-73,CX+73,CY+73)))
    icon.save('horizon.ico',sizes=[(16,16),(24,24),(32,32),(48,48),(64,64),(128,128)])
if __name__=='__main__':
    pack()
