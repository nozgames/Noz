//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Pictures to an .mp4 (H.264, no sound), by what the system has itself: Media Foundation on Windows, so nothing is installed and nobody's licence comes with
//  it. Elsewhere, and on a Windows without it (the N editions), Write says why there is none.
//
//  The tool draws with D3D12 and so runs on Windows alone; one that runs on a Mac writes here with AVAssetWriter (AVFoundation).
//

using System.Runtime.InteropServices;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace NoZ.Art;

public static unsafe class Mp4
{
    // Sides are even; pictures: each for so many frames of the film, one after the other. "": it is written; else why not.
    public static string Write(string path, int width, int height, int fps, IEnumerable<(Image<Rgba32> Image, int Frames)> pictures)
    {
        if (!OperatingSystem.IsWindows()) return "this system has no writer the tool knows (Media Foundation is Windows')";
        if ((width | height) % 2 != 0) throw new ArgumentException($"{width}x{height}: the sides of a film are even");
        // On a thread of the pool: its COM is the free-threaded one that Media Foundation wants.
        var why = Task.Run(() =>
        {
            try { Media(path, width, height, fps, pictures); return ""; }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return "this Windows has no Media Foundation (an N edition: its Media Feature Pack brings it)"; }
            catch (COMException e) { return $"Media Foundation: {e.Message} (0x{e.HResult:X8})"; }
        }).GetAwaiter().GetResult();
        if (why.Length > 0) try { File.Delete(path); } catch (IOException) { }
        return why;
    }

    // ---- Media Foundation ----

    private const uint Version = 0x00020070;
    private const long Second = 10_000_000;                     // its time, 100 ns

    private static readonly Guid MajorType = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f"), SubType = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5"), BitRate = new("20332624-fb0d-4d9e-bd0d-cbf6786c102e"),
        Interlace = new("e2724bb8-e676-4806-b4b2-a8d6efb44ccd"), FrameSize = new("1652c33d-d6b2-4012-b834-72030849a37d"), FrameRate = new("c459a2e8-3d2c-4e44-b132-fee5156c7bb0"), PixelAspect = new("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6"),
        Matrix = new("3e23d450-2c75-4d25-a00e-b91670d12327"), Range = new("c21b8ee5-b956-4071-8daf-325edf5cab11"), Primaries = new("dbfbe4d7-0740-4ee0-8192-850ab0e21935"), Transfer = new("5fb0fce9-be5c-4935-a811-ec838f8eed93"),
        Unthrottled = new("08b845d8-2b74-4afe-9d53-be16d2d5ae4f"),
        Video = new("73646976-0000-0010-8000-00aa00389b71"), H264 = new("34363248-0000-0010-8000-00aa00389b71"), NV12 = new("3231564e-0000-0010-8000-00aa00389b71");

    [DllImport("mfplat.dll")] private static extern int MFStartup(uint version, uint flags);
    [DllImport("mfplat.dll")] private static extern int MFShutdown();
    [DllImport("mfplat.dll")] private static extern int MFCreateAttributes(out nint attributes, uint size);
    [DllImport("mfplat.dll")] private static extern int MFCreateMediaType(out nint type);
    [DllImport("mfplat.dll")] private static extern int MFCreateSample(out nint sample);
    [DllImport("mfplat.dll")] private static extern int MFCreateMemoryBuffer(uint length, out nint buffer);
    [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)] private static extern int MFCreateSinkWriterFromURL(string path, nint stream, nint attributes, out nint writer);

    private static void Check(int result) => Marshal.ThrowExceptionForHR(result, -1);
    private static void* Slot(nint it, int slot) => (*(void***)it)[slot];
    private static void Release(nint it) { if (it != 0) Marshal.Release(it); }

    // The slots of mfobjects.h and mfreadwrite.h, IUnknown's three first.
    private static void Set(nint of, Guid key, uint value) => Check(((delegate* unmanaged<nint, Guid*, uint, int>)Slot(of, 21))(of, &key, value));
    private static void Set(nint of, Guid key, uint high, uint low) => Check(((delegate* unmanaged<nint, Guid*, ulong, int>)Slot(of, 22))(of, &key, (ulong)high << 32 | low));
    private static void Set(nint of, Guid key, Guid value) => Check(((delegate* unmanaged<nint, Guid*, Guid*, int>)Slot(of, 24))(of, &key, &value));

    private static void Media(string path, int width, int height, int fps, IEnumerable<(Image<Rgba32> Image, int Frames)> pictures)
    {
        Check(MFStartup(Version, 0));
        nint how = 0, writer = 0, to = 0, from = 0;
        try
        {
            Check(MFCreateAttributes(out how, 1));
            Set(how, Unthrottled, 1);
            Check(MFCreateSinkWriterFromURL(path, 0, how, out writer));
            to = TypeOf(H264);
            Set(to, BitRate, (uint)Math.Clamp((long)width * height * fps / 5, 1_000_000, 24_000_000));
            uint stream;
            Check(((delegate* unmanaged<nint, nint, uint*, int>)Slot(writer, 3))(writer, to, &stream));
            from = TypeOf(NV12);
            Check(((delegate* unmanaged<nint, uint, nint, nint, int>)Slot(writer, 4))(writer, stream, from, 0));
            Check(((delegate* unmanaged<nint, int>)Slot(writer, 5))(writer));
            var bytes = new byte[width * height * 3 / 2];
            var frame = 0L;
            foreach (var (image, frames) in pictures)
            {
                Planes(image, width, height, bytes);
                for (var i = 0; i < frames; i++, frame++) Sample(writer, stream, bytes, frame * Second / fps, Second / fps);
            }
            Check(((delegate* unmanaged<nint, int>)Slot(writer, 11))(writer));
        }
        finally
        {
            Release(from);
            Release(to);
            Release(writer);
            Release(how);
            _ = MFShutdown();
        }

        nint TypeOf(Guid format)
        {
            Check(MFCreateMediaType(out var type));
            Set(type, MajorType, Video);
            Set(type, SubType, format);
            Set(type, Interlace, 2);                            // progressive
            Set(type, FrameSize, (uint)width, (uint)height);
            Set(type, FrameRate, (uint)fps, 1);
            Set(type, PixelAspect, 1, 1);
            Set(type, Matrix, 1);                               // BT.709, 16 to 235, as Planes makes it
            Set(type, Range, 2);
            Set(type, Primaries, 2);
            Set(type, Transfer, 5);
            return type;
        }
    }

    private static void Sample(nint writer, uint stream, byte[] bytes, long at, long lasts)
    {
        nint buffer = 0, sample = 0;
        try
        {
            Check(MFCreateMemoryBuffer((uint)bytes.Length, out buffer));
            byte* data;
            Check(((delegate* unmanaged<nint, byte**, uint*, uint*, int>)Slot(buffer, 3))(buffer, &data, null, null));
            Marshal.Copy(bytes, 0, (nint)data, bytes.Length);
            Check(((delegate* unmanaged<nint, int>)Slot(buffer, 4))(buffer));
            Check(((delegate* unmanaged<nint, uint, int>)Slot(buffer, 6))(buffer, (uint)bytes.Length));
            Check(MFCreateSample(out sample));
            Check(((delegate* unmanaged<nint, nint, int>)Slot(sample, 42))(sample, buffer));
            Check(((delegate* unmanaged<nint, long, int>)Slot(sample, 36))(sample, at));
            Check(((delegate* unmanaged<nint, long, int>)Slot(sample, 38))(sample, lasts));
            Check(((delegate* unmanaged<nint, uint, nint, int>)Slot(writer, 6))(writer, stream, sample));
        }
        finally
        {
            Release(sample);
            Release(buffer);
        }
    }

    // NV12: the brightness of every pixel, then blue and red of every four.
    public static void Planes(Image<Rgba32> image, int width, int height, byte[] to)
    {
        if (image.Width != width || image.Height != height) throw new ArgumentException($"a picture of {image.Width}x{image.Height} in a film of {width}x{height}");
        image.ProcessPixelRows(rows =>
        {
            for (var y = 0; y < height; y += 2)
            {
                var upper = rows.GetRowSpan(y);
                var lower = rows.GetRowSpan(y + 1);
                for (var x = 0; x < width; x += 2)
                {
                    var (r, g, b) = (0, 0, 0);
                    for (var i = 0; i < 4; i++)
                    {
                        var p = (i < 2 ? upper : lower)[x + (i & 1)];
                        to[(y + i / 2) * width + x + (i & 1)] = (byte)(16 + ((11966 * p.R + 40254 * p.G + 4064 * p.B + 32768) >> 16));
                        (r, g, b) = (r + p.R, g + p.G, b + p.B);
                    }
                    var chroma = width * height + y / 2 * width + x;
                    to[chroma] = (byte)(128 + ((-6596 * r - 22189 * g + 28784 * b + 131072) >> 18));
                    to[chroma + 1] = (byte)(128 + ((28784 * r - 26145 * g - 2639 * b + 131072) >> 18));
                }
            }
        });
    }
}
