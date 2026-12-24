//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Uniform overrides: a named uniform's value for some of a frame's draws only. SetUniform
//  gives the frame's value, which every draw sees (the last one set wins, as the draws run at
//  EndFrame). OverrideUniform gives another value to the draws recorded after it in the same
//  state, until the state is popped (EndPass pops what BeginPass pushed) or ClearUniformOverride:
//  e.g. a UI scene that lights a model with an environment of its own while the world keeps
//  the level's. Replay sets the override before those draws and the frame's value after them.
//
//  One overridden uniform per state. The values are copied into a preallocated arena, so
//  nothing allocates per frame; the render thread takes the frame's overrides with its batches.
//

using NoZ.Platform;

namespace NoZ;

public static unsafe partial class Graphics
{
    private const int MaxUniformNames = 8;
    private const int MaxUniformOverrides = 64;
    private const int MaxUniformOverrideBytes = 64 * 1024;

    private struct UniformOverride
    {
        public int Name;            // _uniformNames
        public int Offset;          // the override's bytes in the arena
        public int RestoreOffset;   // the frame's value (ExecuteCommands), the same length
        public int Length;
    }

    // Every uniform SetUniform has given, with its latest value (to restore after an override).
    private static readonly string?[] _uniformNames = new string?[MaxUniformNames];
    private static readonly byte[]?[] _uniformValues = new byte[]?[MaxUniformNames];
    private static int _uniformNameCount;
    private static bool _uniformOverflowWarned;

    private static NativeArray<UniformOverride> _uniformOverrides;
    private static NativeArray<byte> _uniformOverrideBytes;
    private static NativeArray<UniformOverride> _renderUniformOverrides;
    private static NativeArray<byte> _renderUniformOverrideBytes;

    private static void InitUniformOverrides()
    {
        _uniformOverrides = new NativeArray<UniformOverride>(MaxUniformOverrides);
        _uniformOverrideBytes = new NativeArray<byte>(MaxUniformOverrideBytes);
        _renderUniformOverrides = new NativeArray<UniformOverride>(MaxUniformOverrides);
        _renderUniformOverrideBytes = new NativeArray<byte>(MaxUniformOverrideBytes);
    }

    private static void ShutdownUniformOverrides()
    {
        _uniformOverrides.Dispose();
        _uniformOverrideBytes.Dispose();
        _renderUniformOverrides.Dispose();
        _renderUniformOverrideBytes.Dispose();
    }

    private static int UniformName(string name)
    {
        for (var i = 0; i < _uniformNameCount; i++)
            if (ReferenceEquals(_uniformNames[i], name) || _uniformNames[i] == name)
                return i;
        if (_uniformNameCount >= MaxUniformNames)
            return -1;
        _uniformNames[_uniformNameCount] = name;
        return _uniformNameCount++;
    }

    private static void RememberUniform(string name, ReadOnlySpan<byte> data)
    {
        var slot = UniformName(name);
        if (slot < 0)
            return;
        ref var value = ref _uniformValues[slot];
        if (value == null || value.Length != data.Length)
            value = new byte[data.Length];
        data.CopyTo(value);
    }

    // The draws recorded from here in this state see data as the uniform called name.
    public static void OverrideUniform<T>(string name, in T data) where T : unmanaged
    {
        fixed (T* ptr = &data)
            OverrideUniform(name, new ReadOnlySpan<byte>(ptr, sizeof(T)));
    }

    public static void OverrideUniform(string name, ReadOnlySpan<byte> data)
    {
        var slot = UniformName(name);
        if (slot < 0 || !_uniformOverrides.CheckCapacity(1) || !_uniformOverrideBytes.CheckCapacity(data.Length * 2))
        {
            if (!_uniformOverflowWarned)
            {
                _uniformOverflowWarned = true;
                Log.Warning($"Graphics: uniform override budget exhausted ({MaxUniformOverrides} overrides, {MaxUniformOverrideBytes} bytes, {MaxUniformNames} names); '{name}' keeps the frame's value.");
            }
            return;
        }

        ref var o = ref _uniformOverrides.Add();
        o.Name = slot;
        o.Length = data.Length;
        o.Offset = _uniformOverrideBytes.Length;
        _uniformOverrideBytes.AddRange(data);
        o.RestoreOffset = _uniformOverrideBytes.Length;
        _uniformOverrideBytes.AddRange(data.Length);    // filled by ExecuteCommands

        CurrentState.UniformOverride = (ushort)_uniformOverrides.Length;
        _batchStateDirty = true;
    }

    public static void ClearUniformOverride()
    {
        if (CurrentState.UniformOverride == 0)
            return;
        CurrentState.UniformOverride = 0;
        _batchStateDirty = true;
    }

    // ExecuteCommands, before the batches go: the frame's final value of each overridden
    // uniform (zeros when none was set), which Replay restores after the override's draws.
    private static void FinishUniformOverrides()
    {
        for (var i = 0; i < _uniformOverrides.Length; i++)
        {
            ref var o = ref _uniformOverrides[i];
            var restore = _uniformOverrideBytes.AsSpan(o.RestoreOffset, o.Length);
            var value = _uniformValues[o.Name];
            if (value != null && value.Length == o.Length)
                value.CopyTo(restore);
            else
                restore.Clear();
        }
    }

    private static void ClearUniformOverrides()
    {
        _uniformOverrides.Clear();
        _uniformOverrideBytes.Clear();
    }

    // Replay: from the override applied (index + 1, 0 = none) to the next batch's.
    private static void SwitchUniformOverride(IGraphicsDriver driver, int from, int to,
        ReadOnlySpan<UniformOverride> overrides, ReadOnlySpan<byte> bytes)
    {
        if (from > 0 && from <= overrides.Length)
        {
            ref readonly var o = ref overrides[from - 1];
            driver.SetUniform(_uniformNames[o.Name]!, bytes.Slice(o.RestoreOffset, o.Length));
        }
        if (to > 0 && to <= overrides.Length)
        {
            ref readonly var o = ref overrides[to - 1];
            driver.SetUniform(_uniformNames[o.Name]!, bytes.Slice(o.Offset, o.Length));
        }
    }
}
