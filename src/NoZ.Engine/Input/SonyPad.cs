//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The reports of Sony's pads (DualShock 4, DualSense, DualSense Edge), as bytes: an input report into
//  a GamepadReport, and the motors into an output report. No system in here: a platform gets the
//  bytes from its HID calls. The layouts are those of the Linux kernel's driver for them
//  (drivers/hid/hid-playstation.c), which Sony writes.
//
//    By cable       input 0x01, 64 bytes. DualShock 4: sticks, buttons, triggers.
//                   DualSense: sticks, triggers, a counter, buttons.
//    By Bluetooth   until a feature report is asked for (FeatureFor) both send a short 0x01, laid out as
//                   the DualShock 4's; then 0x11 (DualShock 4) and 0x31 (DualSense), 78 bytes
//                   that end in a checksum. Output reports there carry one too, or are ignored.
//
//  Cross is A, circle B, square X, triangle Y, Create or Share is Back, Options Start; the touch pad
//  pressed is Back too. Nothing here allocates.
//

using System.Buffers.Binary;

namespace NoZ;

public enum SonyPadModel : byte
{
    None,
    DualShock4,
    DualSense,
}

public static class SonyPad
{
    public const ushort Vendor = 0x054C;
    public const int MaxOutput = 78;
    private const int BluetoothInput = 78;
    private const byte InputSeed = 0xA1, OutputSeed = 0xA2;     // what the checksum starts with

    // The wireless adaptor for a DualShock 4 (0x0BA0) looks like one by cable.
    public static SonyPadModel ModelOf(ushort vendor, ushort product) => vendor != Vendor ? SonyPadModel.None : product switch
    {
        0x05C4 or 0x09CC or 0x0BA0 => SonyPadModel.DualShock4,
        0x0CE6 or 0x0DF2 => SonyPadModel.DualSense,
        _ => SonyPadModel.None,
    };

    // Asked for over Bluetooth, the pad sends its long reports from then on.
    public const byte FeatureFor = 0x05;

    // Does this report come all the time, or (the short one) maybe only when something changes.
    public static bool IsLong(bool bluetooth, ReadOnlySpan<byte> report) => !bluetooth || report.Length > 0 && report[0] != 0x01;

    // False: not a report of the sticks and buttons, too short, or damaged on the way.
    public static bool Read(SonyPadModel model, bool bluetooth, ReadOnlySpan<byte> report, out GamepadReport pad)
    {
        pad = default;
        if (report.Length < 10) return false;
        var id = report[0];
        if (!bluetooth || id == 0x01)
        {
            if (id != 0x01) return false;
            return model == SonyPadModel.DualSense && !bluetooth
                ? report.Length >= 11 && Sticks(report[1..], buttons: 7, triggers: 4, out pad)
                : Sticks(report[1..], buttons: 4, triggers: 7, out pad);
        }
        if (report.Length < BluetoothInput || !IsWhole(report[..BluetoothInput])) return false;
        return model switch
        {
            SonyPadModel.DualSense when id == 0x31 => Sticks(report[2..], buttons: 7, triggers: 4, out pad),
            SonyPadModel.DualShock4 when id == 0x11 => Sticks(report[3..], buttons: 4, triggers: 7, out pad),
            _ => false,
        };
    }

    private static bool Sticks(ReadOnlySpan<byte> at, int buttons, int triggers, out GamepadReport pad)
    {
        var (b0, b1, b2) = (at[buttons], at[buttons + 1], at[buttons + 2]);
        var held = (b0 & 0x0F) switch
        {
            0 => GamepadReport.DpadUp,
            1 => GamepadReport.DpadUp | GamepadReport.DpadRight,
            2 => GamepadReport.DpadRight,
            3 => GamepadReport.DpadRight | GamepadReport.DpadDown,
            4 => GamepadReport.DpadDown,
            5 => GamepadReport.DpadDown | GamepadReport.DpadLeft,
            6 => GamepadReport.DpadLeft,
            7 => GamepadReport.DpadLeft | GamepadReport.DpadUp,
            _ => 0,
        };
        if ((b0 & 0x10) != 0) held |= GamepadReport.X;
        if ((b0 & 0x20) != 0) held |= GamepadReport.A;
        if ((b0 & 0x40) != 0) held |= GamepadReport.B;
        if ((b0 & 0x80) != 0) held |= GamepadReport.Y;
        if ((b1 & 0x01) != 0) held |= GamepadReport.LeftShoulder;
        if ((b1 & 0x02) != 0) held |= GamepadReport.RightShoulder;
        if ((b1 & 0x10) != 0 || (b2 & 0x02) != 0) held |= GamepadReport.Back;
        if ((b1 & 0x20) != 0) held |= GamepadReport.Start;
        if ((b1 & 0x40) != 0) held |= GamepadReport.LeftThumb;
        if ((b1 & 0x80) != 0) held |= GamepadReport.RightThumb;
        pad = new GamepadReport
        {
            Buttons = (ushort)held,
            ThumbLX = Units(at[0]), ThumbLY = (short)-Units(at[1]),
            ThumbRX = Units(at[2]), ThumbRY = (short)-Units(at[3]),
            LeftTrigger = at[triggers], RightTrigger = at[triggers + 1],
        };
        return true;
    }

    // 0..255 with the middle at 128, as XInput's units.
    private static short Units(byte v) => GamepadReport.StickUnits((v - 128) / 127f);

    // The motors, 0..255 each, as an output report: how much of it is used. count: any number that
    // goes up by one a report.
    public static int Rumble(SonyPadModel model, bool bluetooth, int count, byte low, byte high, Span<byte> report)
    {
        report.Clear();
        int size;
        if (model == SonyPadModel.DualSense)
        {
            var at = bluetooth ? 3 : 1;
            report[0] = bluetooth ? (byte)0x31 : (byte)0x02;
            if (bluetooth)
            {
                report[1] = (byte)((count & 0x0F) << 4);
                report[2] = 0x10;
            }
            report[at] = 0x01 | 0x02;               // the motors as an older pad's, in place of its finer ones
            report[at + 2] = high;
            report[at + 3] = low;
            size = bluetooth ? MaxOutput : at + 47;
        }
        else
        {
            var at = bluetooth ? 3 : 1;
            report[0] = bluetooth ? (byte)0x11 : (byte)0x05;
            if (bluetooth) report[1] = 0x80 | 0x40 | 0x04;      // HID, with a checksum, a report each 4 ms
            report[at] = 0x01;
            report[at + 3] = high;
            report[at + 4] = low;
            size = bluetooth ? MaxOutput : 32;
        }
        if (bluetooth) BinaryPrimitives.WriteUInt32LittleEndian(report[(size - 4)..], Checksum(OutputSeed, report[..(size - 4)]));
        return size;
    }

    private static bool IsWhole(ReadOnlySpan<byte> report) =>
        BinaryPrimitives.ReadUInt32LittleEndian(report[^4..]) == Checksum(InputSeed, report[..^4]);

    // CRC-32 (zip's) over the seed and the bytes.
    public static uint Checksum(byte seed, ReadOnlySpan<byte> bytes)
    {
        var crc = Add(0xFFFFFFFFu, seed);
        foreach (var b in bytes) crc = Add(crc, b);
        return ~crc;
    }

    private static uint Add(uint crc, byte b)
    {
        crc ^= b;
        for (var i = 0; i < 8; i++) crc = (crc >> 1) ^ (0xEDB88320u & (uint)-(int)(crc & 1));
        return crc;
    }
}
