//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Runtime.InteropServices;
using NoZ.Platform.Apple;

namespace NoZ.Platform.Metal;

// Metal, as far as the driver calls it. Metal is Objective-C: a call is a message sent to an
// object, which in C is objc_msgSend(object, selector, arguments) with the function cast to the
// message's own signature. Each message the driver sends is a function here with that signature
// written out and its selector looked up once, when this class is first used; nothing is looked
// up while frames are drawn. The runtime itself (classes, selectors, retain and release, pools,
// objc_msgSend) is src/NoZ.Apple/ObjC.cs, shared with the macOS platform. There is no
// package of bindings: this compiles anywhere and runs where libobjc and Metal are.
//
// Three things are kept out on purpose. Nothing here returns a struct (objc_msgSend has another
// entry point for some of those on x86-64). Nothing takes a block (Metal's callbacks): the
// driver waits on a command buffer or asks its status instead. And nothing is left in an
// autorelease pool: what Metal hands back autoreleased is retained inside a pool of the call's
// own (Kept), so whoever holds an object here owns it and releases it.
internal static unsafe class Metal
{
    private const string Framework = "/System/Library/Frameworks/Metal.framework/Metal";

    [DllImport(Framework, EntryPoint = "MTLCreateSystemDefaultDevice")] public static extern nint CreateSystemDefaultDevice();

    // Metal's classes are found only once the framework is in the process: loaded before the
    // first class below is asked for.
    private static readonly nint s_framework = ObjC.Load("Metal");

    private static readonly nint s_send = ObjC.Send;

    public static nint Retain(nint value) => ObjC.Retain(value);
    public static void Release(nint value) => ObjC.Release(value);
    public static nint PoolPush() => ObjC.PoolPush();
    public static void PoolPop(nint pool) => ObjC.PoolPop(pool);

    private static nint Class(string name) => ObjC.Class(name);
    private static nint Selector(string name) => ObjC.Selector(name);

    // ------------------------------------------------------------ numbers

    public const nuint PixelFormatInvalid = 0;
    public const nuint PixelFormatR8Unorm = 10;
    public const nuint PixelFormatRG8Unorm = 30;
    public const nuint PixelFormatR32Uint = 53;
    public const nuint PixelFormatR32Float = 55;
    public const nuint PixelFormatRGBA8Unorm = 70;
    public const nuint PixelFormatBGRA8Unorm = 80;
    public const nuint PixelFormatRG32Float = 105;
    public const nuint PixelFormatRGBA16Float = 115;
    public const nuint PixelFormatRGBA32Float = 125;
    public const nuint PixelFormatDepth32Float = 252;

    public const nuint VertexFormatUChar4 = 3;
    public const nuint VertexFormatUChar4Normalized = 9;
    public const nuint VertexFormatFloat = 28;          // Float2, Float3, Float4 follow
    public const nuint VertexFormatInt = 32;            // Int2, Int3, Int4 follow

    public const nuint TextureType2D = 2;
    public const nuint TextureType2DArray = 3;
    public const nuint TextureType2DMultisample = 4;

    public const nuint TextureUsageShaderRead = 1;
    public const nuint TextureUsageRenderTarget = 4;
    public const nuint TextureUsagePixelFormatView = 0x10;

    public const nuint StorageModeShared = 0;
    public const nuint StorageModePrivate = 2;
    public const nuint ResourceStorageModeShared = 0;
    public const nuint ResourceStorageModePrivate = 32;

    public const nuint LoadActionDontCare = 0;
    public const nuint LoadActionLoad = 1;
    public const nuint LoadActionClear = 2;
    public const nuint StoreActionDontCare = 0;
    public const nuint StoreActionStore = 1;
    public const nuint StoreActionMultisampleResolve = 2;
    public const nuint StoreActionStoreAndMultisampleResolve = 3;
    public const nuint DepthResolveFilterMax = 2;

    public const nuint CullModeNone = 0;
    public const nuint WindingCounterClockwise = 1;
    public const nuint PrimitiveTypeTriangle = 3;
    public const nuint IndexTypeUInt16 = 0;
    public const nuint IndexTypeUInt32 = 1;

    public const nuint CompareFunctionNever = 0;
    public const nuint CompareFunctionLess = 1;
    public const nuint CompareFunctionGreater = 4;
    public const nuint CompareFunctionGreaterEqual = 6;
    public const nuint CompareFunctionAlways = 7;

    public const nuint BlendFactorZero = 0;
    public const nuint BlendFactorOne = 1;
    public const nuint BlendFactorSourceAlpha = 4;
    public const nuint BlendFactorOneMinusSourceAlpha = 5;
    public const nuint BlendFactorDestinationColor = 6;
    public const nuint BlendFactorDestinationAlpha = 8;
    public const nuint BlendOperationAdd = 0;
    public const nuint BlendOperationMax = 4;

    public const nuint SamplerFilterNearest = 0;
    public const nuint SamplerFilterLinear = 1;
    public const nuint SamplerMipFilterNotMipmapped = 0;
    public const nuint SamplerAddressModeClampToEdge = 0;
    public const nuint SamplerAddressModeClampToBorderColor = 5;
    public const nuint SamplerBorderColorTransparentBlack = 0;

    public const nuint CommandBufferStatusCompleted = 4;
    public const nuint CommandBufferStatusError = 5;

    public const nuint VertexStepFunctionPerVertex = 1;
    public const nuint VertexStepFunctionPerInstance = 2;

    public const nint MathModeSafe = 0;
    public const nint MathModeFast = 2;

    // ------------------------------------------------------------ structs

    [StructLayout(LayoutKind.Sequential)]
    public struct Size2D { public double Width, Height; }

    [StructLayout(LayoutKind.Sequential)]
    public struct Viewport { public double X, Y, Width, Height, Near, Far; }

