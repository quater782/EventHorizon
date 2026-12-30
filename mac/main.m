#import <Cocoa/Cocoa.h>
#import <CoreGraphics/CoreGraphics.h>
#import <ScreenCaptureKit/ScreenCaptureKit.h>
#import <CoreMedia/CoreMedia.h>
#import <CoreVideo/CoreVideo.h>
#include <time.h>
#include <sys/resource.h>
#include <math.h>
#include <stdint.h>

extern int eh_init(int);
extern int eh_key(int,int,double);
extern void eh_options(int,int,int,double);
extern int eh_frame(uint32_t*,double,int,int,double,double,int);
extern int eh_slide(uint32_t*);
extern int eh_patch_age(double);
extern int eh_button(int,int);
extern int eh_count(int);
extern void eh_view(double,double,double,int,int);
extern void eh_drag(int,double,double,int,double*,double*,double*);
extern void eh_tap(int,int,double);
extern int eh_surface(int,int,int);
extern void eh_clear(void);
extern void eh_size(int);
extern void eh_patch(uint32_t*,int,int,int,int,int);
extern int eh_audio(int,uint8_t*,int);

enum { TOP=60,W=516,H=438+TOP,SKY=299+TOP,CY=152+TOP,COMPACT=SKY+5 };
static const int sizes[]={100,75,50,40,33,25,20},pitches[]={5,15,40,90},rolls[]={0,-12,-16,0};
#define ITEMS(a) (sizeof(a)/sizeof(*a))
static uint32_t pixels[W*H];
static CGContextRef canvas;
static double now(void) { return clock_gettime_nsec_np(CLOCK_UPTIME_RAW)/1e6; }
static double viewAngle(double x,double initial) { return isfinite(x) && fabs(x)<=180?x:initial; }
static BOOL saveFrame(NSString *file) {
    CGImageRef img=CGBitmapContextCreateImage(canvas);
    NSBitmapImageRep *rep=[[NSBitmapImageRep alloc] initWithCGImage:img];
    NSData *png=[rep representationUsingType:NSBitmapImageFileTypePNG properties:@{}];
    BOOL ok=[png writeToFile:file atomically:YES];
    CGImageRelease(img);
    return ok;
}

