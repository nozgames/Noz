//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

namespace NoZ.Platform;

// What a platform that can draw with Metal gives the Metal driver: the CAMetalLayer of its
// window, handed over as the pointer it is. The driver knows no window system; the platform
// knows no Metal beyond the layer.
//
// The driver gives the layer its device and pixel format and keeps its drawable size at the
// platform's WindowSize, in pixels (a Retina window's pixels, not its points), which it reads
// as each frame begins.
public interface IMetalPlatform
{
    // The window's layer, made where the window has none yet. Zero where there is no window:
    // the driver then draws its frames into a texture of its own of WindowSize.
    nint CreateMetalLayer();

    // The driver is done with the layer.
    void DestroyMetalLayer();
}