    [StructLayout(LayoutKind.Sequential)]
    public struct ScissorRect { public nuint X, Y, Width, Height; }

    [StructLayout(LayoutKind.Sequential)]
    public struct ClearColor { public double Red, Green, Blue, Alpha; }

    [StructLayout(LayoutKind.Sequential)]
    public struct Origin { public nuint X, Y, Z; }

    [StructLayout(LayoutKind.Sequential)]
    public struct Size { public nuint Width, Height, Depth; }

    [StructLayout(LayoutKind.Sequential)]
    public struct Range { public nuint Location, Length; }

    // ------------------------------------------------------------ shapes

    // The signatures messages come in. A message below is one of these with its selector.
    private static nint Get(nint to, nint selector) => ((delegate* unmanaged<nint, nint, nint>)s_send)(to, selector);
    private static nint Get(nint to, nint selector, nint a) => ((delegate* unmanaged<nint, nint, nint, nint>)s_send)(to, selector, a);
    private static nint GetAt(nint to, nint selector, nuint a) => ((delegate* unmanaged<nint, nint, nuint, nint>)s_send)(to, selector, a);
    private static nuint Number(nint to, nint selector) => ((delegate* unmanaged<nint, nint, nuint>)s_send)(to, selector);
    private static bool Flag(nint to, nint selector) => ((delegate* unmanaged<nint, nint, byte>)s_send)(to, selector) != 0;
    private static double Double(nint to, nint selector) => ((delegate* unmanaged<nint, nint, double>)s_send)(to, selector);
    private static void Do(nint to, nint selector) => ((delegate* unmanaged<nint, nint, void>)s_send)(to, selector);
    private static void Set(nint to, nint selector, nint a) => ((delegate* unmanaged<nint, nint, nint, void>)s_send)(to, selector, a);
    private static void SetNumber(nint to, nint selector, nuint a) => ((delegate* unmanaged<nint, nint, nuint, void>)s_send)(to, selector, a);
    private static void SetFlag(nint to, nint selector, bool a) => ((delegate* unmanaged<nint, nint, byte, void>)s_send)(to, selector, (byte)(a ? 1 : 0));
    private static void SetDouble(nint to, nint selector, double a) => ((delegate* unmanaged<nint, nint, double, void>)s_send)(to, selector, a);
    private static void Set(nint to, nint selector, nint a, nint b) => ((delegate* unmanaged<nint, nint, nint, nint, void>)s_send)(to, selector, a, b);
    private static void SetAt(nint to, nint selector, nint a, nuint index) => ((delegate* unmanaged<nint, nint, nint, nuint, void>)s_send)(to, selector, a, index);
    private static void SetAt(nint to, nint selector, nint a, nuint offset, nuint index) => ((delegate* unmanaged<nint, nint, nint, nuint, nuint, void>)s_send)(to, selector, a, offset, index);
    private static void SetAt(nint to, nint selector, nuint offset, nuint index) => ((delegate* unmanaged<nint, nint, nuint, nuint, void>)s_send)(to, selector, offset, index);

    // -------------------------------------------------- objects and text

    private static readonly nint s_respondsToSelector = Selector("respondsToSelector:");
    private static readonly nint s_localizedDescription = Selector("localizedDescription");
    private static readonly nint s_name = Selector("name");
    private static readonly nint s_objectAtIndexedSubscript = Selector("objectAtIndexedSubscript:");
    private static readonly nint s_setLabel = Selector("setLabel:");

    // A new object of a class, which the caller owns.
    private static nint New(nint type) => ObjC.New(type);

    public static bool Responds(nint to, string selector) => ((delegate* unmanaged<nint, nint, nint, byte>)s_send)(to, s_respondsToSelector, Selector(selector)) != 0;

    // An NSString of a pool's: good until the pool it was made in is popped.
    private static nint Text(string text) => ObjC.Text(text);

    // stringWithUTF8String: reads to the terminating zero, which the caller's bytes have.
    private static nint Text(byte* utf8, int length) => ObjC.Text(utf8);

    private static string Text(nint text) => ObjC.Text(text);

    public static string Name(nint named)
    {
        var pool = PoolPush();
        var name = Text(Get(named, s_name));
        PoolPop(pool);
        return name;
    }

    // A label made once and kept, for what is labelled every frame (a command buffer, an
    // encoder): a label given as a string is made again each time.
    public static nint KeptLabel(string label)
    {
        var pool = PoolPush();
        var kept = Retain(Text(label));
        PoolPop(pool);
        return kept;
    }

    public static void SetKeptLabel(nint to, nint label)
    {
        if (to == 0 || label == 0) return;
        var pool = PoolPush();
        Set(to, s_setLabel, label);
        PoolPop(pool);
    }

    public static void SetLabel(nint to, string? label)
    {
        if (to == 0 || string.IsNullOrEmpty(label)) return;
        var pool = PoolPush();
        Set(to, s_setLabel, Text(label));
        PoolPop(pool);
    }

    // ------------------------------------------------------------- device

    private static readonly nint s_newCommandQueue = Selector("newCommandQueue");
    private static readonly nint s_newBufferWithLength = Selector("newBufferWithLength:options:");
    private static readonly nint s_newTextureWithDescriptor = Selector("newTextureWithDescriptor:");
    private static readonly nint s_newSamplerStateWithDescriptor = Selector("newSamplerStateWithDescriptor:");
    private static readonly nint s_newDepthStencilStateWithDescriptor = Selector("newDepthStencilStateWithDescriptor:");
    private static readonly nint s_newLibraryWithSource = Selector("newLibraryWithSource:options:error:");
    private static readonly nint s_newRenderPipelineState = Selector("newRenderPipelineStateWithDescriptor:error:");
    private static readonly nint s_supportsTextureSampleCount = Selector("supportsTextureSampleCount:");
    private static readonly nint s_supports32BitFloatFiltering = Selector("supports32BitFloatFiltering");

