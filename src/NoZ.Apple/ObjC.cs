//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

[assembly: InternalsVisibleTo("NoZ.MacOS")]
[assembly: InternalsVisibleTo("NoZ.Metal")]

namespace NoZ.Platform.Apple;

// The Objective-C runtime, as far as noz's Apple code uses it: a project of its own, which the
// assemblies that talk to Apple's frameworks use (NoZ.MacOS for AppKit, NoZ.Metal for Metal), so
// neither depends on the other.
//
// AppKit and Metal are Objective-C: a call is a message sent to an object, which in C is
// objc_msgSend(object, selector, arguments) with the function cast to the message's own
// signature. The common shapes are here as Get/Set/Flag/Number/Real; a message of another
// shape casts Send itself. A class of our own (a view, a delegate) is made at run time from
// [UnmanagedCallersOnly] functions (MakeClass). No package of bindings and no Apple workload:
// this compiles anywhere and runs on a Mac.
//
// Apple silicon only: a message that hands back a small struct (a rectangle, a point) comes
// back through the same objc_msgSend there, which on Intel it does not.
//
// A number is as wide as a pointer (NSInteger, NSUInteger: nint, nuint), a coordinate is a
// double (CGFloat), a yes or no is a byte (BOOL).
internal static unsafe class ObjC
{
    private const string Library = "/usr/lib/libobjc.A.dylib";

    [StructLayout(LayoutKind.Sequential)]
    public struct NSPoint { public double X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    public struct NSSize { public double Width, Height; }

    [StructLayout(LayoutKind.Sequential)]
    public struct NSRect
    {
        public double X, Y, Width, Height;
        public NSRect(double x, double y, double width, double height) => (X, Y, Width, Height) = (x, y, width, height);
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct NSRange { public nuint Location, Length; }

    // NSNotFound: where a range is that is nowhere.
    public static readonly nuint NotFound = (nuint)nint.MaxValue;

    [DllImport(Library)] private static extern nint objc_getClass(byte* name);
    [DllImport(Library)] private static extern nint objc_getProtocol(byte* name);
    [DllImport(Library)] private static extern nint sel_registerName(byte* name);
    [DllImport(Library)] private static extern nint objc_allocateClassPair(nint super, byte* name, nuint extraBytes);
    [DllImport(Library)] private static extern void objc_registerClassPair(nint type);
    [DllImport(Library)] private static extern byte class_addMethod(nint type, nint selector, void* function, byte* types);
    [DllImport(Library)] private static extern byte class_addProtocol(nint type, nint protocol);
    [DllImport(Library, EntryPoint = "objc_retain")] public static extern nint Retain(nint value);
    [DllImport(Library, EntryPoint = "objc_release")] public static extern void Release(nint value);
    [DllImport(Library, EntryPoint = "objc_autoreleasePoolPush")] public static extern nint PoolPush();
    [DllImport(Library, EntryPoint = "objc_autoreleasePoolPop")] public static extern void PoolPop(nint pool);

    private static readonly nint s_send = NativeLibrary.GetExport(NativeLibrary.Load(Library), "objc_msgSend");

    // objc_msgSend itself, for a message whose shape is not among those below.
    public static nint Send => s_send;

    // NSString and its like are Foundation's, which has to be in the process before the
    // first class of it is asked for.
    private static readonly nint s_foundation = NativeLibrary.Load("/System/Library/Frameworks/Foundation.framework/Foundation");

    // A framework the classes asked for next are in, loaded before the first is asked for.
    public static nint Load(string framework) => NativeLibrary.Load($"/System/Library/Frameworks/{framework}.framework/{framework}");

    public static nint Class(string name)
    {
        _ = s_foundation;
        fixed (byte* text = Encoding.UTF8.GetBytes(name + "\0"))
        {
            var found = objc_getClass(text);
            return found != 0 ? found : throw new NotSupportedException($"There is no Objective-C class {name} here.");
        }
    }

    public static nint Selector(string name)
    {
        fixed (byte* text = Encoding.UTF8.GetBytes(name + "\0")) return sel_registerName(text);
    }

