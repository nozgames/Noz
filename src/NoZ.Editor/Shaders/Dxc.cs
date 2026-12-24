//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace NoZ.Editor;

// HLSL to DXIL with DXC (dxcompiler.dll and dxil.dll, from the Microsoft.Direct3D.DXC
// package, copied beside the editor). Bound by hand like the D3D12 driver: the one export,
// and IDxcCompiler3 / IDxcResult / IDxcBlob methods called by their slot.
//
// The output is the shader asset's code for the D3D12 driver ("NZDX"): vs_main, vs_instanced
// (where the source has one) and fs_main, each compiled to Shader Model 6.6.
public static unsafe class Dxc
{
    public const string TargetModel = "6_6";
    private const uint Magic = 0x58445A4E;
    private const uint ContainerVersion = 1;
    private const uint CodePageUtf8 = 65001;

    private static readonly Guid CLSID_DxcCompiler = new("73e22d93-e6ce-47f3-b5bf-f0664f39c1b0");
    private static readonly Guid IID_IDxcCompiler3 = new("228B4687-5A6A-4730-900C-9702B2203F54");
    private static readonly Guid IID_IDxcResult = new("58346CDA-DDE7-4497-9461-6F87AF5E0659");

    [StructLayout(LayoutKind.Sequential)]
    private struct DxcBuffer
    {
        public void* Ptr;
        public nuint Size;
        public uint Encoding;
    }

    [DllImport("dxcompiler.dll")]
    private static extern int DxcCreateInstance(Guid* clsid, Guid* iid, nint* instance);

    private static void** Table(nint com) => *(void***)com;
    private static void Release(nint com)
    {
        if (com != 0) ((delegate* unmanaged<nint, uint>)Table(com)[2])(com);
    }

    // One compiler a thread: shaders compile on workers (ShaderDocument) and an IDxcCompiler3
    // is not to be shared between threads.
    [ThreadStatic] private static nint _compiler;

    private static nint Compiler
    {
        get
        {
            if (_compiler != 0) return _compiler;
            nint compiler = 0;
            var clsid = CLSID_DxcCompiler;
            var iid = IID_IDxcCompiler3;
            var hr = DxcCreateInstance(&clsid, &iid, &compiler);
            if (hr < 0 || compiler == 0)
                throw new InvalidOperationException($"DXC: could not create the compiler (0x{hr:X8}). Is dxcompiler.dll beside the editor?");
            _compiler = compiler;
            return _compiler;
        }
    }

    // Inlines `#include "file"` relative to the including file, so no include handler is needed.
    public static string Preprocess(string path, HashSet<string>? seen = null)
    {
        seen ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var full = System.IO.Path.GetFullPath(path);
        if (!seen.Add(full))
            return "";

        var dir = System.IO.Path.GetDirectoryName(full)!;
        var source = File.ReadAllText(full);
        return Regex.Replace(source, @"^\s*#\s*include\s+""([^""]+)""", m =>
            Preprocess(System.IO.Path.Combine(dir, m.Groups[1].Value), seen), RegexOptions.Multiline);
    }

    public static byte[] Compile(string source, string name, string entryPoint, string profile)
    {
        var bytes = Encoding.UTF8.GetBytes(source);
        string[] args =
        [
            name,
            "-E", entryPoint,
            "-T", profile,
            "-HV", "2021",
            "-O3",
            "-Qstrip_debug",
            "-Qstrip_reflect",
        ];

        var argPtrs = stackalloc nint[args.Length];
        for (var i = 0; i < args.Length; i++)
            argPtrs[i] = Marshal.StringToHGlobalUni(args[i]);

        nint result = 0;
        try
        {
            fixed (byte* src = bytes)
            {
                var buffer = new DxcBuffer { Ptr = src, Size = (nuint)bytes.Length, Encoding = CodePageUtf8 };
                var iid = IID_IDxcResult;
                var compiler = Compiler;
                var hr = ((delegate* unmanaged<nint, DxcBuffer*, nint*, uint, nint, Guid*, nint*, int>)Table(compiler)[3])(
                    compiler, &buffer, argPtrs, (uint)args.Length, 0, &iid, &result);
                if (hr < 0 || result == 0)
                    throw new InvalidOperationException($"DXC: compile call failed (0x{hr:X8})");
            }

            int status;
            ((delegate* unmanaged<nint, int*, int>)Table(result)[3])(result, &status);

            var messages = ReadErrors(result);
            if (status < 0)
                throw new InvalidOperationException($"DXC: {name} ({entryPoint}) failed:\n{messages}");
            if (!string.IsNullOrWhiteSpace(messages))
                Log.Warning($"DXC: {name} ({entryPoint}):\n{messages}");

            nint blob = 0;
            ((delegate* unmanaged<nint, nint*, int>)Table(result)[4])(result, &blob);
            try
            {
                var ptr = ((delegate* unmanaged<nint, void*>)Table(blob)[3])(blob);
                var size = ((delegate* unmanaged<nint, nuint>)Table(blob)[4])(blob);
                return new ReadOnlySpan<byte>(ptr, (int)size).ToArray();
            }
            finally
            {
                Release(blob);
            }
        }
        finally
        {
            Release(result);
            for (var i = 0; i < args.Length; i++)
                Marshal.FreeHGlobal(argPtrs[i]);
        }
    }