    public static nint NewCommandQueue(nint device) => Get(device, s_newCommandQueue);

    public static nint NewBuffer(nint device, nuint length, nuint options) =>
        ((delegate* unmanaged<nint, nint, nuint, nuint, nint>)s_send)(device, s_newBufferWithLength, length, options);

    public static nint NewTexture(nint device, nint descriptor) => Get(device, s_newTextureWithDescriptor, descriptor);
    public static nint NewSamplerState(nint device, nint descriptor) => Get(device, s_newSamplerStateWithDescriptor, descriptor);
    public static nint NewDepthStencilState(nint device, nint descriptor) => Get(device, s_newDepthStencilStateWithDescriptor, descriptor);

    public static bool SupportsTextureSampleCount(nint device, int count) =>
        ((delegate* unmanaged<nint, nint, nuint, byte>)s_send)(device, s_supportsTextureSampleCount, (nuint)count) != 0;

    public static bool Supports32BitFloatFiltering(nint device) => Responds(device, "supports32BitFloatFiltering") && Flag(device, s_supports32BitFloatFiltering);

    // A library of the functions in a source (UTF-8, zero-terminated), or zero with what the
    // compiler said. With a library, `said` holds the compiler's warnings, if any.
    public static nint NewLibrary(nint device, byte* source, nint options, out string said)
    {
        var pool = PoolPush();
        nint error = 0;
        var library = ((delegate* unmanaged<nint, nint, nint, nint, nint*, nint>)s_send)(device, s_newLibraryWithSource, Text(source, 0), options, &error);
        said = Text(error == 0 ? 0 : Get(error, s_localizedDescription));
        PoolPop(pool);
        return library;
    }

    public static nint NewRenderPipelineState(nint device, nint descriptor, out string said)
    {
        var pool = PoolPush();
        nint error = 0;
        var pipeline = ((delegate* unmanaged<nint, nint, nint, nint*, nint>)s_send)(device, s_newRenderPipelineState, descriptor, &error);
        said = Text(error == 0 ? 0 : Get(error, s_localizedDescription));
        PoolPop(pool);
        return pipeline;
    }

    // ------------------------------------------------- shaders, pipelines

    private static readonly nint s_MTLCompileOptions = Class("MTLCompileOptions");
    private static readonly nint s_MTLRenderPipelineDescriptor = Class("MTLRenderPipelineDescriptor");
    private static readonly nint s_MTLVertexDescriptor = Class("MTLVertexDescriptor");
    private static readonly nint s_MTLDepthStencilDescriptor = Class("MTLDepthStencilDescriptor");
    private static readonly nint s_MTLSamplerDescriptor = Class("MTLSamplerDescriptor");

    private static readonly nint s_setFastMathEnabled = Selector("setFastMathEnabled:");
    private static readonly nint s_setMathMode = Selector("setMathMode:");
    private static readonly nint s_newFunctionWithName = Selector("newFunctionWithName:");
    private static readonly nint s_setVertexFunction = Selector("setVertexFunction:");
    private static readonly nint s_setFragmentFunction = Selector("setFragmentFunction:");
    private static readonly nint s_setVertexDescriptor = Selector("setVertexDescriptor:");
    private static readonly nint s_colorAttachments = Selector("colorAttachments");
    private static readonly nint s_setPixelFormat = Selector("setPixelFormat:");
    private static readonly nint s_setWriteMask = Selector("setWriteMask:");
    private static readonly nint s_setBlendingEnabled = Selector("setBlendingEnabled:");
    private static readonly nint s_setSourceRGBBlendFactor = Selector("setSourceRGBBlendFactor:");
    private static readonly nint s_setDestinationRGBBlendFactor = Selector("setDestinationRGBBlendFactor:");
    private static readonly nint s_setRgbBlendOperation = Selector("setRgbBlendOperation:");
    private static readonly nint s_setSourceAlphaBlendFactor = Selector("setSourceAlphaBlendFactor:");
    private static readonly nint s_setDestinationAlphaBlendFactor = Selector("setDestinationAlphaBlendFactor:");
    private static readonly nint s_setAlphaBlendOperation = Selector("setAlphaBlendOperation:");
    private static readonly nint s_setDepthAttachmentPixelFormat = Selector("setDepthAttachmentPixelFormat:");
    private static readonly nint s_setRasterSampleCount = Selector("setRasterSampleCount:");
    private static readonly nint s_attributes = Selector("attributes");
    private static readonly nint s_layouts = Selector("layouts");
    private static readonly nint s_setFormat = Selector("setFormat:");
    private static readonly nint s_setOffset = Selector("setOffset:");
    private static readonly nint s_setBufferIndex = Selector("setBufferIndex:");
    private static readonly nint s_setStride = Selector("setStride:");
    private static readonly nint s_setStepFunction = Selector("setStepFunction:");
    private static readonly nint s_setStepRate = Selector("setStepRate:");
    private static readonly nint s_setDepthCompareFunction = Selector("setDepthCompareFunction:");
    private static readonly nint s_setDepthWriteEnabled = Selector("setDepthWriteEnabled:");
    private static readonly nint s_setMinFilter = Selector("setMinFilter:");
    private static readonly nint s_setMagFilter = Selector("setMagFilter:");
    private static readonly nint s_setMipFilter = Selector("setMipFilter:");
    private static readonly nint s_setSAddressMode = Selector("setSAddressMode:");
    private static readonly nint s_setTAddressMode = Selector("setTAddressMode:");
    private static readonly nint s_setRAddressMode = Selector("setRAddressMode:");
    private static readonly nint s_setCompareFunction = Selector("setCompareFunction:");
    private static readonly nint s_setBorderColor = Selector("setBorderColor:");

