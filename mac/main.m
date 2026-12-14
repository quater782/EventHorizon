#import <Cocoa/Cocoa.h>
#import <CoreGraphics/CoreGraphics.h>
#include <time.h>

extern int eh_init(int);
extern void eh_key(int,int,double);
extern void eh_options(int,int,int,double);
extern int eh_frame(uint32_t*,double,int,int);
extern int eh_button(int,int);
extern int eh_count(int);

enum { W=516,H=438 };
static uint32_t pixels[W*H];
static CGContextRef canvas;
static double now(void) { return clock_gettime_nsec_np(CLOCK_UPTIME_RAW)/1e6; }

static int bench(void) {
    if(!eh_init(1)) return 2;
    eh_options(2,0,0,0);
    int pattern[]={0,40,14,6,18,123,76,83,49,36,38,31};
    double total=0, first=0, costs[301];
    for(int i=0;i<301;i++) {
        double t=i*(1000.0/30),a=now();
        if(i<120) for(int k=0;k<2;k++) {
            int code=pattern[(2*i+k)%12];
            eh_key(code,0,t); eh_key(code,1,t);
        }
        eh_frame(pixels,t,-1,-1);
        double dt=now()-a;
        if(!i) first=dt;
        total+=dt;
        int j=i;
        while(j && costs[j-1]>dt){costs[j]=costs[j-1]; j--;}
        costs[j]=dt;
        if(i==45 || i==295) {
            CGImageRef img=CGBitmapContextCreateImage(canvas);
            NSBitmapImageRep *rep=[[NSBitmapImageRep alloc] initWithCGImage:img];
            NSData *png=[rep representationUsingType:NSBitmapImageFileTypePNG properties:@{}];
            if(![png writeToFile:i==45?@"typing.png":@"idle.png" atomically:YES]) return 3;
            CGImageRelease(img);
        }
    }
    printf("Offscreen synthetic 30 Hz timeline, 60 makes/s, 301 frames\n");
    printf("starts=%d first=%d complete=%d cold_frame_ms=%.3f mean_ms=%.3f p95_ms=%.3f p99_ms=%.3f\n",
           eh_count(0),eh_count(1),eh_count(2),first,total/301,costs[285],costs[297]);
    return eh_count(0)==240 && eh_count(1)==240 && eh_count(2)==240 ? 0 : 4;
}

static CFMachPortRef tap;
static CFRunLoopSourceRef events;
static bool paused,hidden;
static int rate=2,zoom=100;
static CGEventRef keyEvent(CGEventTapProxy proxy,CGEventType type,CGEventRef ev,void *ctx) {
    if(type==kCGEventTapDisabledByTimeout || type==kCGEventTapDisabledByUserInput) {
        if(tap && !paused) CGEventTapEnable(tap,true);
        return ev;
    }
    if(!paused) {
        int code=(int)CGEventGetIntegerValueField(ev,kCGKeyboardEventKeycode);
        int up=type==kCGEventFlagsChanged ?
            !CGEventSourceKeyState(kCGEventSourceStateCombinedSessionState,(CGKeyCode)code) : type==kCGEventKeyUp;
        eh_key(code,up,now());
    }
    return ev;
}
static void updateListening(void) {
    if(tap) {
        CFRunLoopRemoveSource(CFRunLoopGetMain(),events,kCFRunLoopCommonModes);
        CFRelease(events); CFMachPortInvalidate(tap); CFRelease(tap); tap=NULL;
    }
    if(paused || !CGPreflightListenEventAccess()) return;
    tap=CGEventTapCreate(kCGSessionEventTap,kCGHeadInsertEventTap,kCGEventTapOptionListenOnly,
        CGEventMaskBit(kCGEventKeyDown)|CGEventMaskBit(kCGEventKeyUp)|CGEventMaskBit(kCGEventFlagsChanged),
        keyEvent,NULL);
    if(tap) {
        events=CFMachPortCreateRunLoopSource(NULL,tap,0);
        CFRunLoopAddSource(CFRunLoopGetMain(),events,kCFRunLoopCommonModes);
        CGEventTapEnable(tap,true);
    }
}

@interface PetView : NSView
@property(nonatomic,strong) NSStatusItem *status;
@property(nonatomic,strong) NSTimer *timer;
@property(nonatomic) int activeButton;
@property(nonatomic) int lastHover;
@property(nonatomic) double permissionCheck;

