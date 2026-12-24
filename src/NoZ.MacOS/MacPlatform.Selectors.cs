//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Runtime.InteropServices;
using NoZ.Platform.Apple;
using static NoZ.Platform.Apple.ObjC;

namespace NoZ.Platform.MacOS;

// The AppKit classes and selectors the platform uses, each looked up once, and the four classes
// of our own made as the platform starts: what the platform can ask of AppKit, and what AppKit
// can ask of it, is exactly what is listed here.
public unsafe partial class MacPlatform
{
    private static class Names
    {
        // The frameworks first: a class is found only once its framework is in the process.
        private static readonly bool s_loaded = LoadFrameworks();

        private static bool LoadFrameworks()
        {
            ObjC.Load("Foundation");
            ObjC.Load("AppKit");
            ObjC.Load("QuartzCore");
            return true;
        }

        public static void Load() => _ = s_loaded;

        public static readonly nint NSApplication = Class("NSApplication");
        public static readonly nint NSMenu = Class("NSMenu");
        public static readonly nint NSMenuItem = Class("NSMenuItem");
        public static readonly nint NSScreen = Class("NSScreen");
        public static readonly nint NSCursor = Class("NSCursor");
        public static readonly nint NSTrackingArea = Class("NSTrackingArea");
        public static readonly nint NSPasteboard = Class("NSPasteboard");
        public static readonly nint NSArray = Class("NSArray");
        public static readonly nint NSTimer = Class("NSTimer");
        public static readonly nint NSRunLoop = Class("NSRunLoop");
        public static readonly nint NSURL = Class("NSURL");
        public static readonly nint NSWorkspace = Class("NSWorkspace");
        public static readonly nint NSUserDefaults = Class("NSUserDefaults");
        public static readonly nint NSNumber = Class("NSNumber");
        public static readonly nint NSDictionary = Class("NSDictionary");
        public static readonly nint CAMetalLayer = Class("CAMetalLayer");
        public static readonly nint NSAppearance = Class("NSAppearance");

        // The run loop's everyday mode, by its value (NSDefaultRunLoopMode), kept for good.
        public static readonly nint DefaultMode = Retain(Text("kCFRunLoopDefaultMode"));

        // What macOS is told before the application starts.
        public static readonly nint standardUserDefaults = Selector("standardUserDefaults");
        public static readonly nint registerDefaults = Selector("registerDefaults:");
        public static readonly nint numberWithBool = Selector("numberWithBool:");
        public static readonly nint dictionaryWithObjectForKey = Selector("dictionaryWithObject:forKey:");

        // The application.
        public static readonly nint sharedApplication = Selector("sharedApplication");
        public static readonly nint setActivationPolicy = Selector("setActivationPolicy:");
        public static readonly nint setDelegate = Selector("setDelegate:");
        public static readonly nint setMainMenu = Selector("setMainMenu:");
        public static readonly nint setWindowsMenu = Selector("setWindowsMenu:");
        public static readonly nint finishLaunching = Selector("finishLaunching");
        public static readonly nint activateIgnoringOtherApps = Selector("activateIgnoringOtherApps:");
        public static readonly nint isActive = Selector("isActive");
        public static readonly nint nextEvent = Selector("nextEventMatchingMask:untilDate:inMode:dequeue:");
        public static readonly nint sendEvent = Selector("sendEvent:");

        // Menus.
        public static readonly nint initWithTitle = Selector("initWithTitle:");
        public static readonly nint addItem = Selector("addItem:");
        public static readonly nint addItemWithTitle = Selector("addItemWithTitle:action:keyEquivalent:");
        public static readonly nint setSubmenu = Selector("setSubmenu:");
        public static readonly nint setKeyEquivalentModifierMask = Selector("setKeyEquivalentModifierMask:");

