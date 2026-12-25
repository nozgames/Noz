//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace NoZ;

public enum NetFieldKind : byte
{
    UInt,       // unsigned integer, Bits wide (1..32)
    Int,        // signed integer, Bits wide (1..32)
    Float,      // float (integral values small, others 32 bits)
    FloatFull,  // float, always 32 bits
    Angle,      // float degrees, quantized to 16 bits
}

public readonly struct NetField(int offset, int size, NetFieldKind kind, int bits)
{
    public readonly ushort Offset = (ushort)offset;
    public readonly byte Size = (byte)size;
    public readonly NetFieldKind Kind = kind;
    public readonly byte Bits = (byte)bits;

    // The field itself: NetField.Of(ref s, ref s.Pos.X, NetFieldKind.Float, 32), with s any value of the struct.
    // Whatever lies in the struct, and with nothing looked up by its name.
    public static NetField Of<T, TField>(ref T s, ref TField field, NetFieldKind kind, int bits) where T : unmanaged where TField : unmanaged =>
        new((int)Unsafe.ByteOffset(ref Unsafe.As<T, byte>(ref s), ref Unsafe.As<TField, byte>(ref field)), Unsafe.SizeOf<TField>(), kind, bits);

    // The others find it by its name, as it lies for native code: not for a struct with a bool or a char, which are
    // of another size there. A native build must not leave the fields out.
    private const DynamicallyAccessedMemberTypes Fields = DynamicallyAccessedMemberTypes.PublicFields | DynamicallyAccessedMemberTypes.NonPublicFields;

    public static NetField UInt<[DynamicallyAccessedMembers(Fields)] T>(string name, int bits) where T : unmanaged => Make<T>(name, NetFieldKind.UInt, bits);
    public static NetField Int<[DynamicallyAccessedMembers(Fields)] T>(string name, int bits) where T : unmanaged => Make<T>(name, NetFieldKind.Int, bits);
    public static NetField Float<[DynamicallyAccessedMembers(Fields)] T>(string name) where T : unmanaged => Make<T>(name, NetFieldKind.Float, 32);
    public static NetField FloatFull<[DynamicallyAccessedMembers(Fields)] T>(string name) where T : unmanaged => Make<T>(name, NetFieldKind.FloatFull, 32);
    public static NetField Angle<[DynamicallyAccessedMembers(Fields)] T>(string name) where T : unmanaged => Make<T>(name, NetFieldKind.Angle, 16);

    // Element of a fixed buffer or a Vector3 component: name of the field plus a byte offset inside it.
    public static NetField At<[DynamicallyAccessedMembers(Fields)] T>(string name, int extraOffset, int size, NetFieldKind kind, int bits) where T : unmanaged =>
        new((int)Marshal.OffsetOf<T>(name) + extraOffset, size, kind, bits);

    private static NetField Make<[DynamicallyAccessedMembers(Fields)] T>(string name, NetFieldKind kind, int bits) where T : unmanaged
    {
        var offset = (int)Marshal.OffsetOf<T>(name);
        var type = typeof(T).GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)?.FieldType
            ?? throw new ArgumentException($"{typeof(T).Name} has no field {name}");
        var size = RuntimeHelpers.SizeOf(type.TypeHandle);
        return new NetField(offset, size, kind, bits);
    }
}

// A struct's networked fields in a fixed order. Built once at startup.
public sealed class NetFieldTable
{
    public readonly NetField[] Fields;
    public readonly int StructSize;
    public readonly int CountBits;

    private NetFieldTable(NetField[] fields, int structSize)
    {
        Fields = fields;
        StructSize = structSize;
        var bits = 1;
        while ((1 << bits) <= fields.Length) bits++;
        CountBits = bits;
    }

    public static NetFieldTable Create<T>(params NetField[] fields) where T : unmanaged
    {
        var size = Unsafe.SizeOf<T>();
        foreach (var f in fields)
        {
            if (f.Size is not (1 or 2 or 4))
                throw new ArgumentException($"{typeof(T).Name}: field at {f.Offset} has unsupported size {f.Size}");
            if (f.Offset + f.Size > size)
                throw new ArgumentException($"{typeof(T).Name}: field at {f.Offset} is outside the struct");
            if (f.Bits is < 1 or > 32)
                throw new ArgumentException($"{typeof(T).Name}: field at {f.Offset} has invalid bit count {f.Bits}");
            if (f.Kind is NetFieldKind.Float or NetFieldKind.FloatFull or NetFieldKind.Angle && f.Size != 4)
                throw new ArgumentException($"{typeof(T).Name}: float field at {f.Offset} must be 4 bytes");
        }
        return new NetFieldTable(fields, size);
    }
}

// Field-by-field delta compression:
//   1 bit  "any change" (always 1 when force is set)
//   N bits index of the last changed field + 1
//   per field up to it: 1 bit changed; if changed: 1 bit nonzero; if nonzero: value.
// The reader starts from a copy of `from` and applies the changes.
public static unsafe class NetDelta
{
    public static bool Write<T>(ref MessageWriter writer, NetFieldTable table, in T from, in T to, bool force = false) where T : unmanaged
    {
        fixed (T* pf = &from)
        fixed (T* pt = &to)
            return Write(ref writer, table, (byte*)pf, (byte*)pt, force);
    }

