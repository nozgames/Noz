//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Runtime.InteropServices;

namespace NoZ.Platform.MacOS;

// The sound's output on a Mac: Core Audio's default output unit (AudioToolbox's C functions,
// called as they are, with no workload's bindings), which follows the output the user has
// chosen by itself. It asks for interleaved two-channel float frames at the engine mixer's
// 44,100 a second on a thread of the system's, and converts them to the hardware's rate itself.
// The mix is the engine's SoftwareMixer: 104 voices, per-voice left and right gains, linear
// interpolation between samples (pitch), the music track with its cross-fade, the
// Master/Sound/Music volumes, a soft clip, and silence with everything still running when
// Audio.Muted (--mute).
//
// The render callback runs on Core Audio's own I/O thread and has the mixer write straight into
// the unit's buffer. It touches no managed allocation: sounds are converted to mono float at the
// mixer's rate when they load and the voices are a fixed array.
public sealed unsafe class AppleAudioDriver : IAudioDriver
{
    private const string AudioToolbox = "/System/Library/Frameworks/AudioToolbox.framework/AudioToolbox";

    private const int Channels = SoftwareMixer.Channels;

    // The cycle asked of the device (23 ms at 44.1 kHz); a device that won't take it keeps its own.
    private const uint CycleFrames = 1024;

    // 'auou', 'def ', 'appl', 'lpcm', 'fsiz'.
    private const uint TypeOutput = 0x61756F75, SubTypeDefaultOutput = 0x64656620, Apple = 0x6170706C, LinearPcm = 0x6C70636D, DeviceBufferFrames = 0x6673697A;
    private const uint FormatFloat = 1, FormatPacked = 8;
    private const uint PropertyStreamFormat = 8, PropertyRenderCallback = 23, ScopeGlobal = 0, ScopeInput = 1;

    private static AppleAudioDriver? s_instance;

    private nint _unit;
    private Thread? _waiting;       // while there is no output unit
    private volatile bool _quit;
    private readonly SoftwareMixer _mixer = new();

    public float MasterVolume { get => _mixer.MasterVolume; set => _mixer.MasterVolume = value; }
    public float SoundVolume { get => _mixer.SoundVolume; set => _mixer.SoundVolume = value; }
    public float MusicVolume { get => _mixer.MusicVolume; set => _mixer.MusicVolume = value; }

    public void Init()
    {
        if (!OperatingSystem.IsMacOS()) throw new PlatformNotSupportedException("The Apple audio driver runs on a Mac only.");

        s_instance = this;
        _quit = false;

        if (Open(out var why))
        {
            Log.Info($"Audio: Core Audio default output unit, {SoftwareMixer.SampleRate} Hz stereo float, {CycleFrames}-frame cycles asked, {SoftwareMixer.MaxSources} voices{(Audio.Muted ? ", muted" : "")}");
            return;
        }
        Log.Warning($"Audio: {why}; sounds play into nothing until there is an output");
        _waiting = new Thread(WaitForOutput) { IsBackground = true, Name = "Audio" };
        _waiting.Start();
    }

    // Asks again every two seconds; the voices go on and end meanwhile.
    private void WaitForOutput()
    {
        var none = new NoOutput(_mixer);
        do none.Wait(2.0, () => _quit);
        while (!_quit && !Open(out _));
    }

    private bool Open(out string why)
    {
        why = "";
        var description = new ComponentDescription { Type = TypeOutput, SubType = SubTypeDefaultOutput, Manufacturer = Apple };
        var component = AudioComponentFindNext(0, &description);
        if (component == 0 || AudioComponentInstanceNew(component, out _unit) != 0 || _unit == 0)
        {
            why = "the system has no output unit";
            _unit = 0;
            return false;
        }

        var format = new StreamDescription
        {
            SampleRate = SoftwareMixer.SampleRate,
            FormatId = LinearPcm,
            FormatFlags = FormatFloat | FormatPacked,
            BytesPerPacket = Channels * sizeof(float),
            FramesPerPacket = 1,
            BytesPerFrame = Channels * sizeof(float),
            ChannelsPerFrame = Channels,
            BitsPerChannel = 32,
        };

        var frames = CycleFrames;
        AudioUnitSetProperty(_unit, DeviceBufferFrames, ScopeGlobal, 0, &frames, sizeof(uint));

        var callback = new RenderCallback { Function = (nint)(delegate* unmanaged<nint, uint*, nint, uint, uint, byte*, int>)&Render, Context = 0 };
        var failed = AudioUnitSetProperty(_unit, PropertyStreamFormat, ScopeInput, 0, &format, (uint)sizeof(StreamDescription));
        if (failed == 0) failed = AudioUnitSetProperty(_unit, PropertyRenderCallback, ScopeInput, 0, &callback, (uint)sizeof(RenderCallback));
        if (failed == 0) failed = AudioUnitInitialize(_unit);
        if (failed == 0) failed = AudioOutputUnitStart(_unit);
        if (failed != 0)
        {
            why = $"the output unit could not be started ({failed})";
            AudioComponentInstanceDispose(_unit);
            _unit = 0;
            return false;
        }
        return true;
    }

