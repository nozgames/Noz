//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

namespace NoZ;

public class Sound : Asset
{
    internal const ushort Version = 2;

    internal nint PlatformHandle { get; private set; }
    public int SampleRate { get; private set; }
    public int Channels { get; private set; }
    public int BitsPerSample { get; private set; }
    public int DataSize { get; private set; }
    public float VolumeMin { get; private set; } = 1f;
    public float VolumeMax { get; private set; } = 1f;
    public float PitchMin { get; private set; } = 1f;
    public float PitchMax { get; private set; } = 1f;

    private Sound(string name) : base(AssetType.Sound, name)
    {
    }

    public Sound() : base(AssetType.Sound) { }

    protected override void Load(BinaryReader reader)
    {
        // Read whole before the sound there is goes (Reload).
        var (rate, channels, bits, size) = (reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32());
        var (volumeMin, volumeMax) = (reader.ReadSingle(), reader.ReadSingle());
        var (pitchMin, pitchMax) = (reader.ReadSingle(), reader.ReadSingle());
        var pcmData = reader.ReadExactly(size);

        (SampleRate, Channels, BitsPerSample, DataSize) = (rate, channels, bits, size);
        (VolumeMin, VolumeMax, PitchMin, PitchMax) = (volumeMin, volumeMax, pitchMin, pitchMax);
        if (PlatformHandle != 0) Audio.Driver.DestroySound(PlatformHandle);
        PlatformHandle = Audio.Driver.CreateSound(pcmData, SampleRate, Channels, BitsPerSample);
    }

    public override void Reload() => Reload(dispose: false);

    private static Asset Load(Stream stream, string name)
    {
        var sound = new Sound(name);
        using var reader = new BinaryReader(stream);
        sound.Load(reader);
        return sound;
    }

    public override void Dispose()
    {
        if (PlatformHandle != 0)
        {
            Audio.Driver.DestroySound(PlatformHandle);
            PlatformHandle = 0;
        }
        base.Dispose();
    }

    internal static void RegisterDef()
    {
        RegisterDef(new AssetDef(AssetType.Sound, "Sound", typeof(Sound), Load, Version));
    }
}