    // Compile options: the arithmetic a shader wrote kept as written, or (`fast`, Metal's own
    // default) with the compiler free to rearrange it and to take NaN and infinity as never there.
    public static nint NewCompileOptions(bool fast)
    {
        var options = New(s_MTLCompileOptions);
        if (Responds(options, "setMathMode:")) ((delegate* unmanaged<nint, nint, nint, void>)s_send)(options, s_setMathMode, fast ? MathModeFast : MathModeSafe);
        else SetFlag(options, s_setFastMathEnabled, fast);
        return options;
    }

    public static nint NewFunction(nint library, string name)
    {
        var pool = PoolPush();
        var function = Get(library, s_newFunctionWithName, Text(name));
        PoolPop(pool);
        return function;
    }

    public static nint NewRenderPipelineDescriptor() => New(s_MTLRenderPipelineDescriptor);
    public static void SetVertexFunction(nint descriptor, nint function) => Set(descriptor, s_setVertexFunction, function);
    public static void SetFragmentFunction(nint descriptor, nint function) => Set(descriptor, s_setFragmentFunction, function);
    public static void SetVertexDescriptor(nint descriptor, nint vertices) => Set(descriptor, s_setVertexDescriptor, vertices);
    public static void SetDepthAttachmentPixelFormat(nint descriptor, nuint format) => SetNumber(descriptor, s_setDepthAttachmentPixelFormat, format);
    public static void SetRasterSampleCount(nint descriptor, int count) => SetNumber(descriptor, s_setRasterSampleCount, (nuint)count);

    // The first colour attachment of a pipeline descriptor or of a pass descriptor: the
    // descriptor's own, not the caller's to release.
    public static nint ColorAttachment(nint descriptor) => GetAt(Get(descriptor, s_colorAttachments), s_objectAtIndexedSubscript, 0);

    public static void SetPixelFormat(nint to, nuint format) => SetNumber(to, s_setPixelFormat, format);
    // MTLColorWriteMask: None 0, All 0xF.
    public static void SetWriteMask(nint attachment, nuint mask) => SetNumber(attachment, s_setWriteMask, mask);

    public static void SetBlend(nint attachment, nuint sourceColor, nuint destinationColor, nuint sourceAlpha, nuint destinationAlpha, nuint operation) =>
        SetBlend(attachment, sourceColor, destinationColor, sourceAlpha, destinationAlpha, operation, operation);

    public static void SetBlend(nint attachment, nuint sourceColor, nuint destinationColor, nuint sourceAlpha, nuint destinationAlpha, nuint operation, nuint alphaOperation)
    {
        SetFlag(attachment, s_setBlendingEnabled, true);
        SetNumber(attachment, s_setSourceRGBBlendFactor, sourceColor);
        SetNumber(attachment, s_setDestinationRGBBlendFactor, destinationColor);
        SetNumber(attachment, s_setRgbBlendOperation, operation);
        SetNumber(attachment, s_setSourceAlphaBlendFactor, sourceAlpha);
        SetNumber(attachment, s_setDestinationAlphaBlendFactor, destinationAlpha);
        SetNumber(attachment, s_setAlphaBlendOperation, alphaOperation);
    }

    public static nint NewVertexDescriptor() => New(s_MTLVertexDescriptor);

    public static void SetVertexAttribute(nint descriptor, int location, nuint format, int offset, int buffer)
    {
        var attribute = GetAt(Get(descriptor, s_attributes), s_objectAtIndexedSubscript, (nuint)location);
        SetNumber(attribute, s_setFormat, format);
        SetNumber(attribute, s_setOffset, (nuint)offset);
        SetNumber(attribute, s_setBufferIndex, (nuint)buffer);
    }

    public static void SetVertexLayout(nint descriptor, int buffer, int stride, nuint step)
    {
        var layout = GetAt(Get(descriptor, s_layouts), s_objectAtIndexedSubscript, (nuint)buffer);
        SetNumber(layout, s_setStride, (nuint)stride);
        SetNumber(layout, s_setStepFunction, step);
        SetNumber(layout, s_setStepRate, 1);
    }

    public static nint NewDepthStencilDescriptor(nuint compare, bool write)
    {
        var descriptor = New(s_MTLDepthStencilDescriptor);
        SetNumber(descriptor, s_setDepthCompareFunction, compare);
        SetFlag(descriptor, s_setDepthWriteEnabled, write);
        return descriptor;
    }

    // Clamped to the edge (or, with `border`, to transparent black: depth 0, the far plane under
    // reversed-Z), one level. With `compare`, a sampler that compares what it reads with the
    // value sample_compare gives it, as a shadow map is read.
    public static nint NewSamplerDescriptor(nuint filter, bool border = false, nuint compare = CompareFunctionNever, bool useCompare = false)
    {
        var descriptor = New(s_MTLSamplerDescriptor);
        if (useCompare) SetNumber(descriptor, s_setCompareFunction, compare);
        SetNumber(descriptor, s_setMinFilter, filter);
        SetNumber(descriptor, s_setMagFilter, filter);
        SetNumber(descriptor, s_setMipFilter, SamplerMipFilterNotMipmapped);
        var address = border ? SamplerAddressModeClampToBorderColor : SamplerAddressModeClampToEdge;
        SetNumber(descriptor, s_setSAddressMode, address);
        SetNumber(descriptor, s_setTAddressMode, address);
        SetNumber(descriptor, s_setRAddressMode, address);
        if (border) SetNumber(descriptor, s_setBorderColor, SamplerBorderColorTransparentBlack);
        return descriptor;
    }

    // ------------------------------------------------------------ textures

    private static readonly nint s_MTLTextureDescriptor = Class("MTLTextureDescriptor");
    private static readonly nint s_setTextureType = Selector("setTextureType:");
    private static readonly nint s_setWidth = Selector("setWidth:");
    private static readonly nint s_setHeight = Selector("setHeight:");
    private static readonly nint s_setArrayLength = Selector("setArrayLength:");
    private static readonly nint s_setSampleCount = Selector("setSampleCount:");
    private static readonly nint s_setUsage = Selector("setUsage:");
    private static readonly nint s_setStorageMode = Selector("setStorageMode:");
    private static readonly nint s_newTextureView = Selector("newTextureViewWithPixelFormat:textureType:levels:slices:");
    private static readonly nint s_contents = Selector("contents");