        // The window.
        public static readonly nint initWithContentRect = Selector("initWithContentRect:styleMask:backing:defer:");
        public static readonly nint setReleasedWhenClosed = Selector("setReleasedWhenClosed:");
        public static readonly nint setTitle = Selector("setTitle:");
        public static readonly nint setCollectionBehavior = Selector("setCollectionBehavior:");
        public static readonly nint setTabbingMode = Selector("setTabbingMode:");
        public static readonly nint appearanceNamed = Selector("appearanceNamed:");
        public static readonly nint setAppearance = Selector("setAppearance:");
        public static readonly nint setContentMinSize = Selector("setContentMinSize:");
        public static readonly nint setContentView = Selector("setContentView:");
        public static readonly nint setAcceptsMouseMovedEvents = Selector("setAcceptsMouseMovedEvents:");
        public static readonly nint makeFirstResponder = Selector("makeFirstResponder:");
        public static readonly nint center = Selector("center");
        public static readonly nint orderFront = Selector("orderFront:");
        public static readonly nint orderBack = Selector("orderBack:");
        public static readonly nint makeKeyAndOrderFront = Selector("makeKeyAndOrderFront:");
        public static readonly nint close = Selector("close");
        public static readonly nint frame = Selector("frame");
        public static readonly nint contentRectForFrameRect = Selector("contentRectForFrameRect:");
        public static readonly nint frameRectForContentRect = Selector("frameRectForContentRect:");
        public static readonly nint setFrameOrigin = Selector("setFrameOrigin:");
        public static readonly nint setFrameDisplay = Selector("setFrame:display:");
        public static readonly nint constrainFrameRectToScreen = Selector("constrainFrameRect:toScreen:");
        public static readonly nint backingScaleFactor = Selector("backingScaleFactor");
        public static readonly nint toggleFullScreen = Selector("toggleFullScreen:");
        public static readonly nint isKeyWindow = Selector("isKeyWindow");
        public static readonly nint convertRectToScreen = Selector("convertRectToScreen:");
        public static readonly nint invalidateCursorRectsForView = Selector("invalidateCursorRectsForView:");
        public static readonly nint screens = Selector("screens");
        public static readonly nint screen = Selector("screen");
        public static readonly nint maximumFramesPerSecond = Selector("maximumFramesPerSecond");
        public static readonly nint mainScreen = Selector("mainScreen");
        public static readonly nint count = Selector("count");
        public static readonly nint objectAtIndex = Selector("objectAtIndex:");

        // The view and its layer.
        public static readonly nint initWithFrame = Selector("initWithFrame:");
        public static readonly nint layer = Selector("layer");
        public static readonly nint setLayer = Selector("setLayer:");
        public static readonly nint setWantsLayer = Selector("setWantsLayer:");
        public static readonly nint setOpaque = Selector("setOpaque:");
        public static readonly nint setContentsScale = Selector("setContentsScale:");
        public static readonly nint bounds = Selector("bounds");
        public static readonly nint convertRectToBacking = Selector("convertRectToBacking:");
        public static readonly nint convertPointFromView = Selector("convertPoint:fromView:");
        public static readonly nint convertRectToView = Selector("convertRect:toView:");
        public static readonly nint initWithRect = Selector("initWithRect:options:owner:userInfo:");
        public static readonly nint addTrackingArea = Selector("addTrackingArea:");
        public static readonly nint addCursorRect = Selector("addCursorRect:cursor:");
        public static readonly nint interpretKeyEvents = Selector("interpretKeyEvents:");
        public static readonly nint inputContext = Selector("inputContext");
        public static readonly nint invalidateCharacterCoordinates = Selector("invalidateCharacterCoordinates");
        public static readonly nint discardMarkedText = Selector("discardMarkedText");
        public static readonly nint arrayWithObject = Selector("arrayWithObject:");
        public static readonly nint array = Selector("array");

        // An event.
        public static readonly nint type = Selector("type");
        public static readonly nint modifierFlags = Selector("modifierFlags");
        public static readonly nint keyCode = Selector("keyCode");
        public static readonly nint isARepeat = Selector("isARepeat");
        public static readonly nint characters = Selector("characters");
        public static readonly nint length = Selector("length");
        public static readonly nint characterAtIndex = Selector("characterAtIndex:");
        public static readonly nint locationInWindow = Selector("locationInWindow");
        public static readonly nint buttonNumber = Selector("buttonNumber");
        public static readonly nint clickCount = Selector("clickCount");
        public static readonly nint deltaX = Selector("deltaX");
        public static readonly nint deltaY = Selector("deltaY");
        public static readonly nint scrollingDeltaX = Selector("scrollingDeltaX");
        public static readonly nint scrollingDeltaY = Selector("scrollingDeltaY");
        public static readonly nint hasPreciseScrollingDeltas = Selector("hasPreciseScrollingDeltas");
        public static readonly nint magnification = Selector("magnification");
        public static readonly nint phase = Selector("phase");