    private static string ReadErrors(nint result)
    {
        nint errors = 0;
        ((delegate* unmanaged<nint, nint*, int>)Table(result)[5])(result, &errors);
        if (errors == 0)
            return "";
        try
        {
            var ptr = ((delegate* unmanaged<nint, void*>)Table(errors)[3])(errors);
            var size = ((delegate* unmanaged<nint, nuint>)Table(errors)[4])(errors);
            if (ptr == null || size == 0) return "";
            return Encoding.UTF8.GetString((byte*)ptr, (int)size).TrimEnd('\0');
        }
        finally
        {
            Release(errors);
        }
    }

    // DXC is Windows DLLs, and only the D3D12 driver reads DXIL: an import elsewhere (a Mac's,
    // the game's docs/mac.md) writes the shader asset with no code, which the Metal driver never reads and
    // the D3D12 driver refuses by name; a Windows import exports such an asset again
    // (ShaderDocument.IsExportIncomplete).
    public static bool Available => OperatingSystem.IsWindows();

    private static int _skippedNoted;

    // The D3D12 shader asset's code: each stage's DXIL behind its length; empty where DXC is not
    // Available.
    public static byte[] CompileContainer(string hlslPath)
    {
        if (!Available)
        {
            if (Interlocked.Exchange(ref _skippedNoted, 1) == 0)
                Log.Info("Shaders: no DXC on this system: shader assets carry their Metal source only (no DXIL; Direct3D 12 can't load them)");
            return [];
        }

        var source = Preprocess(hlslPath);
        var name = System.IO.Path.GetFileName(hlslPath);
        var vs = Compile(source, name, "vs_main", "vs_" + TargetModel);
        var vsInstanced = Regex.IsMatch(source, @"\bvs_instanced\s*\(")
            ? Compile(source, name, "vs_instanced", "vs_" + TargetModel)
            : [];
        var ps = Compile(source, name, "fs_main", "ps_" + TargetModel);

        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(Magic);
        writer.Write(ContainerVersion);
        writer.Write((uint)vs.Length); writer.Write(vs);
        writer.Write((uint)vsInstanced.Length); writer.Write(vsInstanced);
        writer.Write((uint)ps.Length); writer.Write(ps);
        writer.Flush();
        return stream.ToArray();
    }

    // The binding list from the NOZ_* declarations (see noz.hlsli), in binding order. Every
    // NOZ_<KIND>(name, <number>) is a binding declaration: one of a kind this doesn't know is an
    // error, not left out, since a binding left out of the table is never set by the driver and
    // the shader would read whatever another draw left in it.
    public static List<ShaderBinding> ParseBindings(string source)
    {
        var bindings = new SortedDictionary<uint, ShaderBinding>();
        var pattern = @"\bNOZ_([A-Z0-9_]+)\s*\(\s*(\w+)\s*,\s*(\d+)\s*\)";
        foreach (Match match in Regex.Matches(source, pattern))
        {
            ShaderBindingType type = match.Groups[1].Value switch
            {
                "UNIFORM" => ShaderBindingType.UniformBuffer,
                "TEXTURE2D_ARRAY" => ShaderBindingType.Texture2DArray,
                "TEXTURE2D_UINT" => ShaderBindingType.Texture2DUnfilterable,
                "TEXTURE2D" => ShaderBindingType.Texture2D,
                "TEXTURE_DEPTH" => ShaderBindingType.TextureDepth,
                "SAMPLER_COMPARISON" => ShaderBindingType.SamplerComparison,
                "SAMPLER" => ShaderBindingType.Sampler,
                var kind => throw new InvalidOperationException(
                    $"Unknown binding declaration NOZ_{kind}({match.Groups[2].Value}, {match.Groups[3].Value}): noz.hlsli's kinds are UNIFORM, TEXTURE2D, TEXTURE2D_ARRAY, TEXTURE2D_UINT, TEXTURE_DEPTH, SAMPLER, SAMPLER_COMPARISON (Dxc.ParseBindings)"),
            };
            var binding = uint.Parse(match.Groups[3].Value);
            bindings[binding] = new ShaderBinding { Binding = binding, Type = type, Name = match.Groups[2].Value };
        }
        return bindings.Values.ToList();
    }

    // The vertex format hash (VertexFormatHash) of the VertexInput struct's `type name : LOCn`.
    public static uint ComputeVertexInputHash(string source)
    {
        var structMatch = Regex.Match(source, @"struct\s+VertexInput\s*\{([^}]+)\}");
        if (!structMatch.Success)
            return 0;

        var matches = Regex.Matches(structMatch.Groups[1].Value, @"(\w+)\s+\w+\s*:\s*LOC(\d+)");
        var attrs = new (int location, int components, VertexAttribType type)[matches.Count];
        for (var i = 0; i < matches.Count; i++)
        {
            var hlslType = matches[i].Groups[1].Value;
            var location = int.Parse(matches[i].Groups[2].Value);
            var isInt = hlslType.StartsWith("int") || hlslType.StartsWith("uint");
            var digits = hlslType.TrimStart('u', 'i', 'n', 't', 'f', 'l', 'o', 'a');
            var components = digits.Length > 0 && char.IsDigit(digits[0]) ? digits[0] - '0' : 1;
            attrs[i] = (location, components, isInt ? VertexAttribType.Int : VertexAttribType.Float);
        }
        return VertexFormatHash.Compute(attrs);
    }
}