    public static nint NewTextureDescriptor(nuint type, nuint format, int width, int height, int layers, int samples, nuint usage, nuint storage = StorageModePrivate)
    {
        var descriptor = New(s_MTLTextureDescriptor);
        SetNumber(descriptor, s_setTextureType, type);
        SetNumber(descriptor, s_setPixelFormat, format);
        SetNumber(descriptor, s_setWidth, (nuint)Math.Max(1, width));
        SetNumber(descriptor, s_setHeight, (nuint)Math.Max(1, height));
        if (type == TextureType2DArray) SetNumber(descriptor, s_setArrayLength, (nuint)Math.Max(1, layers));
        if (samples > 1) SetNumber(descriptor, s_setSampleCount, (nuint)samples);
        SetNumber(descriptor, s_setUsage, usage);
        SetNumber(descriptor, s_setStorageMode, storage);
        return descriptor;
    }

    // Slices `first` .. `first + count` of a texture looked at as another kind (a 2D texture as
    // an array of one, an array's first layer as 2D), which the caller owns.
    public static nint NewTextureView(nint texture, nuint format, nuint type, int first, int count) =>
        ((delegate* unmanaged<nint, nint, nuint, nuint, Range, Range, nint>)s_send)(texture, s_newTextureView, format, type,
            new Range { Length = 1 }, new Range { Location = (nuint)first, Length = (nuint)count });

    public static byte* Contents(nint buffer) => (byte*)Get(buffer, s_contents);

    // ------------------------------------------------------ command buffers

    private static readonly nint s_commandBuffer = Selector("commandBuffer");
    private static readonly nint s_renderCommandEncoder = Selector("renderCommandEncoderWithDescriptor:");
    private static readonly nint s_blitCommandEncoder = Selector("blitCommandEncoder");
    private static readonly nint s_presentDrawable = Selector("presentDrawable:");
    private static readonly nint s_commit = Selector("commit");
    private static readonly nint s_waitUntilCompleted = Selector("waitUntilCompleted");
    private static readonly nint s_status = Selector("status");
    private static readonly nint s_error = Selector("error");
    private static readonly nint s_endEncoding = Selector("endEncoding");

    // What Metal hands back autoreleased, kept: the caller owns it.
    private static nint Kept(nint to, nint selector)
    {
        var pool = PoolPush();
        var value = Get(to, selector);
        if (value != 0) Retain(value);
        PoolPop(pool);
        return value;
    }

    private static nint Kept(nint to, nint selector, nint a)
    {
        var pool = PoolPush();
        var value = Get(to, selector, a);
        if (value != 0) Retain(value);
        PoolPop(pool);
        return value;
    }

    public static nint NewCommandBuffer(nint queue) => Kept(queue, s_commandBuffer);
    public static nint NewRenderCommandEncoder(nint commandBuffer, nint pass) => Kept(commandBuffer, s_renderCommandEncoder, pass);
    public static nint NewBlitCommandEncoder(nint commandBuffer) => Kept(commandBuffer, s_blitCommandEncoder);

    // In a pool of its own: presentDrawable: makes an autoreleased dictionary each time.
    public static void PresentDrawable(nint commandBuffer, nint drawable)
    {
        var pool = PoolPush();
        Set(commandBuffer, s_presentDrawable, drawable);
        PoolPop(pool);
    }

    // In a pool of its own: a command buffer's commit autoreleases.
    public static void Commit(nint commandBuffer)
    {
        var pool = PoolPush();
        Do(commandBuffer, s_commit);
        PoolPop(pool);
    }

    public static void WaitUntilCompleted(nint commandBuffer) => Do(commandBuffer, s_waitUntilCompleted);

    private static readonly nint s_gpuStartTime = Selector("GPUStartTime");
    private static readonly nint s_gpuEndTime = Selector("GPUEndTime");

    // When the GPU started and finished a completed command buffer: host seconds (mach time,
    // CACurrentMediaTime's clock); 0 when it never ran.
    public static double GpuStartTime(nint commandBuffer) => Double(commandBuffer, s_gpuStartTime);
    public static double GpuEndTime(nint commandBuffer) => Double(commandBuffer, s_gpuEndTime);
    public static nuint Status(nint commandBuffer) => Number(commandBuffer, s_status);

    public static string Error(nint commandBuffer)
    {
        var pool = PoolPush();
        var error = Get(commandBuffer, s_error);
        var text = Text(error == 0 ? 0 : Get(error, s_localizedDescription));
        PoolPop(pool);
        return text;
    }

    public static void EndEncoding(nint encoder) => Do(encoder, s_endEncoding);

    // -------------------------------------------------------------- passes

    private static readonly nint s_MTLRenderPassDescriptor = Class("MTLRenderPassDescriptor");
    private static readonly nint s_depthAttachment = Selector("depthAttachment");
    private static readonly nint s_setTexture = Selector("setTexture:");
    private static readonly nint s_setResolveTexture = Selector("setResolveTexture:");
    private static readonly nint s_setLoadAction = Selector("setLoadAction:");
    private static readonly nint s_setStoreAction = Selector("setStoreAction:");
    private static readonly nint s_setClearColor = Selector("setClearColor:");
    private static readonly nint s_setClearDepth = Selector("setClearDepth:");
    private static readonly nint s_setDepthResolveFilter = Selector("setDepthResolveFilter:");

    public static nint NewRenderPassDescriptor() => New(s_MTLRenderPassDescriptor);
    public static nint DepthAttachment(nint pass) => Get(pass, s_depthAttachment);