    // A class of our own: its name, the class it adds to, and its methods, each a selector, a
    // function of ours that takes the object and the selector first, and the method's types as
    // the runtime writes them ("v@:@": nothing back, the object, the selector, one object). A
    // protocol it says it keeps is one the system then asks it by.
    public static nint MakeClass(string name, string super, string? protocol, params (string Selector, nint Function, string Types)[] methods)
    {
        nint made;
        fixed (byte* text = Encoding.UTF8.GetBytes(name + "\0")) made = objc_allocateClassPair(Class(super), text, 0);
        if (made == 0) throw new InvalidOperationException($"The Objective-C class {name} could not be made (is there one already?).");

        foreach (var (selector, function, types) in methods)
        {
            fixed (byte* text = Encoding.UTF8.GetBytes(types + "\0"))
            {
                if (class_addMethod(made, Selector(selector), (void*)function, text) == 0)
                    throw new InvalidOperationException($"{name} could not be given {selector}.");
            }
        }

        if (protocol != null)
        {
            fixed (byte* text = Encoding.UTF8.GetBytes(protocol + "\0"))
            {
                var kept = objc_getProtocol(text);
                if (kept != 0) class_addProtocol(made, kept);
            }
        }

        objc_registerClassPair(made);
        return made;
    }

    // ------------------------------------------------------------ messages, by their shape

    public static nint Get(nint to, nint selector) => ((delegate* unmanaged<nint, nint, nint>)s_send)(to, selector);
    public static nint Get(nint to, nint selector, nint a) => ((delegate* unmanaged<nint, nint, nint, nint>)s_send)(to, selector, a);
    public static nint Get(nint to, nint selector, nint a, nint b) => ((delegate* unmanaged<nint, nint, nint, nint, nint>)s_send)(to, selector, a, b);
    public static nint Get(nint to, nint selector, nint a, nint b, nint c) => ((delegate* unmanaged<nint, nint, nint, nint, nint, nint>)s_send)(to, selector, a, b, c);
    public static nint Get(nint to, nint selector, nuint a) => ((delegate* unmanaged<nint, nint, nuint, nint>)s_send)(to, selector, a);
    public static nint Get(nint to, nint selector, NSRect a) => ((delegate* unmanaged<nint, nint, NSRect, nint>)s_send)(to, selector, a);

    public static void Set(nint to, nint selector) => ((delegate* unmanaged<nint, nint, void>)s_send)(to, selector);
    public static void Set(nint to, nint selector, nint a) => ((delegate* unmanaged<nint, nint, nint, void>)s_send)(to, selector, a);
    public static void Set(nint to, nint selector, nint a, nint b) => ((delegate* unmanaged<nint, nint, nint, nint, void>)s_send)(to, selector, a, b);
    public static void Set(nint to, nint selector, nuint a) => ((delegate* unmanaged<nint, nint, nuint, void>)s_send)(to, selector, a);
    public static void Set(nint to, nint selector, bool a) => ((delegate* unmanaged<nint, nint, byte, void>)s_send)(to, selector, a ? (byte)1 : (byte)0);
    public static void Set(nint to, nint selector, double a) => ((delegate* unmanaged<nint, nint, double, void>)s_send)(to, selector, a);
    public static void Set(nint to, nint selector, NSSize a) => ((delegate* unmanaged<nint, nint, NSSize, void>)s_send)(to, selector, a);
    public static void Set(nint to, nint selector, NSPoint a) => ((delegate* unmanaged<nint, nint, NSPoint, void>)s_send)(to, selector, a);
    public static void Set(nint to, nint selector, NSRect a) => ((delegate* unmanaged<nint, nint, NSRect, void>)s_send)(to, selector, a);
    public static void Set(nint to, nint selector, NSRect a, bool b) => ((delegate* unmanaged<nint, nint, NSRect, byte, void>)s_send)(to, selector, a, b ? (byte)1 : (byte)0);
    public static void Set(nint to, nint selector, NSRect a, nint b) => ((delegate* unmanaged<nint, nint, NSRect, nint, void>)s_send)(to, selector, a, b);

    public static bool Flag(nint to, nint selector) => ((delegate* unmanaged<nint, nint, byte>)s_send)(to, selector) != 0;
    public static bool Flag(nint to, nint selector, nint a) => ((delegate* unmanaged<nint, nint, nint, byte>)s_send)(to, selector, a) != 0;
    public static bool Flag(nint to, nint selector, nint a, nint b) => ((delegate* unmanaged<nint, nint, nint, nint, byte>)s_send)(to, selector, a, b) != 0;
    public static nuint Number(nint to, nint selector) => ((delegate* unmanaged<nint, nint, nuint>)s_send)(to, selector);
    public static double Real(nint to, nint selector) => ((delegate* unmanaged<nint, nint, double>)s_send)(to, selector);
    public static ushort Short(nint to, nint selector) => ((delegate* unmanaged<nint, nint, ushort>)s_send)(to, selector);
    public static ushort CharacterAt(nint to, nint selector, nuint index) => ((delegate* unmanaged<nint, nint, nuint, ushort>)s_send)(to, selector, index);