        // The timer, and the selector it calls on our window delegate.
        public static readonly nint timerWithTimeInterval = Selector("timerWithTimeInterval:target:selector:userInfo:repeats:");
        public static readonly nint currentRunLoop = Selector("currentRunLoop");
        public static readonly nint addTimerForMode = Selector("addTimer:forMode:");
        public static readonly nint invalidate = Selector("invalidate");
        public static readonly nint nozTick = Selector("nozTick:");

        // The cursor.
        public static readonly nint set = Selector("set");
        public static readonly nint hide = Selector("hide");
        public static readonly nint unhide = Selector("unhide");
        public static readonly nint respondsToSelector = Selector("respondsToSelector:");

        // The pasteboard, the workspace.
        public static readonly nint generalPasteboard = Selector("generalPasteboard");
        public static readonly nint clearContents = Selector("clearContents");
        public static readonly nint setStringForType = Selector("setString:forType:");
        public static readonly nint stringForType = Selector("stringForType:");
        public static readonly nint sharedWorkspace = Selector("sharedWorkspace");
        public static readonly nint openURL = Selector("openURL:");
        public static readonly nint URLWithString = Selector("URLWithString:");
    }

    // Our own classes. The types are the runtime's way of writing a method's shape: what comes
    // back, the object (@), the selector (:), then each argument; B is a yes or no, Q a whole
    // number, d a coordinate, and a struct is spelled out.
    private static class Classes
    {
        private const string RangeType = "{_NSRange=QQ}";
        private const string RectType = "{CGRect={CGPoint=dd}{CGSize=dd}}";
        private const string PointType = "{CGPoint=dd}";