// Only use tight scheduling for the visible 30 Hz compositor. Background
// visibility checks can be coalesced. No busy-waiting or high-power assertion.
static dispatch_source_t ticker(double seconds,dispatch_queue_t queue,dispatch_block_t draw) {
    BOOL live=seconds<=1./30;
    uint64_t dt=(uint64_t)llround(seconds*NSEC_PER_SEC);
    dispatch_source_t timer=dispatch_source_create(DISPATCH_SOURCE_TYPE_TIMER,0,
        live?DISPATCH_TIMER_STRICT:0,queue);
    dispatch_source_set_timer(timer,dispatch_time(DISPATCH_TIME_NOW,dt),dt,
        live?700000:dt/10);
    dispatch_source_set_event_handler(timer,draw);
    dispatch_resume(timer);
    return timer;
}
static int compareMs(const void *a,const void *b){
    double x=*(const double*)a,y=*(const double*)b;
    return (x>y)-(x<y);
}
static int bench(void) {
    if(!eh_init(1)) return 2;
    eh_options(2,0,0,0);
    static const int pattern[]={0,40,14,6,18,123,76,83,49,36,38,31};
    enum { sampleCount=1681 };
    double total=0, first=0, costs[sampleCount];
    for(int i=0;i<sampleCount;i++) {
        double t=i*(1000.0/30),a=now();
        if(i<120) for(int k=0;k<2;k++) {
            int code=pattern[(2*i+k)%12];
            eh_key(code,0,t); eh_key(code,1,t);
        }
        eh_frame(pixels,t,-1,-1,0,0,0);
        double dt=now()-a;
        if(!i) first=dt;
        total+=dt;
        int j=i;
        while(j && costs[j-1]>dt){costs[j]=costs[j-1];j--;}
        costs[j]=dt;
        if(i==45 && !saveFrame(@"typing.png")) return 3;
        if(i==sampleCount-6 && !saveFrame(@"idle.png")) return 3;
    }
    printf("Offscreen synthetic 30 Hz timeline, 60 makes/s, %d frames\n",sampleCount);
    printf("starts=%d first=%d complete=%d cold_frame_ms=%.3f mean_ms=%.3f p95_ms=%.3f p99_ms=%.3f\n",
           eh_count(0),eh_count(1),eh_count(2),first,total/sampleCount,costs[sampleCount*95/100],costs[sampleCount*99/100]);
    if(eh_count(0)!=240 || eh_count(1)!=240 || eh_count(2)!=240) return 4;
    eh_clear();
    // A paced run in addition to the accelerated timeline. Measure the
    // renderer, not the desktop or display server. Keep this out of production.
    static double tick[241],firstDraw[42];
    __block int frames=0;
    double cpu=clock()/(double)CLOCKS_PER_SEC,begin=now();
    dispatch_queue_t queue=dispatch_queue_create("EventHorizon.test",DISPATCH_QUEUE_SERIAL);
    dispatch_semaphore_t done=dispatch_semaphore_create(0);
    dispatch_source_t clockSource=ticker(1./30,queue,^{
        if(frames>=241)return;
        int n=frames++;
        double frame=now(),at=frame-begin+sampleCount*(1000.0/30);
        BOOL make=n<210 && n%5==0;
        if(make){
            int key=pattern[(n/5)%12];
            eh_key(key,0,at);eh_key(key,1,at);
        }
        eh_frame(pixels,at,-1,-1,0,0,0);
        tick[n]=now();
        if(make) firstDraw[n/5]=tick[n]-frame;
        if(n==240)dispatch_semaphore_signal(done);
    });
    long timeout=dispatch_semaphore_wait(done,dispatch_time(DISPATCH_TIME_NOW,25*NSEC_PER_SEC));
    dispatch_source_cancel(clockSource);
    dispatch_sync(queue,^{});
    if(timeout || frames!=241)return 13;
    double elapsed=tick[240]-begin;
    double impact=(clock()/(double)CLOCKS_PER_SEC-cpu)/(.001*elapsed);
    struct rusage usage;
    getrusage(RUSAGE_SELF,&usage);
    printf("paced renderer only, 42 synthetic makes: fps=%.3f one_core_pct=%.2f peak_rss_MiB=%.2f\n",
        240000./(tick[240]-tick[0]),100*impact,usage.ru_maxrss/1048576.);
    for(int i=0;i<240;i++)tick[i]=tick[i+1]-tick[i];
    qsort(tick,240,sizeof(double),compareMs);
    qsort(firstDraw,42,sizeof(double),compareMs);
    printf("interval_ms p50=%.3f p95=%.3f p99=%.3f; same-frame make_to_draw_ms p50=%.3f p95=%.3f p99=%.3f\n",
        tick[119],tick[227],tick[237],firstDraw[20],firstDraw[39],firstDraw[41]);
    eh_clear();
    double worst=0,base=sampleCount*(1000.0/30)+elapsed+200;
    for(int i=0;i<60;i++) {
        double a=now();
        eh_view(4+i,2*i-50,0,1,i==59?2:1);
        eh_frame(pixels,base+i*33,-1,-1,0,0,0);
        worst=fmax(worst,now()-a);
    }
    for(int i=0;i<22;i++) eh_frame(pixels,base+2000+i*33,-1,-1,0,0,0);
    if(!saveFrame(@"orbit.png") || !eh_surface(258,CY,0)) return 6;
    uint32_t *test=malloc(256*144*4);
    for(int k=0;k<256*144;k++) test[k]=(k%16<8)?0xff204076:0xffbb8b33;
    eh_patch(test,256,144,256,0,0);free(test);
    eh_tap(263,TOP+125,base+3000);
    eh_frame(pixels,base+3300,-1,-1,0,0,0);
    if(!saveFrame(@"lens.png")) return 7;
    // Exercise the interactive camera and lens together without requesting
    // screen capture. The same source pixels must never cross the shadow.
    uint32_t stripe[104*60];
    double elev,tilt,head;
    eh_size(40);
    eh_drag(0,0,0,0,&elev,&tilt,&head);
    int underside=0;
    for(int n=0;n<144;n++){
        for(int j=0;j<104*60;j++)stripe[j]=(j+n)%24<12?0xff207c97:0xffffd786;
        eh_patch(stripe,104,60,104,0,0);
        eh_drag(1,0,360./144/.49,0,&elev,&tilt,&head);
        if(elev< -10)underside++;
        eh_frame(pixels,base+3333+n*1000./30,-1,-1,0,0,0);
        if((pixels[CY*W+258]>>24)!=255)return 14;
    }
    eh_drag(2,0,0,0,&elev,&tilt,&head);
    if(!underside || fabs(elev-63)>.001 || fabs(tilt-68)>.001)return 15;
    eh_view(15,-12,0,1,3);
    for(int j=0;j<64;j++)eh_frame(pixels,base+8133+j*1000./30,-1,-1,0,0,0);
    printf("full screen-space turn with 144 moving synthetic backgrounds, continuous preset and opaque centre OK\n");
    // The interleaved projection must update the background without
    // advancing the disk or uncovering any pixel of the shadow.
    eh_frame(pixels,base+10290,-1,-1,0,0,1);
    uint32_t previous[W*SKY];memcpy(previous,pixels,sizeof previous);
    for(int n=0;n<12;n++){
        eh_patch(stripe,104,60,104,n%2?3:-3,0);
        if(!eh_slide(pixels))return 16;
        int changedPixels=0;
        for(int i=0;i<W*SKY;i++)if(pixels[i]!=previous[i]){
            int dx=i%W-258,dy=i/W-CY;
            if(dx*dx+dy*dy<59*59)return 17;
            changedPixels++;
        }
        if(changedPixels<500)return 18;
        memcpy(previous,pixels,sizeof previous);
    }
    if(eh_patch_age(400) || !eh_slide(pixels) || (pixels[CY*W+258]>>24)!=255)return 20;
    eh_patch(NULL,0,0,0,0,0);
    if(eh_slide(pixels))return 19;
    printf("12 intermediate lens passes, offset source, fixed horizon and release OK\n");
    eh_frame(pixels,base+10300,-1,-1,.51,1,0);
    if(!saveFrame(@"eject.png"))return 7;
    if(eh_audio(0,NULL,0)!=0) return 8;
    for(int i=1;i<=4;i++){
        int len=eh_audio(i,NULL,0);
        if(len<128) return 8;
        uint8_t *p=malloc(len);
        if(eh_audio(i,p,len)!=len || memcmp(p,"RIFF",4)) return 8;
        free(p);
    }
    printf("60 interactive angles, max_ms=%.3f; synthetic lens, gesture, white exit, PCM x4 OK\n",worst);
    return 0;
}