    public static NSRect GetRect(nint to, nint selector) => ((delegate* unmanaged<nint, nint, NSRect>)s_send)(to, selector);
    public static NSRect GetRect(nint to, nint selector, NSRect a) => ((delegate* unmanaged<nint, nint, NSRect, NSRect>)s_send)(to, selector, a);
    public static NSRect GetRect(nint to, nint selector, NSRect a, nint b) => ((delegate* unmanaged<nint, nint, NSRect, nint, NSRect>)s_send)(to, selector, a, b);
    public static NSPoint GetPoint(nint to, nint selector) => ((delegate* unmanaged<nint, nint, NSPoint>)s_send)(to, selector);
    public static NSPoint GetPoint(nint to, nint selector, NSPoint a, nint b) => ((delegate* unmanaged<nint, nint, NSPoint, nint, NSPoint>)s_send)(to, selector, a, b);

    // -[NSWindow initWithContentRect:styleMask:backing:defer:]
    public static nint InitWindow(nint to, nint selector, NSRect content, nuint style, nuint backing, bool defer) =>
        ((delegate* unmanaged<nint, nint, NSRect, nuint, nuint, byte, nint>)s_send)(to, selector, content, style, backing, defer ? (byte)1 : (byte)0);

    // -[NSTrackingArea initWithRect:options:owner:userInfo:]
    public static nint InitTrackingArea(nint to, nint selector, NSRect rect, nuint options, nint owner, nint userInfo) =>
        ((delegate* unmanaged<nint, nint, NSRect, nuint, nint, nint, nint>)s_send)(to, selector, rect, options, owner, userInfo);

    // -[NSApplication nextEventMatchingMask:untilDate:inMode:dequeue:]
    public static nint NextEvent(nint to, nint selector, nuint mask, nint until, nint mode, bool dequeue) =>
        ((delegate* unmanaged<nint, nint, nuint, nint, nint, byte, nint>)s_send)(to, selector, mask, until, mode, dequeue ? (byte)1 : (byte)0);

    // +[NSTimer timerWithTimeInterval:target:selector:userInfo:repeats:]
    public static nint Timer(nint to, nint selector, double interval, nint target, nint action, nint userInfo, bool repeats) =>
        ((delegate* unmanaged<nint, nint, double, nint, nint, nint, byte, nint>)s_send)(to, selector, interval, target, action, userInfo, repeats ? (byte)1 : (byte)0);

    // ------------------------------------------------------------ objects and text

    private static readonly nint s_alloc = Selector("alloc");
    private static readonly nint s_init = Selector("init");
    private static readonly nint s_stringWithUTF8String = Selector("stringWithUTF8String:");
    private static readonly nint s_UTF8String = Selector("UTF8String");
    private static readonly nint s_string = Selector("string");
    private static readonly nint s_isKindOfClass = Selector("isKindOfClass:");
    private static nint s_NSString;
    private static nint s_NSAttributedString;

    public static nint Alloc(nint type) => Get(type, s_alloc);

    // A new object of a class, which the caller owns.
    public static nint New(nint type) => Get(Get(type, s_alloc), s_init);

    // An NSString of a pool's: good until the pool it was made in is popped.
    public static nint Text(string text)
    {
        if (s_NSString == 0) s_NSString = Class("NSString");
        fixed (byte* bytes = Encoding.UTF8.GetBytes(text + "\0")) return Get(s_NSString, s_stringWithUTF8String, (nint)bytes);
    }

    // An NSString from UTF-8 bytes that end with a zero, made without a managed string.
    public static nint Text(byte* utf8)
    {
        if (s_NSString == 0) s_NSString = Class("NSString");
        return Get(s_NSString, s_stringWithUTF8String, (nint)utf8);
    }

    // What an NSString says; and, of what may be an NSAttributedString (text an input method
    // hands over is either), its string.
    public static string Text(nint text)
    {
        if (text == 0) return "";
        if (s_NSAttributedString == 0) s_NSAttributedString = Class("NSAttributedString");
        if (Flag(text, s_isKindOfClass, s_NSAttributedString)) text = Get(text, s_string);
        return Marshal.PtrToStringUTF8(Get(text, s_UTF8String)) ?? "";
    }
}