    public static void SetAttachment(nint attachment, nint texture, nint resolve, nuint load, nuint store)
    {
        Set(attachment, s_setTexture, texture);
        if (resolve != 0) Set(attachment, s_setResolveTexture, resolve);
        SetNumber(attachment, s_setLoadAction, load);
        SetNumber(attachment, s_setStoreAction, store);
    }

    public static void SetClearColor(nint attachment, ClearColor color) => ((delegate* unmanaged<nint, nint, ClearColor, void>)s_send)(attachment, s_setClearColor, color);
    public static void SetClearDepth(nint attachment, double depth) => SetDouble(attachment, s_setClearDepth, depth);
    public static void SetDepthResolveFilter(nint attachment, nuint filter) => SetNumber(attachment, s_setDepthResolveFilter, filter);

    // ------------------------------------------------------------- drawing

    private static readonly nint s_setRenderPipelineState = Selector("setRenderPipelineState:");
    private static readonly nint s_setDepthStencilState = Selector("setDepthStencilState:");
    private static readonly nint s_setCullMode = Selector("setCullMode:");
    private static readonly nint s_setFrontFacingWinding = Selector("setFrontFacingWinding:");
    private static readonly nint s_setViewport = Selector("setViewport:");
    private static readonly nint s_setScissorRect = Selector("setScissorRect:");
    private static readonly nint s_setVertexBuffer = Selector("setVertexBuffer:offset:atIndex:");
    private static readonly nint s_setVertexBufferOffset = Selector("setVertexBufferOffset:atIndex:");
    private static readonly nint s_setFragmentBuffer = Selector("setFragmentBuffer:offset:atIndex:");
    private static readonly nint s_setFragmentBufferOffset = Selector("setFragmentBufferOffset:atIndex:");
    private static readonly nint s_setVertexTexture = Selector("setVertexTexture:atIndex:");
    private static readonly nint s_setFragmentTexture = Selector("setFragmentTexture:atIndex:");
    private static readonly nint s_setVertexSamplerState = Selector("setVertexSamplerState:atIndex:");
    private static readonly nint s_setFragmentSamplerState = Selector("setFragmentSamplerState:atIndex:");
    private static readonly nint s_drawIndexed = Selector("drawIndexedPrimitives:indexCount:indexType:indexBuffer:indexBufferOffset:instanceCount:baseVertex:baseInstance:");
    private static readonly nint s_drawPrimitives = Selector("drawPrimitives:vertexStart:vertexCount:");

    public static void SetRenderPipelineState(nint encoder, nint pipeline) => Set(encoder, s_setRenderPipelineState, pipeline);
    public static void SetDepthStencilState(nint encoder, nint state) => Set(encoder, s_setDepthStencilState, state);
    public static void SetCullMode(nint encoder, nuint mode) => SetNumber(encoder, s_setCullMode, mode);
    public static void SetFrontFacingWinding(nint encoder, nuint winding) => SetNumber(encoder, s_setFrontFacingWinding, winding);
    public static void SetViewport(nint encoder, Viewport viewport) => ((delegate* unmanaged<nint, nint, Viewport, void>)s_send)(encoder, s_setViewport, viewport);
    public static void SetScissorRect(nint encoder, ScissorRect rect) => ((delegate* unmanaged<nint, nint, ScissorRect, void>)s_send)(encoder, s_setScissorRect, rect);

    public static void SetVertexBuffer(nint encoder, nint buffer, int offset, int index) => SetAt(encoder, s_setVertexBuffer, buffer, (nuint)offset, (nuint)index);
    public static void SetVertexBufferOffset(nint encoder, int offset, int index) => SetAt(encoder, s_setVertexBufferOffset, (nuint)offset, (nuint)index);
    public static void SetFragmentBuffer(nint encoder, nint buffer, int offset, int index) => SetAt(encoder, s_setFragmentBuffer, buffer, (nuint)offset, (nuint)index);
    public static void SetFragmentBufferOffset(nint encoder, int offset, int index) => SetAt(encoder, s_setFragmentBufferOffset, (nuint)offset, (nuint)index);
    public static void SetVertexTexture(nint encoder, nint texture, int index) => SetAt(encoder, s_setVertexTexture, texture, (nuint)index);
    public static void SetFragmentTexture(nint encoder, nint texture, int index) => SetAt(encoder, s_setFragmentTexture, texture, (nuint)index);
    public static void SetVertexSamplerState(nint encoder, nint sampler, int index) => SetAt(encoder, s_setVertexSamplerState, sampler, (nuint)index);
    public static void SetFragmentSamplerState(nint encoder, nint sampler, int index) => SetAt(encoder, s_setFragmentSamplerState, sampler, (nuint)index);

    // Triangles of vertices that come from no buffer: the vertex function makes each from its number.
    public static void DrawPrimitives(nint encoder, int vertexCount) =>
        ((delegate* unmanaged<nint, nint, nuint, nuint, nuint, void>)s_send)(encoder, s_drawPrimitives, PrimitiveTypeTriangle, 0, (nuint)vertexCount);

    public static void DrawIndexed(nint encoder, int indexCount, nuint indexType, nint indexBuffer, int indexOffset, int instanceCount, int baseVertex, int baseInstance) =>
        ((delegate* unmanaged<nint, nint, nuint, nuint, nuint, nint, nuint, nuint, nint, nuint, void>)s_send)(
            encoder, s_drawIndexed, PrimitiveTypeTriangle, (nuint)indexCount, indexType, indexBuffer, (nuint)indexOffset,
            (nuint)instanceCount, baseVertex, (nuint)baseInstance);

    // ------------------------------------------------------------- copying

