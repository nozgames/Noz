//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  PlayStation pads from their bytes (SonyPad: the layouts the Linux kernel's driver documents), and
//  one pad seen twice (GamepadTwins). No pad was held to these.
//

using System.Buffers.Binary;
using Xunit;

namespace NoZ.Engine.Tests;

public sealed class SonyPadTests
{
    private const SonyPadModel Ds4 = SonyPadModel.DualShock4, Sense = SonyPadModel.DualSense;

    // The sticks and buttons where a report has them. sticks: x, y, right x, right y (y down).
    private static byte[] Report(SonyPadModel model, bool bluetooth, byte[] sticks, byte l2 = 0, byte r2 = 0, byte b0 = 8, byte b1 = 0, byte b2 = 0)
    {
        var r = new byte[bluetooth ? 78 : 64];
        r[0] = !bluetooth ? (byte)0x01 : model == Sense ? (byte)0x31 : (byte)0x11;
        var at = !bluetooth ? 1 : model == Sense ? 2 : 3;
        sticks.CopyTo(r, at);
        var (buttons, triggers) = model == Sense ? (at + 7, at + 4) : (at + 4, at + 7);
        (r[buttons], r[buttons + 1], r[buttons + 2]) = (b0, b1, b2);
        (r[triggers], r[triggers + 1]) = (l2, r2);
        if (bluetooth) BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(74), SonyPad.Checksum(0xA1, r.AsSpan(0, 74)));
        return r;
    }

    private static readonly byte[] Middle = [128, 128, 128, 128];

    [Fact]
    public void ThePadsAreKnownAndNoOthers()
    {
        Assert.Equal(Ds4, SonyPad.ModelOf(0x054C, 0x05C4));
        Assert.Equal(Ds4, SonyPad.ModelOf(0x054C, 0x09CC));
        Assert.Equal(Sense, SonyPad.ModelOf(0x054C, 0x0CE6));
        Assert.Equal(Sense, SonyPad.ModelOf(0x054C, 0x0DF2));
        Assert.Equal(SonyPadModel.None, SonyPad.ModelOf(0x054C, 0x0268));
        Assert.Equal(SonyPadModel.None, SonyPad.ModelOf(0x045E, 0x0CE6));
    }

    [Theory]
    [InlineData(Ds4, false)]
    [InlineData(Ds4, true)]
    [InlineData(Sense, false)]
    [InlineData(Sense, true)]
    public void EveryStickTriggerAndButtonIsWhereItShouldBe(SonyPadModel model, bool bluetooth)
    {
        GamepadReport Read(byte[] r)
        {
            Assert.True(SonyPad.Read(model, bluetooth, r, out var pad));
            return pad;
        }
        Assert.Equal(default, Read(Report(model, bluetooth, Middle)));
        // Up is up: the stick's y is down in the bytes.
        Assert.Equal(new GamepadReport { ThumbLX = -32767, ThumbLY = 32767, ThumbRX = 32767, ThumbRY = -32767, LeftTrigger = 10, RightTrigger = 255 },
            Read(Report(model, bluetooth, [0, 0, 255, 255], 10, 255)));
        (byte B0, byte B1, byte B2, ushort Is)[] buttons =
        [
            (0x18, 0, 0, GamepadReport.X), (0x28, 0, 0, GamepadReport.A), (0x48, 0, 0, GamepadReport.B), (0x88, 0, 0, GamepadReport.Y),
            (8, 0x01, 0, GamepadReport.LeftShoulder), (8, 0x02, 0, GamepadReport.RightShoulder), (8, 0x0C, 0, 0),      // (L2 and R2 are the triggers')
            (8, 0x10, 0, GamepadReport.Back), (8, 0x20, 0, GamepadReport.Start), (8, 0x40, 0, GamepadReport.LeftThumb), (8, 0x80, 0, GamepadReport.RightThumb),
            (8, 0, 0x01, 0), (8, 0, 0x02, GamepadReport.Back), (8, 0, 0xFC, 0),        // the PS button, the touch pad, a counter
            (0, 0, 0, GamepadReport.DpadUp), (1, 0, 0, GamepadReport.DpadUp | GamepadReport.DpadRight), (2, 0, 0, GamepadReport.DpadRight),
            (3, 0, 0, GamepadReport.DpadRight | GamepadReport.DpadDown), (4, 0, 0, GamepadReport.DpadDown), (5, 0, 0, GamepadReport.DpadDown | GamepadReport.DpadLeft),
            (6, 0, 0, GamepadReport.DpadLeft), (7, 0, 0, GamepadReport.DpadLeft | GamepadReport.DpadUp), (0x20, 0x20, 0, GamepadReport.A | GamepadReport.Start | GamepadReport.DpadUp),
        ];
        foreach (var (b0, b1, b2, held) in buttons)
            Assert.Equal(held, Read(Report(model, bluetooth, Middle, b0: b0, b1: b1, b2: b2)).Buttons);
    }

    // Before the long ones are asked for: ten bytes, the same for both.
    [Theory]
    [InlineData(Ds4)]
    [InlineData(Sense)]
    public void TheShortBluetoothReportIsReadToo(SonyPadModel model)
    {
        byte[] report = [0x01, 128, 0, 128, 128, 0x28, 0x01, 0, 0, 200];
        Assert.True(SonyPad.Read(model, true, report, out var pad));
        Assert.Equal(new GamepadReport { ThumbLY = 32767, Buttons = GamepadReport.A | GamepadReport.LeftShoulder, RightTrigger = 200 }, pad);
        Assert.False(SonyPad.IsLong(true, report));
        Assert.True(SonyPad.IsLong(true, Report(model, true, Middle)));
        Assert.True(SonyPad.IsLong(false, Report(model, false, Middle)));
    }

    [Fact]
    public void ADamagedShortOrOtherReportIsNone()
    {
        foreach (var model in new[] { Ds4, Sense })
        {
            var good = Report(model, true, Middle, b0: 0x28);
            // Windows gives more room than a report has: what follows it doesn't count.
            Assert.True(SonyPad.Read(model, true, [.. good, .. new byte[469]], out _));
            for (var i = 0; i < good.Length; i++)
            {
                var bad = (byte[])good.Clone();
                bad[i] ^= 0x40;
                Assert.False(SonyPad.Read(model, true, bad, out _), $"byte {i}");
                Assert.False(SonyPad.Read(model, true, good.AsSpan(0, i), out _));
            }
            Assert.False(SonyPad.Read(model, false, [0x05, .. new byte[63]], out _));
            Assert.False(SonyPad.Read(model, false, [0x01, 1, 2, 3], out _));
            Assert.False(SonyPad.Read(model, false, [], out _));
        }
    }

    [Fact]
    public void TheMotorsReportIsAsDocumented()
    {
        Assert.Equal(0xCBF43926u, SonyPad.Checksum((byte)'1', "23456789"u8));       // CRC-32's known answer
        var r = new byte[SonyPad.MaxOutput];
        r.AsSpan().Fill(0xEE);

        Assert.Equal(48, SonyPad.Rumble(Sense, false, 3, low: 200, high: 100, r));
        Assert.Equal(new byte[] { 0x02, 0x03, 0, 100, 200, 0 }, r[..6]);
        Assert.All(r[5..], b => Assert.Equal(0, b));

        Assert.Equal(78, SonyPad.Rumble(Sense, true, 19, 200, 100, r));
        Assert.Equal(new byte[] { 0x31, 0x30, 0x10, 0x03, 0, 100, 200, 0 }, r[..8]);
        Assert.Equal(SonyPad.Checksum(0xA2, r.AsSpan(0, 74)), BinaryPrimitives.ReadUInt32LittleEndian(r.AsSpan(74)));

        Assert.Equal(32, SonyPad.Rumble(Ds4, false, 0, 200, 100, r));
        Assert.Equal(new byte[] { 0x05, 0x01, 0, 0, 100, 200, 0 }, r[..7]);

        Assert.Equal(78, SonyPad.Rumble(Ds4, true, 0, 200, 100, r));
        Assert.Equal(new byte[] { 0x11, 0xC4, 0, 0x01, 0, 0, 100, 200, 0 }, r[..9]);
        Assert.Equal(SonyPad.Checksum(0xA2, r.AsSpan(0, 74)), BinaryPrimitives.ReadUInt32LittleEndian(r.AsSpan(74)));

        // Stopping is said, not left out: the motors' bit is there with nothing in them.
        SonyPad.Rumble(Sense, false, 4, 0, 0, r);
        Assert.Equal(new byte[] { 0x02, 0x03, 0, 0, 0 }, r[..5]);
    }

    // ------------------------------------------------------------ one pad there twice

    private readonly GamepadTwins _twins = new(1, 1);

    // copy and pad: a button held, of the Xbox pad and of the PlayStation one.
    private void Run(bool copy, bool pad, float seconds, bool padThere = true)
    {
        GamepadReport[] reports = [new() { Buttons = copy ? GamepadReport.B : (ushort)0 }, new() { LeftTrigger = pad ? (byte)255 : (byte)0 }];
        bool[] there = [true, padThere];
        for (var t = 0f; t < seconds; t += 0.01f) _twins.Update(reports, there, 0.01f);
    }

    private void Press(int copyFirst)
    {
        if (copyFirst != 0) Run(copyFirst > 0, copyFirst < 0, 0.05f);
        Run(true, true, 0.1f);
        Run(false, false, 0.2f);
    }

    [Fact]
    public void APadAndItsCopyAreOneAfterThreePressesTogether()
    {
        Press(1);
        Press(-1);
        Assert.False(_twins.HasCopy(0) || _twins.IsCopy(0));
        Press(0);
        Assert.True(_twins.HasCopy(0) && _twins.IsCopy(0));
        // One press alone is a report lost, three are two pads.
        Run(false, true, 0.2f);
        Run(false, false, 0.2f);
        Assert.True(_twins.HasCopy(0));
        for (var i = 0; i < 2; i++)
        {
            Run(true, false, 0.2f);
            Run(false, false, 0.2f);
        }
        Assert.False(_twins.HasCopy(0));
        for (var i = 0; i < 3; i++) Press(0);
        Assert.True(_twins.HasCopy(0));
        Run(false, false, 0.05f, padThere: false);
        Assert.False(_twins.HasCopy(0));
    }

    [Fact]
    public void TwoPeoplePlayingAreTwo()
    {
        for (var i = 0; i < 20; i++)
        {
            Run(i % 2 == 0, i % 3 == 0, 0.15f);
            Run(false, false, 0.15f);
        }
        Assert.False(_twins.HasCopy(0));
    }

    [Fact]
    public void NothingHereAllocates()
    {
        GamepadReport[] reports = [new() { Buttons = 1 }, default];
        bool[] there = [true, true];
        var bytes = Report(Sense, true, Middle);
        var output = new byte[78];
        void All()
        {
            _twins.Update(reports, there, 0.01f);
            SonyPad.Read(Sense, true, bytes, out reports[1]);
            SonyPad.Rumble(Sense, true, 1, 2, 3, output);
        }
        All();
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++) All();
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