    public void Shutdown()
    {
        _quit = true;
        _waiting?.Join();
        _waiting = null;
        if (_unit != 0)
        {
            AudioOutputUnitStop(_unit);
            AudioUnitUninitialize(_unit);
            AudioComponentInstanceDispose(_unit);
            _unit = 0;
        }

        s_instance = null;
    }

    public nint CreateSound(ReadOnlySpan<byte> pcmData, int sampleRate, int channels, int bitsPerSample) =>
        _mixer.CreateSound(pcmData, sampleRate, channels, bitsPerSample);

    public void DestroySound(nint handle) => _mixer.DestroySound(handle);
    public ulong Play(nint sound, float volume, float pitch, bool loop, float pan = 0f) => _mixer.Play(sound, volume, pitch, loop, pan);
    public void Stop(ulong handle) => _mixer.Stop(handle);
    public void FadeOut(ulong handle, float seconds) => _mixer.FadeOut(handle, seconds);
    public bool IsPlaying(ulong handle) => _mixer.IsPlaying(handle);
    public void SetVolume(ulong handle, float volume) => _mixer.SetVolume(handle, volume);
    public void SetPitch(ulong handle, float pitch) => _mixer.SetPitch(handle, pitch);
    public void SetPan(ulong handle, float pan) => _mixer.SetPan(handle, pan);
    public void SetPaused(ulong handle, bool paused) => _mixer.SetPaused(handle, paused);
    public ulong PlaySpatial(nint sound, float volume, float pitch, bool loop, in AudioSpatial where, float start = 0f) => _mixer.PlaySpatial(sound, volume, pitch, loop, where, start);
    public void SetSpatial(ulong handle, in AudioSpatial where) => _mixer.SetSpatial(handle, where);
    public SoftwareMixer Mixer => _mixer;
    public float GetVolume(ulong handle) => _mixer.GetVolume(handle);
    public float GetPitch(ulong handle) => _mixer.GetPitch(handle);
    public float GetPlaybackPosition(ulong handle) => _mixer.GetPlaybackPosition(handle);
    public void PlayMusic(nint sound) => _mixer.PlayMusic(sound);
    public void StopMusic() => _mixer.StopMusic();
    public bool IsMusicPlaying() => _mixer.IsMusicPlaying();

    // AURenderCallback, on Core Audio's I/O thread: fills the unit's buffer (one interleaved
    // buffer, as the stream format asks) with the mix.
    [UnmanagedCallersOnly]
    private static int Render(nint context, uint* flags, nint timeStamp, uint bus, uint frames, byte* ioData)
    {
        if (ioData == null || *(uint*)ioData == 0) return 0;

        // AudioBufferList: the count, then (pointer-aligned) each AudioBuffer {channels, bytes, data}.
        var buffer = ioData + 8;
        var bytes = *(uint*)(buffer + 4);
        var output = *(float**)(buffer + 8);
        if (output == null) return 0;

        var outFrames = (int)Math.Min(frames, bytes / (Channels * sizeof(float)));
        var span = new Span<float>(output, outFrames * Channels);
        var driver = s_instance;
        if (driver == null)
            span.Clear();
        else
            driver._mixer.Mix(span);
        return 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ComponentDescription
    {
        public uint Type, SubType, Manufacturer, Flags, FlagsMask;
    }

    // AudioStreamBasicDescription.
    [StructLayout(LayoutKind.Sequential)]
    private struct StreamDescription
    {
        public double SampleRate;
        public uint FormatId, FormatFlags, BytesPerPacket, FramesPerPacket, BytesPerFrame, ChannelsPerFrame, BitsPerChannel, Reserved;
    }

    // AURenderCallbackStruct.
    [StructLayout(LayoutKind.Sequential)]
    private struct RenderCallback
    {
        public nint Function;
        public nint Context;
    }

    [DllImport(AudioToolbox)] private static extern nint AudioComponentFindNext(nint after, ComponentDescription* description);
    [DllImport(AudioToolbox)] private static extern int AudioComponentInstanceNew(nint component, out nint instance);
    [DllImport(AudioToolbox)] private static extern int AudioComponentInstanceDispose(nint instance);
    [DllImport(AudioToolbox)] private static extern int AudioUnitSetProperty(nint unit, uint property, uint scope, uint element, void* data, uint size);
    [DllImport(AudioToolbox)] private static extern int AudioUnitInitialize(nint unit);
    [DllImport(AudioToolbox)] private static extern int AudioUnitUninitialize(nint unit);
    [DllImport(AudioToolbox)] private static extern int AudioOutputUnitStart(nint unit);
    [DllImport(AudioToolbox)] private static extern int AudioOutputUnitStop(nint unit);
}
