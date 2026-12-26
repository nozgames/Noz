//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Windows' sound output, the system's own (WASAPI), with nothing between: a shared-mode
//  stream of two-channel float frames at the engine mixer's 44.1 kHz (the system converts to
//  the device's rate), on the default output, fed by a thread of the driver's that the system
//  wakes when the stream has room and that has SoftwareMixer fill exactly the frames there is
//  room for.
//
//  - COM is called as it is, through each interface's table of functions.
//  - The stream holds 40 ms: how late a sound is at the most.
//  - The stream follows the output: when its device goes away, or another becomes the default
//    (headphones in or out, a choice in the system's settings), it is closed and opened again
//    on the default there is now. A machine with no output at all is asked again every two
//    seconds, and until then the engine plays into nothing: the voices go on and end (NoOutput).
//  - Audio.Muted mixes as always and writes silence (SoftwareMixer), so a muted run's sounds
//    still play, end and are counted.
//  - Nothing on the thread's way through a block allocates.
//

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

[assembly: InternalsVisibleTo("NoZ.Engine.Tests")]

namespace NoZ.Platform.Windows;

public sealed unsafe class WasapiAudioDriver : IAudioDriver
{
    // A hundred nanoseconds is the unit a stream's length is said in.
    private const long BufferLength = 40 * 10_000;
    private const uint ClsCtxAll = 23;
    private const uint EventCallback = 0x00040000, AutoConvert = 0x80000000, ConvertQuality = 0x08000000;
    private const uint BufferSilent = 0x2;
    private const int DeviceIdChars = 512;

    private readonly SoftwareMixer _mixer = new();

    private Thread? _thread;
    private volatile bool _quit;
    private volatile bool _running;
    private readonly ManualResetEventSlim _opened = new(false);
    private int _reopened;
    // A test's: as if the system had no output.
    internal volatile bool FindsNone;

    // The driver's thread's own.
    private void* _enumerator, _client, _render;
    private nint _event;
    private uint _frames;
    private bool _filled;           // written once since opened: an empty buffer after is an underrun
    private readonly char[] _deviceId = new char[DeviceIdChars];
    private int _deviceIdLength;

    public float MasterVolume { get => _mixer.MasterVolume; set => _mixer.MasterVolume = value; }
    public float SoundVolume { get => _mixer.SoundVolume; set => _mixer.SoundVolume = value; }
    public float MusicVolume { get => _mixer.MusicVolume; set => _mixer.MusicVolume = value; }

    public void Init()
    {
        _quit = false;
        _thread = new Thread(Feed) { IsBackground = true, Name = "Audio", Priority = ThreadPriority.Highest };
        _thread.Start();

        // Said at once whether there is an output: the first try is waited for.
        _opened.Wait(2000);
        Log.Info(_running
            ? $"Audio: WASAPI shared, {SoftwareMixer.SampleRate} Hz stereo float, {_frames} frames buffered, {SoftwareMixer.MaxSources} voices{(Audio.Muted ? ", muted" : "")}"
            : "Audio: WASAPI found no output yet; sounds play into nothing until one appears");
    }