    public static void Read<T>(ref MessageReader reader, NetFieldTable table, in T from, out T to) where T : unmanaged
    {
        to = from;
        fixed (T* pt = &to)
            Read(ref reader, table, (byte*)pt);
    }

    // Returns true if anything was written beyond the leading "no change" bit.
    public static bool Write(ref MessageWriter writer, NetFieldTable table, byte* from, byte* to, bool force)
    {
        var fields = table.Fields;
        var lastChanged = 0;
        for (var i = 0; i < fields.Length; i++)
            if (Load(from, fields[i]) != Load(to, fields[i]))
                lastChanged = i + 1;

        if (lastChanged == 0 && !force)
        {
            writer.WriteBits(0, 1);
            return false;
        }

        writer.WriteBits(1, 1);
        writer.WriteBits((uint)lastChanged, table.CountBits);

        for (var i = 0; i < lastChanged; i++)
        {
            ref readonly var f = ref fields[i];
            var a = Load(from, f);
            var b = Load(to, f);
            if (a == b)
            {
                writer.WriteBits(0, 1);
                continue;
            }

            writer.WriteBits(1, 1);
            if (b == 0)
            {
                writer.WriteBits(0, 1);
                continue;
            }
            writer.WriteBits(1, 1);
            WriteValue(ref writer, f, b);
        }
        return true;
    }

    public static bool Read(ref MessageReader reader, NetFieldTable table, byte* to)
    {
        if (reader.ReadBits(1) == 0)
            return false;

        var fields = table.Fields;
        var lastChanged = (int)reader.ReadBits(table.CountBits);
        if (lastChanged > fields.Length)
        {
            reader.Overflowed = true;
            return false;
        }

        for (var i = 0; i < lastChanged; i++)
        {
            ref readonly var f = ref fields[i];
            if (reader.ReadBits(1) == 0)
                continue;
            if (reader.ReadBits(1) == 0)
            {
                Store(to, f, 0);
                continue;
            }
            Store(to, f, ReadValue(ref reader, f));
        }
        return true;
    }

    // Writes every field in full; used for baselines when there is no reference state.
    public static void WriteFull<T>(ref MessageWriter writer, NetFieldTable table, in T value) where T : unmanaged
    {
        var zero = default(T);
        Write(ref writer, table, zero, value, force: true);
    }

    public static void ReadFull<T>(ref MessageReader reader, NetFieldTable table, out T value) where T : unmanaged
    {
        var zero = default(T);
        Read(ref reader, table, zero, out value);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint Load(byte* basePtr, in NetField f)
    {
        var p = basePtr + f.Offset;
        uint raw = f.Size switch
        {
            1 => *p,
            2 => Unsafe.ReadUnaligned<ushort>(p),
            _ => Unsafe.ReadUnaligned<uint>(p),
        };
        return Normalize(raw, f);
    }

    // Compares and writes only what goes on the wire, so unsent high bits never cause resends.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint Normalize(uint raw, in NetField f)
    {
        switch (f.Kind)
        {
            case NetFieldKind.UInt:
            case NetFieldKind.Int:
                return raw & MessageWriter.Mask(f.Bits);
            case NetFieldKind.Angle:
                return NetMath.AngleToShort(BitConverter.UInt32BitsToSingle(raw));
            default:
                return raw;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Store(byte* basePtr, in NetField f, uint wire)
    {
        uint raw;
        switch (f.Kind)
        {
            case NetFieldKind.Int:
                raw = SignExtend(wire, f.Bits);
                break;
            case NetFieldKind.Angle:
                raw = BitConverter.SingleToUInt32Bits(NetMath.ShortToAngle((ushort)wire));
                break;
            default:
                raw = wire;
                break;
        }

        var p = basePtr + f.Offset;
        switch (f.Size)
        {
            case 1: *p = (byte)raw; break;
            case 2: Unsafe.WriteUnaligned(p, (ushort)raw); break;
            default: Unsafe.WriteUnaligned(p, raw); break;
        }
    }

    private static void WriteValue(ref MessageWriter writer, in NetField f, uint wire)
    {
        switch (f.Kind)
        {
            case NetFieldKind.Float:
                writer.WriteCompressedFloat(BitConverter.UInt32BitsToSingle(wire));
                break;
            case NetFieldKind.FloatFull:
                writer.WriteBits(wire, 32);
                break;
            case NetFieldKind.Angle:
                writer.WriteBits(wire, 16);
                break;
            default:
                writer.WriteBits(wire, f.Bits);
                break;
        }
    }

    private static uint ReadValue(ref MessageReader reader, in NetField f) => f.Kind switch
    {
        NetFieldKind.Float => BitConverter.SingleToUInt32Bits(reader.ReadCompressedFloat()),
        NetFieldKind.FloatFull => reader.ReadBits(32),
        NetFieldKind.Angle => reader.ReadBits(16),
        _ => reader.ReadBits(f.Bits),
    };

    private static uint SignExtend(uint value, int bits)
    {
        if (bits >= 32) return value;
        var sign = 1u << (bits - 1);
        return (value ^ sign) - sign;
    }
}
