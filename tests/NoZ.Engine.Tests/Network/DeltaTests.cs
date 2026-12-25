//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Runtime.InteropServices;
using Xunit;

namespace NoZ.Network.Tests;

[StructLayout(LayoutKind.Sequential)]
public struct TestState
{
    public int Number;
    public int Type;
    public float X, Y, Z;
    public float Yaw;
    public short Health;
    public byte Weapon;
    public sbyte Move;
    public int Flags;
    public int Local; // not networked
}

public class DeltaTests
{
    private static readonly NetFieldTable Table = NetFieldTable.Create<TestState>(
        NetField.UInt<TestState>(nameof(TestState.Number), 10),
        NetField.UInt<TestState>(nameof(TestState.Type), 8),
        NetField.Float<TestState>(nameof(TestState.X)),
        NetField.Float<TestState>(nameof(TestState.Y)),
        NetField.FloatFull<TestState>(nameof(TestState.Z)),
        NetField.Angle<TestState>(nameof(TestState.Yaw)),
        NetField.Int<TestState>(nameof(TestState.Health), 16),
        NetField.UInt<TestState>(nameof(TestState.Weapon), 8),
        NetField.Int<TestState>(nameof(TestState.Move), 8),
        NetField.UInt<TestState>(nameof(TestState.Flags), 32));

    private static TestState Sample() => new()
    {
        Number = 513,
        Type = 3,
        X = 12.5f,
        Y = -100f,
        Z = 0.001f,
        Yaw = 90f,
        Health = -20,
        Weapon = 7,
        Move = -127,
        Flags = unchecked((int)0xDEADBEEF),
        Local = 99,
    };

    private struct WithBools
    {
        public bool First, Second;
        public float X;
    }

    // Where the field lies, and not where it would for native code: there a bool has four bytes.
    [Fact]
    public void Of_TakesTheFieldItself()
    {
        TestState s = default;
        Assert.Equal(NetField.UInt<TestState>(nameof(TestState.Weapon), 8), NetField.Of(ref s, ref s.Weapon, NetFieldKind.UInt, 8));
        Assert.Equal(NetField.Float<TestState>(nameof(TestState.Y)), NetField.Of(ref s, ref s.Y, NetFieldKind.Float, 32));

        WithBools b = default;
        var table = NetFieldTable.Create<WithBools>(
            NetField.Of(ref b, ref b.Second, NetFieldKind.UInt, 1),
            NetField.Of(ref b, ref b.X, NetFieldKind.Float, 32));
        var buffer = new byte[64];
        var w = new MessageWriter(buffer);
        NetDelta.Write(ref w, table, b, new WithBools { First = false, Second = true, X = 2.5f });
        var r = new MessageReader(w.Data);
        NetDelta.Read(ref r, table, b, out var read);
        Assert.Equal((false, true, 2.5f), (read.First, read.Second, read.X));
    }

    [Fact]
    public void NoChange_IsOneBit()
    {
        var a = Sample();
        var buffer = new byte[64];
        var w = new MessageWriter(buffer);
        Assert.False(NetDelta.Write(ref w, Table, a, a));
        Assert.Equal(1, w.BitPosition);

        var r = new MessageReader(buffer.AsSpan(0, w.Length));
        NetDelta.Read(ref r, Table, a, out var b);
        Assert.Equal(a, b);
    }

    [Fact]
    public void FullState_RoundTrips_FromZero()
    {
        var a = Sample();
        var buffer = new byte[128];
        var w = new MessageWriter(buffer);
        NetDelta.WriteFull(ref w, Table, a);

        var r = new MessageReader(buffer.AsSpan(0, w.Length));
        NetDelta.ReadFull(ref r, Table, out TestState b);
        Assert.Equal(a.Number, b.Number);
        Assert.Equal(a.Type, b.Type);
        Assert.Equal(a.X, b.X);
        Assert.Equal(a.Y, b.Y);
        Assert.Equal(a.Z, b.Z);
        Assert.Equal(a.Yaw, b.Yaw, 0.01f);
        Assert.Equal(a.Health, b.Health);
        Assert.Equal(a.Weapon, b.Weapon);
        Assert.Equal(a.Move, b.Move);
        Assert.Equal(a.Flags, b.Flags);
        Assert.Equal(0, b.Local);
    }

    [Fact]
    public void OneFieldChange_SendsOnlyUpToIt()
    {
        var a = Sample();
        var b = a;
        b.Type = 4;

        var buffer = new byte[64];
        var w = new MessageWriter(buffer);
        Assert.True(NetDelta.Write(ref w, Table, a, b));
        // 1 (changed) + 4 (count) + field0 unchanged (1) + field1 changed (1 + 1 + 8)
        Assert.Equal(1 + Table.CountBits + 1 + 10, w.BitPosition);

        var r = new MessageReader(buffer.AsSpan(0, w.Length));
        NetDelta.Read(ref r, Table, a, out var c);
        Assert.Equal(b, c);
    }

    [Fact]
    public void ChangeToZero_RoundTrips()
    {
        var a = Sample();
        var b = a;
        b.Flags = 0;
        b.X = 0;
        b.Health = 0;

        var buffer = new byte[64];
        var w = new MessageWriter(buffer);
        NetDelta.Write(ref w, Table, a, b);
        var r = new MessageReader(buffer.AsSpan(0, w.Length));
        NetDelta.Read(ref r, Table, a, out var c);
        Assert.Equal(b, c);
    }

    [Fact]
    public void Random_Sequences_RoundTrip()
    {
        var random = new NetRandom(77);
        var buffer = new byte[256];
        var current = Sample();
        current.Local = 0;
        for (var i = 0; i < 5000; i++)
        {
            var next = current;
            if (random.NextFloat() < 0.3f) next.Number = (int)(random.NextUInt() & 1023);
            if (random.NextFloat() < 0.3f) next.X = random.Range(-5000, 5000);
            if (random.NextFloat() < 0.3f) next.Y = random.NextFloat() * 1000f - 500f;
            if (random.NextFloat() < 0.3f) next.Z = random.NextFloat();
            if (random.NextFloat() < 0.3f) next.Health = (short)random.Range(-32768, 32767);
            if (random.NextFloat() < 0.3f) next.Move = (sbyte)random.Range(-128, 127);
            if (random.NextFloat() < 0.3f) next.Flags = (int)random.NextUInt();
            if (random.NextFloat() < 0.3f) next.Yaw = NetMath.ShortToAngle(NetMath.AngleToShort(random.NextFloat() * 360f));

            var w = new MessageWriter(buffer);
            NetDelta.Write(ref w, Table, current, next);
            Assert.False(w.Overflowed);
            var r = new MessageReader(buffer.AsSpan(0, w.Length));
            NetDelta.Read(ref r, Table, current, out var got);
            Assert.False(r.Overflowed);
            Assert.Equal(next, got);
            current = got;
        }
    }

    [Fact]
    public void Angle_SubQuantumChange_IsNotSent()
    {
        var a = Sample();
        var b = a;
        b.Yaw = a.Yaw + 0.0001f;
        var buffer = new byte[64];
        var w = new MessageWriter(buffer);
        Assert.False(NetDelta.Write(ref w, Table, a, b));
    }

    [Fact]
    public void Table_RejectsFieldOutsideStruct()
    {
        Assert.Throws<ArgumentException>(() => NetFieldTable.Create<TestState>(new NetField(1000, 4, NetFieldKind.UInt, 32)));
    }
}
