//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A build run by the JIT (a developer's, docs/launching.md) compiles a method at its first call,
//  on the thread that calls it: the first enemy, shot or kill of a run was a frame of 10 to 40 ms.
//  Here every method of the program's own assemblies (the platform's and graphics driver's too)
//  is compiled ahead by a few low priority
//  threads while it starts, and with them the generic methods they call over their own types
//  (List<Enemy>.Add, Span<Quaternion>...), found by reading the callers' IL. It compiles only, no
//  method and no static constructor runs. The system calls the roots declare (DllImport) are bound,
//  as the JIT makes each its own stub: the first key pressed was one. Native AOT has nothing to compile: Start does nothing.
//

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace NoZ;

public static class JitWarmup
{
    private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;
    private const int MaxDepth = 6;     // generics that call generics; ends one that grows its own arguments

    private static readonly ConcurrentQueue<(MethodBase Method, int Depth)> _queue = new();
    private static readonly ConcurrentDictionary<(IntPtr Method, IntPtr Type), byte> _seen = new();
    private static int _working;        // threads that may still queue more
    private static int _compiled;
    private static long _started;

    // Every method asked for is compiled (or there is no JIT).
    public static bool Done { get; private set; } = true;
    public static int Methods => _compiled;
    public static double Ms { get; private set; }

    // The JIT has compiled something by the time any code of ours runs, unless there is none.
    private static bool HasJit => System.Runtime.JitInfo.GetCompiledMethodCount(false) > 0;

    // At the program's start: the roots, and what they reference, whose name `ours` accepts.
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Only under the JIT, where nothing is trimmed.")]
    public static void Start(Assembly[] roots, Func<string, bool> ours)
    {
        if (!HasJit || !Done) return;
        Done = false;
        _started = Stopwatch.GetTimestamp();
        // A quarter of the machine: the start's own threads and whoever else is on it keep the rest.
        var threads = Math.Clamp(Environment.ProcessorCount / 4, 1, 6);
        var first = new Thread(() =>
        {
            var assemblies = new List<Assembly>(roots);
            for (var i = 0; i < assemblies.Count; i++)
                foreach (var name in assemblies[i].GetReferencedAssemblies())
                    if (ours(name.Name ?? "") && !assemblies.Exists(a => a.GetName().Name == name.Name))
                        try { assemblies.Add(Assembly.Load(name)); } catch (Exception) { }
            foreach (var assembly in assemblies)
                foreach (var type in TypesOf(assembly))
                    QueueType(type, Array.IndexOf(roots, assembly) >= 0);
            _working = threads;
            for (var i = 1; i < threads; i++) StartThread(Work, "jit warmup");
            Work();
        });
        first.Name = "jit warmup";
        first.IsBackground = true;
        first.Priority = ThreadPriority.BelowNormal;
        first.Start();
    }

    private static void StartThread(ThreadStart work, string name) =>
        new Thread(work) { Name = name, IsBackground = true, Priority = ThreadPriority.BelowNormal }.Start();

    [RequiresUnreferencedCode("Reads an assembly's types")]
    private static Type[] TypesOf(Assembly assembly)
    {
        try { return assembly.GetTypes(); }
        catch (ReflectionTypeLoadException e) { return e.Types.Where(t => t != null).ToArray()!; }
    }

    [RequiresUnreferencedCode("Reads a type's methods")]
    private static void QueueType(Type type, bool bindsCalls)
    {
        if (type.ContainsGenericParameters) return;     // compiled where it is used, with what it is used with
        foreach (var method in type.GetMethods(Declared))
            if ((method.Attributes & MethodAttributes.PinvokeImpl) == 0) Queue(method, 0);
            else if (bindsCalls && _seen.TryAdd((method.MethodHandle.Value, type.TypeHandle.Value), 0)) _queue.Enqueue((method, 0));
        foreach (var constructor in type.GetConstructors(Declared)) Queue(constructor, 0);     // the static one too: compiled, not run
    }