@end
@implementation PetView
- (BOOL)acceptsFirstMouse:(NSEvent*)e {return YES;}
- (void)drawRect:(NSRect)dirty {
    CGImageRef full=CGBitmapContextCreateImage(canvas);
    CGImageRef img=CGImageCreateWithImageInRect(full,CGRectMake(0,0,W,hidden?304:H));
    CGContextRef c=NSGraphicsContext.currentContext.CGContext;
    CGContextSetBlendMode(c,kCGBlendModeCopy);
    CGContextDrawImage(c,self.bounds,img);
    CGImageRelease(img);CGImageRelease(full);
}
- (NSPoint)local {
    NSPoint p=[self convertPoint:self.window.mouseLocationOutsideOfEventStream fromView:nil];
    return NSMakePoint(floor(p.x*W/self.bounds.size.width),
        floor((self.bounds.size.height-p.y)*(hidden?304:H)/self.bounds.size.height));
}
- (void)refresh:(NSTimer*)timer {
    double t=now();
    if(!paused && !tap && t>_permissionCheck) { _permissionCheck=t+3000;updateListening(); }
    NSPoint p=self.local;
    int x=p.x,y=p.y;
    BOOL hit=(unsigned)x<W && (unsigned)y<(hidden?304:H) && (pixels[y*W+x]>>24)>32;
    if(self.window.ignoresMouseEvents==hit) self.window.ignoresMouseEvents=!hit;
    int hover=hidden?0:eh_button(x,y);
    if(!hover && x>=86 && x<430 && y>=308 && y<428) hover=3;
    if(timer && paused && _lastHover==hover) return;
    _lastHover=hover;
    eh_frame(pixels,t,x,y);
    self.needsDisplay=YES;
}
- (void)options {
    NSUserDefaults *d=NSUserDefaults.standardUserDefaults;
    [d setInteger:zoom forKey:@"zoom"];[d setInteger:rate forKey:@"rate"];
    [d setBool:hidden forKey:@"hideKeyboard"];
    NSRect r=self.window.frame;
    CGFloat s=zoom/100.0;
    [self.window setFrame:NSMakeRect(NSMidX(r)-W*s/2,NSMaxY(r)-(hidden?304:H)*s,W*s,(hidden?304:H)*s) display:NO];
    eh_options(rate,hidden,paused,now());
    [self refresh:nil];
}
- (void)action:(NSMenuItem*)item {
    NSInteger tag=item.tag;
    if(tag==9){ [NSApp terminate:nil];return; }
    if(tag==8){
        CGRequestListenEventAccess();
        [NSWorkspace.sharedWorkspace openURL:[NSURL URLWithString:@"x-apple.systempreferences:com.apple.preference.security?Privacy_ListenEvent"]];
        return;
    }
    if(tag==6){
        paused=!paused;updateListening();
        [_timer invalidate];
        _timer=[NSTimer timerWithTimeInterval:paused?0.2:1.0/30 target:self selector:@selector(refresh:) userInfo:nil repeats:YES];
        [NSRunLoop.mainRunLoop addTimer:_timer forMode:NSRunLoopCommonModes];
    }
    if(tag==7) hidden=!hidden;
    if(tag>=50)zoom=(int)tag;
    if(tag>=10 && tag<=14)rate=(int)tag-10;
    [self options];
}
- (NSMenu*)choices {
    NSMenu *m=[NSMenu new];
    void (^add)(NSString*,int,BOOL)=^(NSString *title,int tag,BOOL on){
        NSMenuItem *i=[m addItemWithTitle:title action:@selector(action:) keyEquivalent:@""];
        i.target=self;i.tag=tag;i.state=on?NSControlStateValueOn:NSControlStateValueOff;
    };
    if(!tap && !paused)add(@"允许输入监控…",8,NO);
    add(paused?@"恢复":@"暂停",6,NO);add(@"显示键盘",7,!hidden);
    [m addItem:NSMenuItem.separatorItem];
    for(int i=100;i>=50;i-=25)add([NSString stringWithFormat:@"大小 %d%%",i],i,i==zoom);
    [m addItem:NSMenuItem.separatorItem];
    NSArray *labels=@[@"静止",@"0.1×",@"0.25×",@"0.5×",@"1×"];
    for(int i=0;i<5;i++)add([@"转速 " stringByAppendingString:labels[i]],10+i,i==rate);
    [m addItem:NSMenuItem.separatorItem];add(@"退出 Event Horizon",9,NO);
    return m;
}
- (void)showControls:(id)sender {
    NSMenu *m=self.choices;
    [m popUpMenuPositioningItem:nil atLocation:NSEvent.mouseLocation inView:nil];
}
- (void)rightMouseDown:(NSEvent*)e { [self showControls:nil]; }
- (void)mouseDown:(NSEvent*)e {
    if(e.modifierFlags & NSEventModifierFlagControl){ [self showControls:nil];return; }
    NSPoint p=self.local;
    _activeButton=eh_button(p.x,p.y);
    if(!_activeButton) [self.window performWindowDragWithEvent:e];
}
- (void)mouseUp:(NSEvent*)e {
    NSPoint p=self.local;
    if(_activeButton && eh_button(p.x,p.y)==_activeButton){
        NSMenuItem *i=[NSMenuItem new];i.tag=_activeButton==1?6:9;[self action:i];
    }
    _activeButton=0;
}
@end