static CFMachPortRef tap;
static CFRunLoopSourceRef events;
static bool paused,hidden,typingOnly,avoid,glass,verify;
static int rate=2,zoom=33,palette,noise;
static double pitch=15,roll=-12,bearing;
static double lastMake=-INFINITY;
static bool changed;
static void requestFrame(void);
static CGEventRef keyEvent(CGEventTapProxy proxy,CGEventType type,CGEventRef ev,void *ctx) {
    if(type==kCGEventTapDisabledByTimeout || type==kCGEventTapDisabledByUserInput) {
        if(tap && !paused) CGEventTapEnable(tap,true);
        return ev;
    }
    if(!paused) {
        int code=(int)CGEventGetIntegerValueField(ev,kCGKeyboardEventKeycode);
        int up=type==kCGEventFlagsChanged ?
            !CGEventSourceKeyState(kCGEventSourceStateCombinedSessionState,(CGKeyCode)code) : type==kCGEventKeyUp;
        double t=now();
        if(eh_key(code,up,t)) {
            lastMake=t;
            requestFrame();
        }
    }
    return ev;
}
static void updateListening(void) {
    if(tap) {
        CFRunLoopRemoveSource(CFRunLoopGetMain(),events,kCFRunLoopCommonModes);
        CFRelease(events); CFMachPortInvalidate(tap); CFRelease(tap); tap=NULL;
    }
    if(verify || paused || !CGPreflightListenEventAccess()) return;
    tap=CGEventTapCreate(kCGSessionEventTap,kCGHeadInsertEventTap,kCGEventTapOptionListenOnly,
        CGEventMaskBit(kCGEventKeyDown)|CGEventMaskBit(kCGEventKeyUp)|CGEventMaskBit(kCGEventFlagsChanged),
        keyEvent,NULL);
    if(tap) {
        events=CFMachPortCreateRunLoopSource(NULL,tap,0);
        CFRunLoopAddSource(CFRunLoopGetMain(),events,kCFRunLoopCommonModes);
        CGEventTapEnable(tap,true);
    }
}

static NSSound *sound;
static void playNoise(void) {
    [sound stop];sound=nil;
    if(verify || !noise || paused)return;
    int len=eh_audio(noise,NULL,0);
    if(len<=0){noise=0;return;}
    NSMutableData *data=[NSMutableData dataWithLength:len];
    eh_audio(noise,data.mutableBytes,len);
    sound=[[NSSound alloc] initWithData:data];sound.loops=YES;
    if(![sound play]){sound=nil;noise=0;}
}

@interface PetView : NSView <SCStreamOutput,SCStreamDelegate>
@property(nonatomic,strong) NSStatusItem *status;
@property(nonatomic,strong) dispatch_source_t timer;
@property(nonatomic,strong) SCStream *stream;
@property(nonatomic) NSUInteger generation;
@property(nonatomic) BOOL starting,glassError;
@property(nonatomic) NSRect sourceFrame;
@property(nonatomic) int activeButton,lastHover;
@property(nonatomic) CGDirectDisplayID sourceDisplay;
@property(nonatomic) BOOL updating,fastGlass,pendingMove;
@property(nonatomic) NSPoint panOrigin;
@property(nonatomic) NSRect activeFrame,patchFrame;
@property(nonatomic,assign) CVPixelBufferRef patch;
@property(nonatomic) double patchTime,lastMove;
@property(nonatomic) double permissionCheck,phaseTime,closed,white,lastDraw,interval;
@property(nonatomic) BOOL active,away,concealed,stowed,press,moved,turn,rollDrag;
@property(nonatomic) NSPoint anchor,origin;
- (void)refresh:(id)timer;
@end
static __weak PetView *pet;
static void requestFrame(void) {
    // Wake a sleeping panel without rendering in the event tap.
    if(!changed){
        changed=true;
        dispatch_async(dispatch_get_main_queue(),^{ if(changed && !pet.active) [pet refresh:nil]; });
    }
}

