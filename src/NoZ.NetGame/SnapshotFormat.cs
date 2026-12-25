//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A snapshot in a message: u8 type, i32 server time, u32 the snapshot it is a delta from (0: none), the head,
//  then the entities that changed, in order of their numbers, and the highest number for the end. An entity is
//  its number, a bit "gone", and its delta: from the old snapshot, or from its baseline when it is new there.
//  Quake 3 SV_WriteSnapshotToClient, SV_EmitPacketEntities and CL_ParsePacketEntities. For recordings too.
//

using System.Runtime.CompilerServices;

namespace NoZ;

public static unsafe class SnapshotFormat<TNet, THead, TEntity>
    where TNet : struct, INetSnapshot<THead, TEntity> where THead : unmanaged where TEntity : unmanaged
{
    public static int MaxEntities => 1 << TNet.EntityNumBits;
    public static int EndNumber => MaxEntities - 1;         // no entity's: the last there can be has the one before it

    public static int Number(in TEntity entity) => TNet.Number(ref Unsafe.AsRef(in entity));

    // old, now: in order of number. baselines: one for each number. oldMessage 0: oldHead is default and old empty.
    public static void Write(ref MessageWriter w, int serverTime, uint oldMessage, in THead oldHead, in THead head,
        ReadOnlySpan<TEntity> old, ReadOnlySpan<TEntity> now, ReadOnlySpan<TEntity> baselines)
    {
        w.WriteByte(NetGameMessage.Snapshot);
        w.WriteInt(serverTime);
        w.WriteUInt(oldMessage);
        TNet.WriteHead(ref w, oldHead, head);

        var n = 0;
        var o = 0;
        while (n < now.Length || o < old.Length)
        {
            var newNum = n < now.Length ? Number(now[n]) : int.MaxValue;
            var oldNum = o < old.Length ? Number(old[o]) : int.MaxValue;
            if (newNum == oldNum)
            {
                if (!Same(old[o], now[n])) WriteEntity(ref w, newNum, old[o], now[n], force: false);
                n++;
                o++;
            }
            else if (newNum < oldNum)
            {
                WriteEntity(ref w, newNum, baselines[newNum], now[n], force: true);
                n++;
            }
            else
            {
                w.WriteBits((uint)oldNum, TNet.EntityNumBits);
                w.WriteBits(1, 1);
                o++;
            }
        }
        w.WriteBits((uint)EndNumber, TNet.EntityNumBits);
    }

    private static void WriteEntity(ref MessageWriter w, int number, in TEntity from, in TEntity to, bool force)
    {
        w.WriteBits((uint)number, TNet.EntityNumBits);
        w.WriteBits(0, 1);
        NetDelta.Write(ref w, TNet.EntityFields, from, to, force);
    }

    private static bool Same(in TEntity a, in TEntity b)
    {
        fixed (TEntity* pa = &a)
        fixed (TEntity* pb = &b)
            return new ReadOnlySpan<byte>(pa, sizeof(TEntity)).SequenceEqual(new ReadOnlySpan<byte>(pb, sizeof(TEntity)));
    }

    // What follows the head, merged with the old snapshot's: how many are in `into` now, or -1: something no
    // server sends. More than there is room for are left out.
    public static int ReadEntities(ref MessageReader r, ReadOnlySpan<TEntity> old, ReadOnlySpan<TEntity> baselines, Span<TEntity> into)
    {
        var n = 0;
        var o = 0;
        for (var last = -1; ;)
        {
            var number = (int)r.ReadBits(TNet.EntityNumBits);
            if (r.Overflowed || number <= last) return -1;
            if (number == EndNumber) break;
            last = number;
            while (o < old.Length && Number(old[o]) < number) Add(old[o++], into, ref n);
            var known = o < old.Length && Number(old[o]) == number;
            if (r.ReadBits(1) == 0)
            {
                NetDelta.Read(ref r, TNet.EntityFields, known ? old[o] : baselines[number], out TEntity entity);
                TNet.Number(ref entity) = number;
                if (!TNet.IsSane(entity)) return -1;
                Add(entity, into, ref n);
            }
            if (known) o++;
        }
        while (o < old.Length) Add(old[o++], into, ref n);
        return r.Overflowed ? -1 : n;

        static void Add(in TEntity entity, Span<TEntity> to, ref int n)
        {
            if (n < to.Length) to[n++] = entity;
        }
    }

    // ------------------------------------------------------------------ baselines, for the gamestate

    // What a new entity is a delta from: those there from the start. has: which numbers have one.
    public static void WriteBaselines(ref MessageWriter w, ReadOnlySpan<TEntity> baselines, ReadOnlySpan<bool> has)
    {
        w.WriteUShort((ushort)has.Count(true));
        for (var i = 0; i < has.Length; i++)
        {
            if (!has[i]) continue;
            w.WriteBits((uint)i, TNet.EntityNumBits);
            NetDelta.WriteFull(ref w, TNet.EntityFields, baselines[i]);
        }
    }

    public static void ReadBaselines(ref MessageReader r, Span<TEntity> baselines)
    {
        ClearBaselines(baselines);
        var count = r.ReadUShort();
        for (var i = 0; i < count && !r.Overflowed; i++)
        {
            var number = (int)r.ReadBits(TNet.EntityNumBits);
            NetDelta.ReadFull(ref r, TNet.EntityFields, out baselines[number]);
            TNet.Number(ref baselines[number]) = number;
        }
    }

    public static void ClearBaselines(Span<TEntity> baselines)
    {
        baselines.Clear();
        for (var i = 0; i < baselines.Length; i++) TNet.Number(ref baselines[i]) = i;
    }
}
