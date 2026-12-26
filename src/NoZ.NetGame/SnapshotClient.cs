//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A client's side of the snapshots: reads them (Quake 3 CL_ParseSnapshot), knows what time it is on the server
//  (ServerClock) and which two to draw between (CG_ProcessSnapshots). Snapshots are named by their index here,
//  0 to Backup - 1.
//

namespace NoZ;

public sealed class SnapshotClient<TNet, THead, TEntity>
    where TNet : struct, INetSnapshot<THead, TEntity> where THead : unmanaged where TEntity : unmanaged
{
    private struct Snapshot
    {
        public bool Valid;
        public uint Message;            // the channel's sequence the server sent it with
        public uint DeltaFrom;
        public int ServerTime;
        public int Count;
        public THead Head;
    }

    private readonly NetGameConfig _config;
    private readonly Snapshot[] _snapshots;
    private readonly TEntity[] _entities;       // MaxSnapshotEntities for each
    private readonly TEntity[] _reading;        // a damaged one touches nothing that is kept
    private uint _told;                         // the last NextReached gave, 0: none

    public readonly TEntity[] Baselines = new TEntity[SnapshotFormat<TNet, THead, TEntity>.MaxEntities];    // from the gamestate
    public ServerClock Clock;
    public int Newest { get; private set; } = -1;   // -1: none yet
    public bool HasNew { get; private set; }        // since the last AdvanceTime
    public int Taken { get; private set; }
    public int Refused { get; private set; }        // damaged, or a delta from one that never came

    public SnapshotClient(in NetGameConfig config)
    {
        _config = config;
        _snapshots = new Snapshot[NetGameConfig.PowerOfTwo(config.Backup, nameof(config.Backup))];
        _entities = new TEntity[config.Backup * config.MaxSnapshotEntities];
        _reading = new TEntity[config.MaxSnapshotEntities];
        SnapshotFormat<TNet, THead, TEntity>.ClearBaselines(Baselines);
    }

    public ref readonly THead Head(int snapshot) => ref _snapshots[snapshot].Head;
    public int Time(int snapshot) => _snapshots[snapshot].ServerTime;
    public uint Message(int snapshot) => _snapshots[snapshot].Message;
    public uint DeltaFrom(int snapshot) => _snapshots[snapshot].DeltaFrom;         // 0: it came whole
    public ReadOnlySpan<TEntity> Entities(int snapshot) => _entities.AsSpan(snapshot * _config.MaxSnapshotEntities, _snapshots[snapshot].Count);
    public uint NewestMessage => Newest < 0 ? 0 : _snapshots[Newest].Message;       // to acknowledge

    // Another server or level. The baselines stay: they come with the gamestate.
    public void Reset()
    {
        Array.Clear(_snapshots);
        Clock.Reset();
        Newest = -1;
        HasNew = false;
        _told = 0;
    }

    // sequence: the message's, NetEvent.Sequence. False: not taken. On a bad line that happens (it is late, or a
    // delta from one that was lost): the server hears of it by what is acknowledged, and sends a whole one.
    public bool Read(ReadOnlySpan<byte> message, uint sequence)
    {
        var r = new MessageReader(message);
        if (r.ReadByte() != NetGameMessage.Snapshot) return false;
        if (Newest >= 0 && !NetMath.SequenceGreater(sequence, NewestMessage)) return false;

        var snapshot = new Snapshot { Valid = true, Message = sequence, ServerTime = r.ReadInt() };
        var delta = snapshot.DeltaFrom = r.ReadUInt();
        var old = IndexOf(delta);
        if (delta != 0 && (!_snapshots[old].Valid || _snapshots[old].Message != delta))
        {
            Refused++;
            return false;
        }

        THead none = default;
        TNet.ReadHead(ref r, delta != 0 ? _snapshots[old].Head : none, out snapshot.Head);
        snapshot.Count = SnapshotFormat<TNet, THead, TEntity>.ReadEntities(ref r, delta != 0 ? Entities(old) : default, Baselines, _reading);
        if (r.Overflowed || snapshot.Count < 0 || snapshot.ServerTime is < 0 or > ServerClock.MaxTime || !TNet.IsSane(snapshot.Head))
        {
            Refused++;
            return false;
        }

        Newest = IndexOf(sequence);
        _snapshots[Newest] = snapshot;
        _reading.AsSpan(0, snapshot.Count).CopyTo(_entities.AsSpan(Newest * _config.MaxSnapshotEntities));
        HasNew = true;
        Taken++;
        return true;
    }

    // Once a frame, after the messages; not while the server is paused. clockMs: the client's own clock.
    public void AdvanceTime(int clockMs, bool stepped = false)
    {
        if (Newest < 0) return;
        Clock.Advance(clockMs, Time(Newest), HasNew, stepped);
        HasNew = false;
    }

    // ------------------------------------------------------------------ drawing

    // What to draw between at this time: the newest at or before it, the oldest after it (-1: none, go on from the
    // first for a little), and how far it is from one to the other. False: there is none at all.
    public bool Pair(int time, out int from, out int to, out float t)
    {
        from = to = -1;
        t = 0f;
        for (var i = 0; i < _snapshots.Length; i++)
        {
            ref var s = ref _snapshots[i];
            if (!s.Valid) continue;
            if (s.ServerTime <= time)
            {
                if (from < 0 || s.ServerTime > _snapshots[from].ServerTime || Again(s, _snapshots[from])) from = i;
            }
            else if (to < 0 || s.ServerTime < _snapshots[to].ServerTime || Again(s, _snapshots[to])) to = i;
        }
        if (from < 0) (from, to) = (to, -1);        // before all of them: the oldest as it is
        if (to >= 0) t = (time - Time(from)) / (float)(Time(to) - Time(from));
        return from >= 0;

        // A server that was paused sends the time it stood at once more, with what changed meanwhile.
        static bool Again(in Snapshot s, in Snapshot other) =>
            s.ServerTime == other.ServerTime && NetMath.SequenceGreater(s.Message, other.Message);
    }

    // The same entity in Pair's later snapshot. False: it is gone there, or somewhere else at once (Jumped), and is
    // drawn where it is until then. at: 0 at first; it walks on as the entities are asked for in order.
    public bool Later(int to, ref int at, in TEntity entity, out TEntity later)
    {
        if (to >= 0)
        {
            var number = SnapshotFormat<TNet, THead, TEntity>.Number(entity);
            var entities = Entities(to);
            while (at < entities.Length && SnapshotFormat<TNet, THead, TEntity>.Number(entities[at]) < number) at++;
            if (at < entities.Length && SnapshotFormat<TNet, THead, TEntity>.Number(entities[at]) == number && !TNet.Jumped(entity, entities[at]))
            {
                later = entities[at];
                return true;
            }
        }
        later = default;
        return false;
    }

    // Each snapshot the time has come to, once and in order: for the events in it. Until it is false.
    public bool NextReached(int time, out int snapshot)
    {
        snapshot = -1;
        if (Newest < 0) return false;
        var newest = NewestMessage;
        var n = _told == 0 || newest - _told >= (uint)_snapshots.Length ? newest - (uint)_snapshots.Length + 1 : _told + 1;
        for (; !NetMath.SequenceGreater(n, newest); n++)
        {
            var i = IndexOf(n);
            if (_snapshots[i].Valid && _snapshots[i].Message == n)
            {
                if (_snapshots[i].ServerTime > time) return false;
                snapshot = i;
            }
            _told = n;                              // lost: it is never drawn either
            if (snapshot >= 0) return true;
        }
        return false;
    }

    private int IndexOf(uint message) => (int)(message & (uint)(_snapshots.Length - 1));
}