    private static readonly nint s_copyBufferToBuffer = Selector("copyFromBuffer:sourceOffset:toBuffer:destinationOffset:size:");
    private static readonly nint s_copyBufferToTexture = Selector("copyFromBuffer:sourceOffset:sourceBytesPerRow:sourceBytesPerImage:sourceSize:toTexture:destinationSlice:destinationLevel:destinationOrigin:");
    private static readonly nint s_copyTextureToBuffer = Selector("copyFromTexture:sourceSlice:sourceLevel:sourceOrigin:sourceSize:toBuffer:destinationOffset:destinationBytesPerRow:destinationBytesPerImage:");
    private static readonly nint s_copyTextureToTexture = Selector("copyFromTexture:toTexture:");

    public static void CopyBufferToBuffer(nint blit, nint source, nuint sourceOffset, nint destination, nuint destinationOffset, nuint size) =>
        ((delegate* unmanaged<nint, nint, nint, nuint, nint, nuint, nuint, void>)s_send)(blit, s_copyBufferToBuffer, source, sourceOffset, destination, destinationOffset, size);

    public static void CopyBufferToTexture(nint blit, nint source, nuint sourceOffset, int bytesPerRow, int rows, nint texture, int slice, int x, int y, int width, int height) =>
        ((delegate* unmanaged<nint, nint, nint, nuint, nuint, nuint, Size, nint, nuint, nuint, Origin, void>)s_send)(
            blit, s_copyBufferToTexture, source, sourceOffset, (nuint)bytesPerRow, (nuint)(bytesPerRow * rows),
            new Size { Width = (nuint)width, Height = (nuint)height, Depth = 1 }, texture, (nuint)slice, 0, new Origin { X = (nuint)x, Y = (nuint)y });

    // A whole texture into another of its size, format and sample count.
    public static void CopyTexture(nint blit, nint source, nint destination) => Set(blit, s_copyTextureToTexture, source, destination);

    public static void CopyTextureToBuffer(nint blit, nint texture, int x, int y, int width, int height, nint destination, int bytesPerRow) =>
        ((delegate* unmanaged<nint, nint, nint, nuint, nuint, Origin, Size, nint, nuint, nuint, nuint, void>)s_send)(
            blit, s_copyTextureToBuffer, texture, 0, 0, new Origin { X = (nuint)x, Y = (nuint)y },
            new Size { Width = (nuint)width, Height = (nuint)height, Depth = 1 }, destination, 0, (nuint)bytesPerRow, (nuint)(bytesPerRow * height));

    // ------------------------------------------------- GPU timestamps

    public const nuint CounterSamplingPointAtStageBoundary = 0;
    public const ulong CounterErrorValue = ulong.MaxValue;     // MTLCounterErrorValue
    public const nuint StoreActionUnknown = 4;                 // decided on the encoder before it ends

    private static readonly nint s_MTLCounterSampleBufferDescriptor = Class("MTLCounterSampleBufferDescriptor");
    private static readonly nint s_MTLBlitPassDescriptor = Class("MTLBlitPassDescriptor");
    private static readonly nint s_counterSets = Selector("counterSets");
    private static readonly nint s_count = Selector("count");
    private static readonly nint s_supportsCounterSampling = Selector("supportsCounterSampling:");
    private static readonly nint s_setCounterSet = Selector("setCounterSet:");
    private static readonly nint s_setSampleCount2 = Selector("setSampleCount:");
    private static readonly nint s_newCounterSampleBuffer = Selector("newCounterSampleBufferWithDescriptor:error:");
    private static readonly nint s_sampleBufferAttachments = Selector("sampleBufferAttachments");
    private static readonly nint s_setSampleBuffer = Selector("setSampleBuffer:");
    private static readonly nint s_setStartOfVertexSampleIndex = Selector("setStartOfVertexSampleIndex:");
    private static readonly nint s_setEndOfVertexSampleIndex = Selector("setEndOfVertexSampleIndex:");
    private static readonly nint s_setStartOfFragmentSampleIndex = Selector("setStartOfFragmentSampleIndex:");
    private static readonly nint s_setEndOfFragmentSampleIndex = Selector("setEndOfFragmentSampleIndex:");
    private static readonly nint s_setStartOfEncoderSampleIndex = Selector("setStartOfEncoderSampleIndex:");
    private static readonly nint s_setEndOfEncoderSampleIndex = Selector("setEndOfEncoderSampleIndex:");
    private static readonly nint s_blitCommandEncoderWithDescriptor = Selector("blitCommandEncoderWithDescriptor:");
    private static readonly nint s_resolveCounterRange = Selector("resolveCounterRange:");
    private static readonly nint s_bytes = Selector("bytes");
    private static readonly nint s_length = Selector("length");
    private static readonly nint s_sampleTimestamps = Selector("sampleTimestamps:gpuTimestamp:");
    private static readonly nint s_setColorStoreActionAtIndex = Selector("setColorStoreAction:atIndex:");
    private static readonly nint s_setDepthStoreAction = Selector("setDepthStoreAction:");

    // The device's timestamp counter set ("timestamp"), or zero; the device's own.
    public static nint TimestampCounterSet(nint device)
    {
        if (!Responds(device, "counterSets"))
            return 0;
        var pool = PoolPush();
        nint found = 0;
        var sets = Get(device, s_counterSets);
        var count = sets != 0 ? Number(sets, s_count) : 0;
        for (nuint i = 0; i < count && found == 0; i++)
        {
            var set = GetAt(sets, s_objectAtIndexedSubscript, i);
            if (Text(Get(set, s_name)) == "timestamp")
                found = Retain(set);
        }
        PoolPop(pool);
        return found;
    }

    public static bool SupportsCounterSampling(nint device, nuint point) =>
        Responds(device, "supportsCounterSampling:") &&
        ((delegate* unmanaged<nint, nint, nuint, byte>)s_send)(device, s_supportsCounterSampling, point) != 0;