@implementation PetView
- (BOOL)acceptsFirstMouse:(NSEvent*)e {return YES;}
- (void)drawRect:(NSRect)dirty {
    CGImageRef full=CGBitmapContextCreateImage(canvas);
    CGImageRef img=CGImageCreateWithImageInRect(full,CGRectMake(0,0,W,hidden?COMPACT:H));
    CGContextRef c=NSGraphicsContext.currentContext.CGContext;
    CGContextSetBlendMode(c,kCGBlendModeCopy);
    CGContextSetInterpolationQuality(c,kCGInterpolationHigh);
    CGContextDrawImage(c,self.bounds,img);
    CGImageRelease(img);CGImageRelease(full);
}
- (NSPoint)local {
    NSPoint p=[self convertPoint:self.window.mouseLocationOutsideOfEventStream fromView:nil];
    return NSMakePoint(floor(p.x*W/self.bounds.size.width),
        floor((self.bounds.size.height-p.y)*(hidden?COMPACT:H)/self.bounds.size.height));
}
- (void)releasePatch {
    if(_patch){CVPixelBufferRelease(_patch);_patch=NULL;}
}
- (BOOL)panning:(double)t {
    return glass && !paused && _press && _moved && !_turn && !_concealed && t-_lastMove<90;
}
- (void)project:(CVPixelBufferRef)b from:(NSRect)frame {
    if(!b || NSIsEmptyRect(frame) || CVPixelBufferLockBaseAddress(b,kCVPixelBufferLock_ReadOnly))return;
    int w=(int)CVPixelBufferGetWidth(b),h=(int)CVPixelBufferGetHeight(b);
    NSRect rect=self.window.frame;
    int dx=(int)lrint((NSMinX(rect)-NSMinX(frame))*w/NSWidth(frame));
    int dy=(int)lrint((NSMaxY(frame)-NSMaxY(rect))*h*W/(NSWidth(frame)*SKY));
    eh_patch(CVPixelBufferGetBaseAddress(b),w,h,(int)(CVPixelBufferGetBytesPerRow(b)/4),dx,dy);
    CVPixelBufferUnlockBaseAddress(b,kCVPixelBufferLock_ReadOnly);
}
- (void)stopGlass {
    [self releasePatch];
    _generation++;_starting=_updating=NO;
    SCStream *old=_stream;_stream=nil;
    if(old) [old stopCaptureWithCompletionHandler:^(NSError *err){}];
    eh_patch(NULL,0,0,0,0,0);
}
- (void)glassFailed {
    [self stopGlass];
    glass=false;_glassError=YES;changed=true;
    [NSUserDefaults.standardUserDefaults setBool:NO forKey:@"glass"];
}
- (void)stream:(SCStream*)stream didStopWithError:(NSError*)error {
    dispatch_async(dispatch_get_main_queue(),^{if(stream==self.stream)[self glassFailed];});
}
- (void)stream:(SCStream*)stream didOutputSampleBuffer:(CMSampleBufferRef)sample ofType:(SCStreamOutputType)type {
    if(!glass || paused || _stowed || _concealed || stream!=_stream || type!=SCStreamOutputTypeScreen ||
       !CMSampleBufferIsValid(sample))return;
    CFArrayRef list=CMSampleBufferGetSampleAttachmentsArray(sample,false);
    if(!list || !CFArrayGetCount(list))return;
    NSDictionary *meta=(__bridge NSDictionary*)CFArrayGetValueAtIndex(list,0);
    if([meta[SCStreamFrameInfoStatus] intValue]!=SCFrameStatusComplete)return;
    CVPixelBufferRef b=CMSampleBufferGetImageBuffer(sample);
    if(!b || CVPixelBufferGetPixelFormatType(b)!=kCVPixelFormatType_32BGRA)return;
    double t=now();
    [self releasePatch];
    if([self panning:t]){
        // One fresh source only. Apply the latest origin at presentation.
        _patch=CVPixelBufferRetain(b);_patchFrame=_activeFrame;_patchTime=t;
    }else {eh_patch_age(-1);[self project:b from:_activeFrame];}
    changed=true;
}
- (void)glassUpdate {
    BOOL need=glass && !paused && !verify && !_concealed;
    if(!need){if(_starting || _stream)[self stopGlass];return;}
    if(_starting || _updating)return;
    NSRect rect=self.window.frame;
    NSScreen *screen=self.window.screen;
    if(!screen)return;
    CGDirectDisplayID display=[screen.deviceDescription[@"NSScreenNumber"] unsignedIntValue];
    BOOL fast=[self panning:now()];
    if(_stream && display==_sourceDisplay && NSEqualRects(_sourceFrame,rect) && _fastGlass==fast)return;
    if(!_stream && !CGPreflightScreenCaptureAccess()){[self glassFailed];return;}
    CGFloat s=rect.size.width/W;
    CGRect source=CGRectMake(NSMinX(rect)-NSMinX(screen.frame),NSMaxY(screen.frame)-NSMaxY(rect),s*W,s*SKY);
    source=CGRectIntersection(source,CGRectMake(0,0,NSWidth(screen.frame),NSHeight(screen.frame)));
    if(CGRectIsEmpty(source)){[self stopGlass];return;}
    CGFloat scale=MIN(1.,s*screen.backingScaleFactor);
    SCStreamConfiguration *config=[SCStreamConfiguration new];
    config.sourceRect=source;
    config.width=2*floor(W*scale/2);config.height=2*floor(SKY*scale/2);
    config.pixelFormat=kCVPixelFormatType_32BGRA;
    config.showsCursor=NO;config.capturesAudio=NO;config.queueDepth=3;
    config.minimumFrameInterval=CMTimeMake(1,fast?60:30);
    _sourceFrame=rect;_fastGlass=fast;
    // Keep the excluded stream running during both orbit and translation.
    // Coalesce a busy drag to the newest rectangle, never enqueue all moves.
    if(_stream && _sourceDisplay==display){
        _updating=YES;
        SCStream *current=_stream;
        [current updateConfiguration:config completionHandler:^(NSError *error){
            dispatch_async(dispatch_get_main_queue(),^{
                if(self.stream!=current)return;
                self.updating=NO;
                if(error)[self glassFailed];
                else self.activeFrame=rect;
            });
        }];
        return;
    }
    if(_stream){
        SCStream *previous=_stream;_stream=nil;
        [previous stopCaptureWithCompletionHandler:^(NSError *error){}];
    }
    [self releasePatch];_activeFrame=rect;
    _sourceDisplay=display;_starting=YES;
    NSUInteger idn=++_generation;
    [SCShareableContent getShareableContentExcludingDesktopWindows:NO onScreenWindowsOnly:NO
        completionHandler:^(SCShareableContent *contents,NSError *error){
        dispatch_async(dispatch_get_main_queue(),^{
            if(self.generation!=idn || !glass)return;
            SCDisplay *found=nil;SCRunningApplication *me=nil;
            for(SCDisplay *d in contents.displays)if(d.displayID==display)found=d;
            for(SCRunningApplication *a in contents.applications)if(a.processID==NSProcessInfo.processInfo.processIdentifier)me=a;
            if(!found || !me || error){[self glassFailed];return;}
            SCContentFilter *filter=[[SCContentFilter alloc] initWithDisplay:found excludingApplications:@[me] exceptingWindows:@[]];
            SCStream *st=[[SCStream alloc] initWithFilter:filter configuration:config delegate:self];
            self.stream=st;
            NSError *err=nil;
            if(![st addStreamOutput:self type:SCStreamOutputTypeScreen sampleHandlerQueue:dispatch_get_main_queue() error:&err]){
                [self glassFailed];return;
            }
            [st startCaptureWithCompletionHandler:^(NSError *err){
                dispatch_async(dispatch_get_main_queue(),^{
                    if(self.stream!=st)return;
                    self.starting=NO;
                    if(err)[self glassFailed];
                });
            }];
        });
    }];
}
- (void)timing:(double)dt {
    if(verify || dt==_interval)return;
    if(_timer)dispatch_source_cancel(_timer);
    _interval=dt;
    __weak PetView *weakSelf=self;
    _timer=ticker(dt,dispatch_get_main_queue(),^{
        PetView *view=weakSelf;
        [view refresh:view.timer];
    });
}
- (void)refresh:(id)timer {
    double t=now();
    if(_pendingMove){[self.window setFrameOrigin:_panOrigin];_pendingMove=NO;changed=true;}
    if(!verify && !paused && !tap && t>_permissionCheck) { _permissionCheck=t+3000;updateListening(); }
    NSPoint p=self.local;
    int x=p.x,y=p.y;
    if(avoid) _away=eh_surface(x,y,_away?ceil(300./zoom):0);
    else _away=NO;
    BOOL hide=!_press && (_away || (typingOnly && t-lastMake>=2000));
    if(!_phaseTime){
        _phaseTime=t;_concealed=hide;_closed=hide?1:0;
    }
    double dt=MAX(0,t-_phaseTime),before=_closed;
    _phaseTime=t;
    _closed=_concealed?MIN(1,_closed+dt/860):MAX(0,_closed-dt/700);
    _white=_concealed?MAX(0,_white-dt/140):MIN(1,_white+dt/140);
    if(_concealed!=hide){
        _concealed=hide;changed=true;
        if(hide && !_closed)_white=0;
        if(!hide && _closed==1)_white=1;
    }
    BOOL transition=hide?_closed<1:_closed>0;
    [self glassUpdate];
    BOOL pan=[self panning:t] && !transition;
    if(_patch){
        BOOL usable=!hide && !paused && glass && eh_patch_age(t-_patchTime);
        if(usable)[self project:_patch from:_patchFrame];
        if(!pan || !usable)[self releasePatch];
    }
    if(pan && t-_lastDraw<24 && eh_slide(pixels)){
        self.needsDisplay=YES;
        return;
    }
    if(hide && !transition){
        if(!_stowed){
            _stowed=YES;self.window.ignoresMouseEvents=YES;
            if(!verify)[self.window orderOut:nil];
        }
        // Input during a long hover must not accumulate a queue of stale launches.
        if(_active || changed){eh_clear();_active=NO;}
        [self timing:avoid && (!typingOnly || t-lastMake<2000)?1./30:.50];
        changed=false;
        return;
    }
    BOOL hit=(unsigned)x<W && (unsigned)y<(hidden?COMPACT:H) && (pixels[y*W+x]>>24)>32;
    if(glass && hit && y<TOP+245 && !eh_surface(x,y,0))hit=NO;
    BOOL pass=avoid || hide || (!hit && !_press);
    if(self.window.ignoresMouseEvents!=pass)self.window.ignoresMouseEvents=pass;
    int hover=hidden?0:eh_button(x,y);
    if(!hover && !hidden && hit && y>TOP+240) hover=3;
    if(!pan && !transition && !_stowed && before==_closed && !changed && !_active &&
       (paused || rate==0) && hover==_lastHover && timer){
        [self timing:avoid || (glass && !paused) || _press?1./30:.08];
        return;
    }
    _lastHover=hover;
    changed=false;
    _active=eh_frame(pixels,t,x,y,_closed,_white,pan);
    _lastDraw=t;
    self.needsDisplay=YES;
    if(_stowed){
        _stowed=NO;
        if(!verify)[self.window orderFrontRegardless];
    }
    [self timing:pan?1./60:1./30];
}
- (void)save {
    if(verify)return;
    NSUserDefaults *d=NSUserDefaults.standardUserDefaults;
    [d setInteger:zoom forKey:@"zoom"];[d setInteger:rate forKey:@"rate"];
    [d setDouble:pitch forKey:@"pitch"];[d setDouble:roll forKey:@"roll"];[d setDouble:bearing forKey:@"bearing"];
    [d setInteger:palette forKey:@"palette"];[d setInteger:noise forKey:@"noise"];
    [d setBool:hidden forKey:@"hideKeyboard"];[d setBool:avoid forKey:@"avoid"];
    [d setBool:typingOnly forKey:@"typing"];[d setBool:glass forKey:@"glass"];
}
- (void)options {
    NSRect r=self.window.frame;
    CGFloat s=zoom/100.0;
    NSRect area=(self.window.screen?:NSScreen.mainScreen).visibleFrame;
    CGFloat w=round(W*s),h=round((hidden?COMPACT:H)*s);
    CGFloat x=NSMidX(r)-w/2,top=NSMaxY(r)-CY*r.size.width/W+CY*s;
    x=fmin(fmax(NSMinX(area),x),NSMaxX(area)-w);
    top=fmin(fmax(NSMinY(area)+h,top),NSMaxY(area));
    if(r.size.width!=w || r.size.height!=h)
        [self.window setFrame:NSMakeRect(x,top-h,w,h) display:NO];
    eh_size(zoom);
    eh_options(rate,hidden,paused,now());
    changed=true;[self refresh:nil];[self save];
}
- (void)action:(NSMenuItem*)item {
    NSInteger tag=item.tag;
    if(tag==9){ [self stopGlass];[sound stop];[NSApp terminate:nil];return; }
    if(tag==8){
        CGRequestListenEventAccess();
        [NSWorkspace.sharedWorkspace openURL:[NSURL URLWithString:@"x-apple.systempreferences:com.apple.preference.security?Privacy_ListenEvent"]];
        return;
    }
    if(tag==6){paused=!paused;lastMake=-INFINITY;updateListening();playNoise();}
    if(tag==7) hidden=!hidden;
    if(tag>=100 && tag<100+ITEMS(sizes))zoom=sizes[tag-100];
    if(tag>=10 && tag<=14)rate=(int)tag-10;
    if(tag>=20 && tag<=23){palette=(int)tag-20;eh_view(pitch,roll,bearing,palette,4);}
    if(tag>=30 && tag<=33){pitch=pitches[tag-30];roll=rolls[tag-30];bearing=0;eh_view(pitch,roll,bearing,palette,3);}
    if(tag>=40 && tag<=44){noise=(int)tag-40;playNoise();}
    if(tag==50)avoid=!avoid;
    if(tag==51)typingOnly=!typingOnly;
    if(tag==52){
        _glassError=NO;
        if(glass)glass=false;
        else if(!verify && (CGPreflightScreenCaptureAccess() || CGRequestScreenCaptureAccess()))glass=true;
        else _glassError=YES;
    }
    [self options];
}
- (NSMenu*)choices {
    NSMenu *m=[NSMenu new];
    void (^add)(NSMenu*,NSString*,int,BOOL)=^(NSMenu *menu,NSString *title,int tag,BOOL on){
        NSMenuItem *i=[menu addItemWithTitle:title action:@selector(action:) keyEquivalent:@""];
        i.target=self;i.tag=tag;i.state=on?NSControlStateValueOn:NSControlStateValueOff;
    };
    NSMenu *(^sub)(NSString*)=^NSMenu*(NSString *name) {
        NSMenuItem *i=[m addItemWithTitle:name action:nil keyEquivalent:@""];
        i.submenu=[[NSMenu alloc] initWithTitle:name];return i.submenu;
    };
    if(!tap && !paused)add(m,@"允许输入监控…",8,NO);
    NSMenu *size=sub([NSString stringWithFormat:@"大小   %d%%",zoom]);
    for(int i=0;i<ITEMS(sizes);i++)add(size,[NSString stringWithFormat:@"%d%%",sizes[i]],100+i,sizes[i]==zoom);
    NSArray *colors=@[@"月蚀",@"极光",@"日冕",@"银盐"];
    NSMenu *look=sub([@"光谱   " stringByAppendingString:colors[palette]]);
    NSArray *names=@[@"侧视",@"经典",@"俯瞰",@"正上方"];
    NSMenu *camera=sub(@"观察角度");
    for(int i=0;i<4;i++){
        add(look,colors[i],20+i,i==palette);
        add(camera,names[i],30+i,pitch==pitches[i] && roll==rolls[i] && bearing==0);
    }
    [camera addItem:NSMenuItem.separatorItem];
    [camera addItemWithTitle:@"拖动移动 · ⇧ 拖中心翻转、拖外圈调倾角" action:nil keyEquivalent:@""].enabled=NO;
    NSArray *labels=@[@"静止",@"0.1×",@"0.25×",@"0.5×",@"1×"];
    NSArray *ambient=@[@"关闭",@"细雨",@"海潮",@"深空",@"白噪"];
    NSMenu *speed=sub([@"转速   " stringByAppendingString:labels[rate]]);
    NSMenu *soundMenu=sub([@"环境声   " stringByAppendingString:ambient[noise]]);
    for(int i=0;i<5;i++){add(speed,labels[i],10+i,i==rate);add(soundMenu,ambient[i],40+i,i==noise);}
    [m addItem:NSMenuItem.separatorItem];
    add(m,@"显示键盘",7,!hidden);
    add(m,@"鼠标移入时隐藏",50,avoid);
    add(m,@"仅打字时显示 · 停打 2 秒退场",51,typingOnly);
    add(m,_glassError?@"检查屏幕录制权限后重试折射":@"桌面折射 · 需屏幕录制权限",52,glass);
    [m addItem:NSMenuItem.separatorItem];
    add(m,paused?@"恢复":@"暂停",6,NO);add(m,@"退出 Event Horizon",9,NO);
    return m;
}
- (void)showControls:(id)sender {
    [self.choices popUpMenuPositioningItem:nil atLocation:NSEvent.mouseLocation inView:nil];
}
- (void)rightMouseDown:(NSEvent*)e { [self showControls:nil]; }
- (void)mouseDown:(NSEvent*)e {
    if(e.modifierFlags & NSEventModifierFlagControl){[self showControls:nil];return;}
    NSPoint p=self.local;
    _activeButton=eh_button(p.x,p.y);
    _anchor=NSEvent.mouseLocation;_origin=self.window.frame.origin;
    _turn=p.y<SKY && (e.modifierFlags & NSEventModifierFlagShift)!=0;
    _rollDrag=_turn && hypot(p.x-258,p.y-CY)>65;
    _press=YES;_moved=NO;
}
- (void)mouseDragged:(NSEvent*)e {
    if(!_press || _activeButton)return;
    NSPoint p=NSEvent.mouseLocation;
    double x=p.x-_anchor.x,y=p.y-_anchor.y;
    if(!_moved && fabs(x)+fabs(y)<3)return;
    if(_turn && !_moved)eh_drag(0,0,0,0,&pitch,&roll,&bearing);
    _moved=YES;
    if(_turn){
        eh_drag(1,x,-y,_rollDrag,&pitch,&roll,&bearing);
        _anchor=p;
        changed=true;[self timing:1./30];
    }else{
        CGFloat scale=MAX(1.,self.window.backingScaleFactor);
        NSPoint at=NSMakePoint(round((_origin.x+x)*scale)/scale,round((_origin.y+y)*scale)/scale);
        if(glass && !paused){
            _panOrigin=at;_pendingMove=YES;_lastMove=now();
            [self timing:1./60];
        }else [self.window setFrameOrigin:at];
    }
}
- (void)mouseUp:(NSEvent*)e {
    if(!_press)return;
    if((_turn || _moved) && !_activeButton)[self mouseDragged:e];
    _press=NO;
    NSPoint p=self.local;
    if(_activeButton && eh_button(p.x,p.y)==_activeButton){
        NSMenuItem *i=[NSMenuItem new];i.tag=_activeButton==1?6:9;[self action:i];
    } else if(!_activeButton && !_moved && !paused){
        eh_tap(p.x,p.y,now());changed=true;
    } else if(_moved && _turn){eh_drag(2,0,0,0,&pitch,&roll,&bearing);changed=true;[self save];}
    _activeButton=0;
    [self refresh:nil];
}
@end
int main(int argc,char **argv) {
    @autoreleasepool {
        CGColorSpaceRef rgb=CGColorSpaceCreateWithName(kCGColorSpaceSRGB);
        canvas=CGBitmapContextCreate(pixels,W,H,8,W*4,rgb,kCGImageAlphaPremultipliedFirst|kCGBitmapByteOrder32Little);
        CGColorSpaceRelease(rgb);
        if(!canvas)return 1;
        if(argc==2 && !strcmp(argv[1],"--test")) return bench();
        verify=argc==2 && !strcmp(argv[1],"--window-check");
        [NSApplication sharedApplication];
        [NSApp setActivationPolicy:NSApplicationActivationPolicyAccessory];
        if(!verify && [NSRunningApplication runningApplicationsWithBundleIdentifier:NSBundle.mainBundle.bundleIdentifier].count>1)return 0;
        if(!eh_init(0))return 2;
        NSUserDefaults *d=NSUserDefaults.standardUserDefaults;
        [d registerDefaults:@{@"rate":@2,@"zoom":@33,@"pitch":@15,@"roll":@(-12)}];
        if(!verify){
            rate=(int)[d integerForKey:@"rate"];if(rate<0 || rate>4)rate=2;
            for(int i=0;i<ITEMS(sizes);i++)if([d integerForKey:@"zoom"]==sizes[i])zoom=sizes[i];
            hidden=[d boolForKey:@"hideKeyboard"];
            pitch=viewAngle([d doubleForKey:@"pitch"],15);
            roll=viewAngle([d doubleForKey:@"roll"],-12);
            bearing=viewAngle([d doubleForKey:@"bearing"],0);
            palette=(int)[d integerForKey:@"palette"];if(palette<0 || palette>3)palette=0;
            noise=(int)[d integerForKey:@"noise"];if(noise<0 || noise>4)noise=0;
            avoid=[d boolForKey:@"avoid"];typingOnly=[d boolForKey:@"typing"];
            glass=[d boolForKey:@"glass"];
            eh_view(pitch,roll,bearing,palette,0);
        }
        NSRect r=NSScreen.mainScreen.visibleFrame;
        NSPanel *panel=[[NSPanel alloc] initWithContentRect:NSMakeRect(NSMaxX(r)-W-18,NSMinY(r)+18,W,H)
            styleMask:NSWindowStyleMaskBorderless|NSWindowStyleMaskNonactivatingPanel backing:NSBackingStoreBuffered defer:NO];
        panel.hidesOnDeactivate=NO;panel.opaque=NO;panel.backgroundColor=NSColor.clearColor;
        panel.hasShadow=NO;panel.level=NSFloatingWindowLevel;
        panel.collectionBehavior=NSWindowCollectionBehaviorCanJoinAllSpaces|NSWindowCollectionBehaviorFullScreenAuxiliary;
        PetView *v=[[PetView alloc] initWithFrame:NSMakeRect(0,0,W,H)];
        panel.contentView=v;pet=v;
        if(verify) {
            for(int i=0;i<ITEMS(sizes);i++) for(int h=0;h<=1;h++) {
                zoom=sizes[i];hidden=h;v.permissionCheck=INFINITY;[v options];
                if(panel.visible || [panel isKeyWindow] || panel.level!=NSFloatingWindowLevel ||
                    !(panel.styleMask & NSWindowStyleMaskNonactivatingPanel) || tap || v.stream || sound ||
                    fabs(panel.frame.size.width-W*zoom/100.)>1 || fabs(panel.frame.size.height-(h?COMPACT:H)*zoom/100.)>1) return 5;
            }
            if(v.choices.numberOfItems<10) return 9;
            for(int i=0;i<4;i++){
                NSMenuItem *item=[NSMenuItem new];item.tag=20+i;
                [v action:item];
                if(palette!=i || panel.visible)return 12;
            }
            typingOnly=true;[v options];v.phaseTime-=1000;[v refresh:nil];
            if(!v.stowed)return 10;
            lastMake=now();eh_key(0,0,lastMake);eh_key(0,1,lastMake+1);
            [v refresh:nil];if(v.stowed || !v.active || panel.visible)return 11;
            printf("hidden nonactivating panel, floating level, 14 layouts, status menu, synthetic idle and wake, no input tap, sound or screen stream OK\n");
            return 0;
        }
        v.status=[NSStatusBar.systemStatusBar statusItemWithLength:NSVariableStatusItemLength];
        v.status.button.title=@"◉";v.status.button.toolTip=@"Event Horizon";
        v.status.button.target=v;v.status.button.action=@selector(showControls:);
        [v options];
        [panel setFrameOrigin:NSMakePoint(NSMaxX(r)-panel.frame.size.width-18,NSMinY(r)+18)];
        if(!v.stowed)[panel orderFrontRegardless];
        if(!CGPreflightListenEventAccess() && ![d boolForKey:@"requested"]) {
            [d setBool:YES forKey:@"requested"];
            CGRequestListenEventAccess();
        }
        updateListening();playNoise();
        [NSApp run];
    }
    return 0;
}