        public static readonly nint AppDelegate = MakeClass("NoZApplicationDelegate", "NSObject", "NSApplicationDelegate",
            ("applicationShouldTerminate:", (nint)(delegate* unmanaged<nint, nint, nint, nint>)&ApplicationShouldTerminate, "Q@:@"),
            ("applicationDidBecomeActive:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&ApplicationDidBecomeActive, "v@:@"));

        public static readonly nint WindowDelegate = MakeClass("NoZWindowDelegate", "NSObject", "NSWindowDelegate",
            ("windowShouldClose:", (nint)(delegate* unmanaged<nint, nint, nint, byte>)&WindowShouldClose, "B@:@"),
            ("windowDidResize:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&WindowDidResize, "v@:@"),
            ("windowDidChangeBackingProperties:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&WindowDidResize, "v@:@"),
            ("windowDidBecomeKey:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&WindowDidBecomeKey, "v@:@"),
            ("windowDidResignKey:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&WindowDidResignKey, "v@:@"),
            ("windowWillEnterFullScreen:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&WindowWillEnterFullScreen, "v@:@"),
            ("windowWillExitFullScreen:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&WindowWillExitFullScreen, "v@:@"),
            ("windowDidFailToEnterFullScreen:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&WindowDidFailFullScreen, "v@:@"),
            ("windowDidFailToExitFullScreen:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&WindowDidFailFullScreen, "v@:@"),
            ("windowDidEnterFullScreen:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&WindowDidEnterFullScreen, "v@:@"),
            ("windowDidExitFullScreen:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&WindowDidExitFullScreen, "v@:@"),
            ("nozTick:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&Tick, "v@:@"));

        // The window: an NSWindow that a background window's (PlatformConfig.Background) says
        // can't become the key or the main window, so it never takes the keyboard.
        public static readonly nint Window = MakeClass("NoZWindow", "NSWindow", null,
            ("canBecomeKeyWindow", (nint)(delegate* unmanaged<nint, nint, byte>)&CanBecomeKey, "B@:"),
            ("canBecomeMainWindow", (nint)(delegate* unmanaged<nint, nint, byte>)&CanBecomeKey, "B@:"));

        public static readonly nint View = MakeClass("NoZView", "NSView", "NSTextInputClient",
            ("acceptsFirstResponder", (nint)(delegate* unmanaged<nint, nint, byte>)&Yes, "B@:"),
            ("acceptsFirstMouse:", (nint)(delegate* unmanaged<nint, nint, nint, byte>)&YesTo, "B@:@"),
            ("isOpaque", (nint)(delegate* unmanaged<nint, nint, byte>)&Yes, "B@:"),
            ("resetCursorRects", (nint)(delegate* unmanaged<nint, nint, void>)&ResetCursorRects, "v@:"),

            ("keyDown:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&KeyDown, "v@:@"),
            ("keyUp:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&KeyUp, "v@:@"),
            ("flagsChanged:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&FlagsChanged, "v@:@"),

            ("mouseDown:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&MouseDown, "v@:@"),
            ("mouseUp:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&MouseUp, "v@:@"),
            ("rightMouseDown:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&MouseDown, "v@:@"),
            ("rightMouseUp:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&MouseUp, "v@:@"),
            ("otherMouseDown:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&MouseDown, "v@:@"),
            ("otherMouseUp:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&MouseUp, "v@:@"),
            ("mouseMoved:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&MouseMoved, "v@:@"),
            ("mouseDragged:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&MouseMoved, "v@:@"),
            ("rightMouseDragged:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&MouseMoved, "v@:@"),
            ("otherMouseDragged:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&MouseMoved, "v@:@"),
            ("mouseEntered:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&MouseEntered, "v@:@"),
            ("mouseExited:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&MouseExited, "v@:@"),
            ("scrollWheel:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&ScrollWheel, "v@:@"),
            ("magnifyWithEvent:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&Magnify, "v@:@"),

            // Text, as the system's input methods hand it over (NSTextInputClient).
            ("hasMarkedText", (nint)(delegate* unmanaged<nint, nint, byte>)&HasMarkedText, "B@:"),
            ("markedRange", (nint)(delegate* unmanaged<nint, nint, NSRange>)&MarkedRange, RangeType + "@:"),
            ("selectedRange", (nint)(delegate* unmanaged<nint, nint, NSRange>)&SelectedRange, RangeType + "@:"),
            ("setMarkedText:selectedRange:replacementRange:", (nint)(delegate* unmanaged<nint, nint, nint, NSRange, NSRange, void>)&SetMarkedText, "v@:@" + RangeType + RangeType),
            ("unmarkText", (nint)(delegate* unmanaged<nint, nint, void>)&UnmarkText, "v@:"),
            ("validAttributesForMarkedText", (nint)(delegate* unmanaged<nint, nint, nint>)&ValidAttributesForMarkedText, "@@:"),
            ("attributedSubstringForProposedRange:actualRange:", (nint)(delegate* unmanaged<nint, nint, NSRange, NSRange*, nint>)&AttributedSubstring, "@@:" + RangeType + "^" + RangeType),
            ("insertText:replacementRange:", (nint)(delegate* unmanaged<nint, nint, nint, NSRange, void>)&InsertText, "v@:@" + RangeType),
            ("characterIndexForPoint:", (nint)(delegate* unmanaged<nint, nint, NSPoint, nuint>)&CharacterIndexForPoint, "Q@:" + PointType),
            ("firstRectForCharacterRange:actualRange:", (nint)(delegate* unmanaged<nint, nint, NSRange, NSRange*, NSRect>)&FirstRectForCharacterRange, RectType + "@:" + RangeType + "^" + RangeType),
            ("doCommandBySelector:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&DoCommandBySelector, "v@::"));
    }

    [UnmanagedCallersOnly]
    private static byte Yes(nint self, nint selector) => 1;

    [UnmanagedCallersOnly]
    private static byte YesTo(nint self, nint selector, nint argument) => 1;

    [UnmanagedCallersOnly]
    private static byte CanBecomeKey(nint self, nint selector) => s_instance is { _background: true } ? (byte)0 : (byte)1;
}