int main(int argc,char **argv) {
    @autoreleasepool {
        CGColorSpaceRef rgb=CGColorSpaceCreateWithName(kCGColorSpaceSRGB);
        canvas=CGBitmapContextCreate(pixels,W,H,8,W*4,rgb,kCGImageAlphaPremultipliedFirst|kCGBitmapByteOrder32Little);
        CGColorSpaceRelease(rgb);
        if(!canvas)return 1;
        if(argc==2 && !strcmp(argv[1],"--test")) return bench();
        [NSApplication sharedApplication];
        [NSApp setActivationPolicy:NSApplicationActivationPolicyAccessory];
        if([NSRunningApplication runningApplicationsWithBundleIdentifier:NSBundle.mainBundle.bundleIdentifier].count>1)return 0;
        if(!eh_init(0))return 2;
        BOOL verify=argc==2 && !strcmp(argv[1],"--window-check");
        NSUserDefaults *d=NSUserDefaults.standardUserDefaults;
        [d registerDefaults:@{@"rate":@2,@"zoom":@100}];
        rate=(int)[d integerForKey:@"rate"];if(rate<0 || rate>4)rate=2;
        zoom=(int)[d integerForKey:@"zoom"];if(zoom!=100 && zoom!=75 && zoom!=50)zoom=100;
        hidden=[d boolForKey:@"hideKeyboard"];
        NSRect r=NSScreen.mainScreen.visibleFrame;
        NSPanel *panel=[[NSPanel alloc] initWithContentRect:NSMakeRect(NSMaxX(r)-W-18,NSMinY(r)+18,W,H)
            styleMask:NSWindowStyleMaskBorderless|NSWindowStyleMaskNonactivatingPanel backing:NSBackingStoreBuffered defer:NO];
        panel.hidesOnDeactivate=NO;panel.opaque=NO;panel.backgroundColor=NSColor.clearColor;
        panel.hasShadow=NO;panel.level=NSFloatingWindowLevel;
        panel.collectionBehavior=NSWindowCollectionBehaviorCanJoinAllSpaces|NSWindowCollectionBehaviorFullScreenAuxiliary;
        PetView *v=[[PetView alloc] initWithFrame:NSMakeRect(0,0,W,H)];
        panel.contentView=v;
        v.status=[NSStatusBar.systemStatusBar statusItemWithLength:NSVariableStatusItemLength];
        v.status.button.title=@"◉";v.status.button.toolTip=@"Event Horizon";
        v.status.button.target=v;v.status.button.action=@selector(showControls:);
        if(verify) {
            for(int z=50;z<=100;z+=25) for(int h=0;h<=1;h++) {
                zoom=z;hidden=h;v.permissionCheck=INFINITY;[v options];
                if(panel.visible || [panel isKeyWindow] || panel.level!=NSFloatingWindowLevel ||
                    !(panel.styleMask & NSWindowStyleMaskNonactivatingPanel) || tap ||
                    fabs(panel.frame.size.width-W*z/100.)>1) return 5;
            }
            printf("hidden nonactivating panel, floating level, six layout combinations, no input tap OK\n");
            return 0;
        }
        [v options];
        [panel setFrameOrigin:NSMakePoint(NSMaxX(r)-panel.frame.size.width-18,NSMinY(r)+18)];
        [panel orderFrontRegardless];
        if(!CGPreflightListenEventAccess() && ![d boolForKey:@"requested"]) {
            [d setBool:YES forKey:@"requested"];
            CGRequestListenEventAccess();
        }
        updateListening();
        v.timer=[NSTimer timerWithTimeInterval:1.0/30 target:v selector:@selector(refresh:) userInfo:nil repeats:YES];
        [NSRunLoop.mainRunLoop addTimer:v.timer forMode:NSRunLoopCommonModes];
        [NSApp run];
    }
    return 0;
}