    // A shared buffer of `count` timestamp samples, which the caller owns; zero (and what Metal
    // said) when it can't be made.
    public static nint NewCounterSampleBuffer(nint device, nint counterSet, int count, out string said)
    {
        var pool = PoolPush();
        var descriptor = New(s_MTLCounterSampleBufferDescriptor);
        Set(descriptor, s_setCounterSet, counterSet);
        SetNumber(descriptor, s_setStorageMode, StorageModeShared);
        SetNumber(descriptor, s_setSampleCount2, (nuint)count);
        nint error = 0;
        var buffer = ((delegate* unmanaged<nint, nint, nint, nint*, nint>)s_send)(device, s_newCounterSampleBuffer, descriptor, &error);
        said = Text(error == 0 ? 0 : Get(error, s_localizedDescription));
        Release(descriptor);
        PoolPop(pool);
        return buffer;
    }

    // A render pass descriptor's samples: when the vertex and fragment stages start and end.
    public static void SetRenderPassSamples(nint pass, nint sampleBuffer, int first, int which = 15)
    {
        var attachment = GetAt(Get(pass, s_sampleBufferAttachments), s_objectAtIndexedSubscript, 0);
        Set(attachment, s_setSampleBuffer, sampleBuffer);
        SetNumber(attachment, s_setStartOfVertexSampleIndex, (which & 1) != 0 ? (nuint)first : nuint.MaxValue);
        SetNumber(attachment, s_setEndOfVertexSampleIndex, (which & 2) != 0 ? (nuint)(first + 1) : nuint.MaxValue);
        SetNumber(attachment, s_setStartOfFragmentSampleIndex, (which & 4) != 0 ? (nuint)(first + 2) : nuint.MaxValue);
        SetNumber(attachment, s_setEndOfFragmentSampleIndex, (which & 8) != 0 ? (nuint)(first + 3) : nuint.MaxValue);
    }

    // A blit encoder whose start and end are sampled (samples first, first + 1), kept.
    public static nint NewTimedBlitCommandEncoder(nint commandBuffer, nint sampleBuffer, int first)
    {
        var descriptor = New(s_MTLBlitPassDescriptor);
        var attachment = GetAt(Get(descriptor, s_sampleBufferAttachments), s_objectAtIndexedSubscript, 0);
        Set(attachment, s_setSampleBuffer, sampleBuffer);
        SetNumber(attachment, s_setStartOfEncoderSampleIndex, (nuint)first);
        SetNumber(attachment, s_setEndOfEncoderSampleIndex, (nuint)(first + 1));
        var encoder = Kept(commandBuffer, s_blitCommandEncoderWithDescriptor, descriptor);
        Release(descriptor);
        return encoder;
    }

    // Samples first .. first + count of a completed buffer into `into` (MTLCounterResultTimestamp,
    // one ulong each; CounterErrorValue where a stage never ran). False if Metal gave nothing.
    public static bool ResolveCounters(nint sampleBuffer, int first, int count, ulong* into)
    {
        var pool = PoolPush();
        var data = ((delegate* unmanaged<nint, nint, Range, nint>)s_send)(sampleBuffer, s_resolveCounterRange,
            new Range { Location = (nuint)first, Length = (nuint)count });
        var ok = false;
        if (data != 0)
        {
            var length = (int)Number(data, s_length);
            var bytes = (byte*)Get(data, s_bytes);
            if (bytes != null && length >= count * sizeof(ulong))
            {
                Buffer.MemoryCopy(bytes, into, count * sizeof(ulong), count * sizeof(ulong));
                ok = true;
            }
        }
        PoolPop(pool);
        return ok;
    }

    // The CPU (nanoseconds) and GPU (timestamp ticks) clocks read together.
    public static void SampleTimestamps(nint device, out ulong cpu, out ulong gpu)
    {
        ulong c = 0, g = 0;
        ((delegate* unmanaged<nint, nint, ulong*, ulong*, void>)s_send)(device, s_sampleTimestamps, &c, &g);
        cpu = c;
        gpu = g;
    }

    // An encoder made with StoreActionUnknown: what its attachments keep, said before it ends.
    public static void SetColorStoreAction(nint encoder, nuint action) => SetAt(encoder, s_setColorStoreActionAtIndex, action, 0);
    public static void SetDepthStoreAction(nint encoder, nuint action) => SetNumber(encoder, s_setDepthStoreAction, action);

    // --------------------------------------------------------------- layer

    private static readonly nint s_setDevice = Selector("setDevice:");
    private static readonly nint s_setFramebufferOnly = Selector("setFramebufferOnly:");
    private static readonly nint s_setDrawableSize = Selector("setDrawableSize:");
    private static readonly nint s_setDisplaySyncEnabled = Selector("setDisplaySyncEnabled:");
    private static readonly nint s_nextDrawable = Selector("nextDrawable");
    private static readonly nint s_texture = Selector("texture");

    public static void SetLayerDevice(nint layer, nint device) => Set(layer, s_setDevice, device);
    public static void SetLayerPixelFormat(nint layer, nuint format) => SetNumber(layer, s_setPixelFormat, format);
    public static void SetLayerFramebufferOnly(nint layer, bool only) => SetFlag(layer, s_setFramebufferOnly, only);
    public static void SetLayerDrawableSize(nint layer, int width, int height) =>
        ((delegate* unmanaged<nint, nint, Size2D, void>)s_send)(layer, s_setDrawableSize, new Size2D { Width = width, Height = height });

    public static void SetLayerDisplaySync(nint layer, bool sync)
    {
        if (Responds(layer, "setDisplaySyncEnabled:")) SetFlag(layer, s_setDisplaySyncEnabled, sync);
    }

    // The next drawable of a layer, kept, or zero where the layer has none to give (it waits up
    // to a second for one: a window that is not shown gives none).
    public static nint NextDrawable(nint layer) => Kept(layer, s_nextDrawable);

    // The drawable's texture, which is the drawable's own.
    public static nint DrawableTexture(nint drawable) => Get(drawable, s_texture);
}