    private static void Queue(MethodBase method, int depth)
    {
        if (method.IsAbstract || method.ContainsGenericParameters || method.DeclaringType is not { } type || type.ContainsGenericParameters) return;
        if ((method.Attributes & MethodAttributes.PinvokeImpl) != 0 || (method.MethodImplementationFlags & (MethodImplAttributes.InternalCall | MethodImplAttributes.Runtime)) != 0) return;
        if (_seen.TryAdd((method.MethodHandle.Value, type.TypeHandle.Value), 0)) _queue.Enqueue((method, depth));
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Only under the JIT, where nothing is trimmed.")]
    private static void Work()
    {
        while (true)
        {
            if (_queue.TryDequeue(out var item))
            {
                try
                {
                    Compile(item.Method);
                    if (item.Depth < MaxDepth) QueueGenericCalls(item.Method, item.Depth + 1);
                }
                catch (Exception) { }       // what can't be compiled ahead is compiled when called, or never
                continue;
            }
            // Empty for now: another thread may still queue what its method calls.
            Interlocked.Decrement(ref _working);
            while (_queue.IsEmpty)
            {
                if (Volatile.Read(ref _working) == 0)
                {
                    Finish();
                    return;
                }
                Thread.Sleep(1);
            }
            Interlocked.Increment(ref _working);
        }
    }

    private static int _finished;

    private static void Finish()
    {
        if (Interlocked.Exchange(ref _finished, 1) != 0) return;
        Ms = Stopwatch.GetElapsedTime(_started).TotalMilliseconds;
        Done = true;
        Log.Info($"JIT warmup: {_compiled} methods ready {Ms:0} ms after the start");
        _seen.Clear();
    }

    private static void Compile(MethodBase method)
    {
        if ((method.Attributes & MethodAttributes.PinvokeImpl) != 0)
        {
            Marshal.Prelink((MethodInfo)method);
            return;
        }
        var typeArguments = method.DeclaringType!.IsGenericType ? method.DeclaringType.GetGenericArguments() : Type.EmptyTypes;
        var methodArguments = method.IsGenericMethod ? method.GetGenericArguments() : Type.EmptyTypes;
        if (typeArguments.Length + methodArguments.Length == 0)
            RuntimeHelpers.PrepareMethod(method.MethodHandle);
        else
        {
            var instantiation = new RuntimeTypeHandle[typeArguments.Length + methodArguments.Length];
            for (var i = 0; i < typeArguments.Length; i++) instantiation[i] = typeArguments[i].TypeHandle;
            for (var i = 0; i < methodArguments.Length; i++) instantiation[typeArguments.Length + i] = methodArguments[i].TypeHandle;
            RuntimeHelpers.PrepareMethod(method.MethodHandle, instantiation);
        }
        Interlocked.Increment(ref _compiled);
    }

    // ------------------------------------------------------------ the callers' IL

    // The operand's size in bytes by opcode (one-byte codes, then those after 0xFE); -1 a switch.
    private static readonly sbyte[] _operand = new sbyte[512];
    private static readonly bool[] _calls = new bool[512];

    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicFields, typeof(OpCodes))]
    static JitWarmup()
    {
        if (!HasJit) return;
        foreach (var field in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            if (field.GetValue(null) is not OpCode code) continue;
            var at = (code.Value & 0xFF) + (code.Size == 2 ? 256 : 0);
            _calls[at] = code.OperandType == OperandType.InlineMethod;
            _operand[at] = code.OperandType switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => -1,
                _ => 4,
            };
        }
    }

    // The generic methods, and methods of generic types, that method calls or takes the address of.
    [RequiresUnreferencedCode("Reads a method's IL")]
    private static void QueueGenericCalls(MethodBase method, int depth)
    {
        if (method.GetMethodBody()?.GetILAsByteArray() is not { } il) return;
        var typeArguments = method.DeclaringType!.IsGenericType ? method.DeclaringType.GetGenericArguments() : null;
        var methodArguments = method.IsGenericMethod ? method.GetGenericArguments() : null;
        for (var i = 0; i < il.Length;)
        {
            var code = (int)il[i++];
            if (code == 0xFE && i < il.Length) code = 256 + il[i++];
            var size = (int)_operand[code];
            if (size < 0) size = 4 + 4 * BitConverter.ToInt32(il, i);
            if (_calls[code])
            {
                MethodBase? called = null;
                try { called = method.Module.ResolveMethod(BitConverter.ToInt32(il, i), typeArguments, methodArguments); }
                catch (Exception) { }
                if (called != null && (called.IsGenericMethod || called.DeclaringType is { IsGenericType: true })) Queue(called, depth);
            }
            i += size;
        }
    }
}