    public void Shutdown()
    {
        _quit = true;
        if (_event != 0) SetEvent(_event);
        _thread?.Join(2000);
        _thread = null;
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

    // ------------------------------------------------------------ the thread

    private void Feed()
    {
        var initialized = CoInitializeEx(null, 0) >= 0;
        uint task = 0;
        nint priority = 0;
        try
        {
            fixed (char* kind = "Pro Audio") priority = AvSetMmThreadCharacteristicsW(kind, &task);
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException)
        {
        }

        _event = CreateEventW(null, 0, 0, null);
        var waits = 0;
        var first = true;
        var none = new NoOutput(_mixer);
        Func<bool> quit = () => _quit;
        while (!_quit)
        {
            if (_client == null)
            {
                var open = Open();
                if (first)
                {
                    first = false;
                    _opened.Set();
                }
                else if (open)
                {
                    _reopened++;
                }

                if (!open)
                {
                    // No output: asked again in a while.
                    none.Wait(2.0, quit);
                    continue;
                }
            }

            WaitForSingleObject(_event, 200);
            if (_quit) break;

            // About once a second: whether the default output is still the one opened.
            if (++waits >= 100)
            {
                waits = 0;
                if (DefaultChanged())
                {
                    Close();
                    continue;
                }
            }

            uint padding;
            if (Call(_client, 6, &padding) < 0)
            {
                Close();
                continue;
            }

            var room = _frames - Math.Min(padding, _frames);
            if (room == 0) continue;
            // The device played everything it had before this refill: it ran dry (a glitch).
            if (padding == 0 && _filled) FrameProfiler.AudioUnderrun();

            byte* data;
            if (((delegate* unmanaged[Stdcall]<void*, uint, byte**, int>)Slot(_render, 3))(_render, room, &data) < 0 || data == null)
            {
                Close();
                continue;
            }

            _mixer.Mix(new Span<float>(data, (int)room * SoftwareMixer.Channels));
            _filled = true;
            if (((delegate* unmanaged[Stdcall]<void*, uint, uint, int>)Slot(_render, 4))(_render, room, 0) < 0) Close();
        }

        Close();
        Release(ref _enumerator);
        if (_event != 0) CloseHandle(_event);
        _event = 0;
        if (priority != 0) AvRevertMmThreadCharacteristics(priority);
        if (initialized) CoUninitialize();
    }

    // The default output (IMMDeviceEnumerator::GetDefaultAudioEndpoint, render, console).
    private void* DefaultDevice()
    {
        if (_enumerator == null)
        {
            Guid clsid = DeviceEnumeratorClass, iid = DeviceEnumerator;
            void* enumerator;
            if (CoCreateInstance(&clsid, null, ClsCtxAll, &iid, &enumerator) < 0 || enumerator == null) return null;
            _enumerator = enumerator;
        }

        void* device;
        if (((delegate* unmanaged[Stdcall]<void*, int, int, void**, int>)Slot(_enumerator, 4))(_enumerator, 0, 0, &device) < 0) return null;
        return device;
    }

    // IMMDevice::GetId, as a span of the system's own memory (freed by the caller).
    private static ReadOnlySpan<char> DeviceId(void* device, out char* id)
    {
        char* text = null;
        var ok = ((delegate* unmanaged[Stdcall]<void*, char**, int>)Slot(device, 5))(device, &text) >= 0;
        id = text;
        return ok && text != null ? MemoryMarshal.CreateReadOnlySpanFromNullTerminated(text) : default;
    }

    private bool DefaultChanged()
    {
        var device = DefaultDevice();
        if (device == null) return true;

        var id = DeviceId(device, out var memory);
        var changed = !id.SequenceEqual(_deviceId.AsSpan(0, _deviceIdLength));
        if (memory != null) CoTaskMemFree(memory);
        Release(ref device);
        return changed;
    }

    private bool Open()
    {
        if (FindsNone) return false;
        var device = DefaultDevice();
        if (device == null) return false;

        var id = DeviceId(device, out var memory);
        _deviceIdLength = Math.Min(id.Length, DeviceIdChars);
        id[.._deviceIdLength].CopyTo(_deviceId);
        if (memory != null) CoTaskMemFree(memory);

        void* client = null, render = null;
        var iid = AudioClient;
        var activated = ((delegate* unmanaged[Stdcall]<void*, Guid*, uint, void*, void**, int>)Slot(device, 3))(device, &iid, ClsCtxAll, null, &client);
        Release(ref device);
        if (activated < 0 || client == null) return false;

        var format = new WaveFormat
        {
            Tag = 0xFFFE,
            Channels = SoftwareMixer.Channels,
            SamplesPerSecond = SoftwareMixer.SampleRate,
            BytesPerSecond = SoftwareMixer.SampleRate * 8,
            BlockAlign = 8,
            BitsPerSample = 32,
            ExtraSize = 22,
            ValidBits = 32,
            ChannelMask = 3,
            SubFormat = FloatFormat
        };

        uint frames = 0;
        var ok = ((delegate* unmanaged[Stdcall]<void*, int, uint, long, long, WaveFormat*, Guid*, int>)Slot(client, 3))(client, 0, EventCallback | AutoConvert | ConvertQuality, BufferLength, 0, &format, null) >= 0
            && Call(client, 4, &frames) >= 0
            && ((delegate* unmanaged[Stdcall]<void*, nint, int>)Slot(client, 13))(client, _event) >= 0;

        iid = RenderClient;
        ok = ok && ((delegate* unmanaged[Stdcall]<void*, Guid*, void**, int>)Slot(client, 14))(client, &iid, &render) >= 0 && render != null;

        // The stream starts full of silence, so its first wake is not a gap.
        byte* data;
        ok = ok && frames > 0
            && ((delegate* unmanaged[Stdcall]<void*, uint, byte**, int>)Slot(render, 3))(render, frames, &data) >= 0
            && ((delegate* unmanaged[Stdcall]<void*, uint, uint, int>)Slot(render, 4))(render, frames, BufferSilent) >= 0
            && ((delegate* unmanaged[Stdcall]<void*, int>)Slot(client, 10))(client) >= 0;

        if (!ok)
        {
            Release(ref render);
            Release(ref client);
            return false;
        }

        _client = client;
        _render = render;
        _frames = frames;
        _running = true;
        return true;
    }

    private void Close()
    {
        _filled = false;
        _running = false;
        if (_client != null) ((delegate* unmanaged[Stdcall]<void*, int>)Slot(_client, 11))(_client);
        Release(ref _render);
        Release(ref _client);
    }

    private static int Call(void* instance, int slot, uint* value) =>
        ((delegate* unmanaged[Stdcall]<void*, uint*, int>)Slot(instance, slot))(instance, value);

    private static void* Slot(void* instance, int index) => (*(void***)instance)[index];

    private static void Release(ref void* instance)
    {
        if (instance != null) ((delegate* unmanaged[Stdcall]<void*, uint>)Slot(instance, 2))(instance);
        instance = null;
    }

    // WAVEFORMATEXTENSIBLE.
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct WaveFormat
    {
        public ushort Tag;
        public ushort Channels;
        public uint SamplesPerSecond;
        public uint BytesPerSecond;
        public ushort BlockAlign;
        public ushort BitsPerSample;
        public ushort ExtraSize;
        public ushort ValidBits;
        public uint ChannelMask;
        public Guid SubFormat;
    }

    private static readonly Guid DeviceEnumeratorClass = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static readonly Guid DeviceEnumerator = new("A95664D2-9614-4F35-A746-DE8DB63617E6");
    private static readonly Guid AudioClient = new("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2");
    private static readonly Guid RenderClient = new("F294ACFC-3146-4483-A7BF-ADDCA7C260E2");
    private static readonly Guid FloatFormat = new("00000003-0000-0010-8000-00AA00389B71");

    [DllImport("ole32.dll")] private static extern int CoInitializeEx(void* reserved, uint model);
    [DllImport("ole32.dll")] private static extern void CoUninitialize();
    [DllImport("ole32.dll")] private static extern int CoCreateInstance(Guid* clsid, void* outer, uint context, Guid* iid, void** instance);
    [DllImport("ole32.dll")] private static extern void CoTaskMemFree(void* memory);
    [DllImport("kernel32.dll")] private static extern nint CreateEventW(void* attributes, int manualReset, int initialState, char* name);
    [DllImport("kernel32.dll")] private static extern int SetEvent(nint handle);
    [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(nint handle, uint milliseconds);
    [DllImport("kernel32.dll")] private static extern int CloseHandle(nint handle);
    [DllImport("avrt.dll")] private static extern nint AvSetMmThreadCharacteristicsW(char* task, uint* index);
    [DllImport("avrt.dll")] private static extern int AvRevertMmThreadCharacteristics(nint handle);
}
