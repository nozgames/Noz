//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The server's side of the snapshots (Quake 3 sv_snapshot.c): each client's history, and the next one as a
//  delta from the newest it has acknowledged. Who is sent what is the game's: it adds them.
//

namespace NoZ;

public sealed class SnapshotServer<TNet, THead, TEntity>
    where TNet : struct, INetSnapshot<THead, TEntity> where THead : unmanaged where TEntity : unmanaged
{
    private struct Frame
    {
        public uint Message;            // the channel's sequence it went out with, 0: none
        public int ServerTime;
        public int SentMs;
        public int Count;
        public THead Head;
    }

    private struct ClientHistory
    {
        public uint Acked;              // 0: none
        public int Ping;
    }

    private readonly NetGameConfig _config;
    private readonly Frame[] _frames;           // Backup for each client
    private readonly TEntity[] _entities;       // MaxSnapshotEntities for each frame
    private readonly ClientHistory[] _clients;
    private readonly byte[] _message;
    private int _slot, _frame, _last;           // the one being made

    // One for each number, and which numbers have one: set at a level's start, sent in the gamestate.
    public readonly TEntity[] Baselines = new TEntity[SnapshotFormat<TNet, THead, TEntity>.MaxEntities];
    public readonly bool[] HasBaseline = new bool[SnapshotFormat<TNet, THead, TEntity>.MaxEntities];

    public SnapshotServer(in NetGameConfig config)
    {
        _config = config;
        _frames = new Frame[config.MaxClients * NetGameConfig.PowerOfTwo(config.Backup, nameof(config.Backup))];
        _entities = new TEntity[_frames.Length * config.MaxSnapshotEntities];
        _clients = new ClientHistory[config.MaxClients];
        _message = new byte[config.MaxSnapshotBytes];
        ClearBaselines();
    }

    public int Ping(int slot) => _clients[slot].Ping;
    public uint Acked(int slot) => _clients[slot].Acked;        // the newest it has said it has, 0: none

    // Another level: nobody has anything of it.
    public void Reset()
    {
        Array.Clear(_frames);
        Array.Clear(_clients);
    }

    // Somebody new in the slot.
    public void Reset(int slot)
    {
        Array.Clear(_frames, slot * _config.Backup, _config.Backup);
        _clients[slot] = default;
    }

    public void ClearBaselines()
    {
        Array.Clear(HasBaseline);
        SnapshotFormat<TNet, THead, TEntity>.ClearBaselines(Baselines);
    }

    public void SetBaseline(int number, in TEntity entity)
    {
        HasBaseline[number] = true;
        Baselines[number] = entity;
        TNet.Number(ref Baselines[number]) = number;
    }

    // What a client's message says it has (CmdReader.Acked).
    public void Acknowledge(int slot, uint message, int nowMs)
    {
        ref var client = ref _clients[slot];
        if (message == 0)
        {
            client.Acked = 0;
            return;
        }
        if (client.Acked != 0 && !NetMath.SequenceGreater(message, client.Acked)) return;
        ref var frame = ref _frames[FrameOf(slot, message)];
        if (frame.Message != message) return;
        client.Acked = message;
        client.Ping = nowMs - frame.SentMs;
    }

    // message: the sequence it will go out with, NetServer.GetChannel(slot).OutgoingSequence.
    public void Begin(int slot, uint message, int serverTime, int nowMs, in THead head)
    {
        _slot = slot;
        _frame = FrameOf(slot, message);
        _last = -1;
        ref var frame = ref _frames[_frame];
        frame.Message = message;
        frame.ServerTime = serverTime;
        frame.SentMs = nowMs;
        frame.Count = 0;
        frame.Head = head;
    }

    // In order of number. False: it is full.
    public bool Add(in TEntity entity)
    {
        var number = SnapshotFormat<TNet, THead, TEntity>.Number(entity);
        if (number <= _last) throw new ArgumentException("Entities are added in order of their numbers");
        ref var frame = ref _frames[_frame];
        if (frame.Count == _config.MaxSnapshotEntities) return false;
        _last = number;
        _entities[_frame * _config.MaxSnapshotEntities + frame.Count++] = entity;
        return true;
    }

    // The message, good until the next one. Empty: it doesn't fit.
    public ReadOnlySpan<byte> End()
    {
        ref var frame = ref _frames[_frame];
        // From the newest it has said it has, while neither side can have written over that.
        var acked = _clients[_slot].Acked;
        var old = FrameOf(_slot, acked);
        if (acked != 0 && (frame.Message - acked >= _config.Backup - 3 || _frames[old].Message != acked)) acked = 0;

        var w = new MessageWriter(_message);
        THead none = default;
        SnapshotFormat<TNet, THead, TEntity>.Write(ref w, frame.ServerTime, acked, acked != 0 ? _frames[old].Head : none, frame.Head,
            acked != 0 ? Entities(old) : default, Entities(_frame), Baselines);
        if (!w.Overflowed) return w.Data;
        Log.Error("Snapshot overflowed");
        return default;
    }

    private int FrameOf(int slot, uint message) => slot * _config.Backup + (int)(message & (uint)(_config.Backup - 1));

    private ReadOnlySpan<TEntity> Entities(int frame) => _entities.AsSpan(frame * _config.MaxSnapshotEntities, _frames[frame].Count);
}
