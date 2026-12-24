//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Diagnostics;
using System.Runtime.CompilerServices;
using NoZ.Platform.Steam;
using Xunit;

namespace NoZ.Network.Tests;

// Valve's structs as our binding reads them (SteamLayout) against what a C++ compiler makes of
// Valve's headers (steam_layout.cpp): the committed output of each system, and this system's
// compiler now. A wrong offset reads garbage, not an error: these are the only check.
public class SteamLayoutTests
{
    private static string Here([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;
    private static string EngineRoot => Path.GetFullPath(Path.Combine(Here(), "..", "..", ".."));

    private static Dictionary<string, int> ParseLines(string text)
    {
        var d = new Dictionary<string, int>();
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var space = line.LastIndexOf(' ');
            d[line[..space]] = int.Parse(line[(space + 1)..]);
        }
        return d;
    }

    private static void AssertMatches(SteamLayout layout, Dictionary<string, int> compiled, string source)
    {
        var ours = layout.Lines().ToList();
        Assert.Equal(compiled.Count, ours.Count);
        foreach (var (name, value) in ours)
        {
            Assert.True(compiled.TryGetValue(name, out var c), $"{source} has no {name}");
            Assert.True(c == value, $"{layout.System}: {name} is {c} in {source}, {value} in SteamLayout");
        }
    }

    [Theory]
    [InlineData("windows")]
    [InlineData("macos")]
    public void Table_MatchesTheCommittedCompilerOutput(string system)
    {
        var layout = system == "windows" ? SteamLayout.Windows : SteamLayout.MacOS;
        var file = Path.Combine(Here(), $"steam_layout.{system}.txt");
        AssertMatches(layout, ParseLines(File.ReadAllText(file)), file);
    }

    // Compiles steam_layout.cpp with this system's compiler (MSVC found by vswhere on Windows,
    // clang++ on a Mac), runs it, and holds its output against the committed file and the table.
    [SteamSdkFact]
    public void Table_MatchesThisSystemsCompiler()
    {
        var system = OperatingSystem.IsMacOS() ? "macos" : "windows";
        var output = Path.Combine(EngineRoot, "artifacts", "temp", "steam_layout", system);
        Directory.CreateDirectory(output);
        var source = Path.Combine(Here(), "steam_layout.cpp");
        var include = Path.Combine(SteamSdk.Folder!, "public");
        string printed;
        if (OperatingSystem.IsWindows())
        {
            var vswhere = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft Visual Studio", "Installer", "vswhere.exe");
            Assert.True(File.Exists(vswhere), "no Visual Studio installer (vswhere.exe): MSVC is needed to check the Steam layout on Windows");
            var vs = Run(vswhere, "-latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath", output).Trim();
            Assert.True(vs.Length > 0, "no MSVC (C++ x64 tools) installed: needed to check the Steam layout on Windows");
            var vcvars = Path.Combine(vs, "VC", "Auxiliary", "Build", "vcvarsall.bat");
            var exe = Path.Combine(output, "steam_layout.exe");
            Run("cmd.exe", $"/c \"\"{vcvars}\" x64 >nul && cl /nologo /EHsc /I \"{include}\" /Fe\"{exe}\" /Fo\"{output}\\\\\" \"{source}\"\"", output);
            printed = Run(exe, "", output);
        }
        else
        {
            var exe = Path.Combine(output, "steam_layout");
            Run("clang++", $"-std=c++17 -I \"{include}\" -o \"{exe}\" \"{source}\"", output);
            printed = Run(exe, "", output);
        }

        var compiled = ParseLines(printed);
        AssertMatches(SteamLayout.Current, compiled, "the compiler's output");
        Assert.Equal(ParseLines(File.ReadAllText(Path.Combine(Here(), $"steam_layout.{system}.txt"))), compiled);
    }

    private static string Run(string file, string args, string folder)
    {
        var info = new ProcessStartInfo(file, args)
        {
            WorkingDirectory = folder,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        using var p = Process.Start(info)!;
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEnd();
        p.WaitForExit();
        Assert.True(p.ExitCode == 0, $"{file} {args}: exit {p.ExitCode}\n{stdout.Result}\n{stderr}");
        return stdout.Result;
    }

    // ReadStatus finds every field where each system's compiler put it.
    [Theory]
    [InlineData("windows")]
    [InlineData("macos")]
    public unsafe void ReadStatus_ReadsEachSystemsLayout(string system)
    {
        var l = system == "windows" ? SteamLayout.Windows : SteamLayout.MacOS;
        var buffer = new byte[l.StatusChangedSize];
        fixed (byte* p = buffer)
        {
            var info = p + l.StatusChangedInfo;
            *(uint*)(p + l.StatusChangedConn) = 77;
            *(int*)(info + l.InfoIdentityRemote + l.IdentityType) = 16;
            *(ulong*)(info + l.InfoIdentityRemote + l.IdentitySteamId) = FakeSteam.IdB;
            *(uint*)(info + l.InfoListenSocket) = 5;
            *(int*)(info + l.InfoState) = (int)SteamConnState.ClosedByPeer;
            *(int*)(info + l.InfoEndReason) = 1002;
            "Host left"u8.CopyTo(new Span<byte>(info + l.InfoEndDebug, 128));
            *(int*)(info + l.InfoFlags) = SteamCodes.FlagRelayed;
            *(int*)(p + l.StatusChangedOldState) = (int)SteamConnState.Connected;

            var s = SteamApi.ReadStatus(p, l);
            Assert.Equal(77u, s.Conn);
            Assert.Equal(FakeSteam.IdB, s.RemoteSteamId);
            Assert.Equal(5u, s.ListenSocket);
            Assert.Equal(SteamConnState.ClosedByPeer, s.State);
            Assert.Equal(SteamConnState.Connected, s.OldState);
            Assert.Equal(1002, s.EndReason);
            Assert.Equal(SteamCodes.FlagRelayed, s.Flags);
            Assert.Equal("Host left", SteamTransport.EndDebugText(s));
            Assert.Equal(NetDisconnectReason.ServerDisconnect, SteamTransport.ReasonFor(s, true));
        }
    }
}

// One at a time with SteamLibraryExportsTests: both load a library into SteamNative's one place.
[Collection("SteamNative")]
public class SteamStartTests
{
    // No library beside the program: Steam off, its reason, and nothing of Steam's touched.
    [Fact]
    public void MissingLibrary_LeavesSteamOff_WithItsReason()
    {
        var missing = Path.Combine(Path.GetTempPath(), "noz-no-steam", "steam_api64.dll");
        Assert.False(SteamApi.Start(new SteamStartOptions { LibraryPath = missing, AlwaysRelay = true }));
        Assert.False(SteamApi.IsOn);
        Assert.Equal(SteamOffKind.NoLibrary, SteamApi.OffKind);
        Assert.Contains(missing, SteamApi.OffReason);
        Assert.Null(SteamApi.Listen(3));
        Assert.Null(SteamApi.Connect(FakeSteam.IdA));
        SteamApi.RunCallbacks();        // nothing to run, nothing breaks
    }

    // A file that isn't Valve's library (here: our own engine's): off, as incompatible.
    [Fact]
    public void NotSteamsLibrary_LeavesSteamOff_AsIncompatible()
    {
        var notSteam = typeof(NetAddress).Assembly.Location;
        Assert.False(SteamApi.Start(new SteamStartOptions { LibraryPath = notSteam }));
        Assert.False(SteamApi.IsOn);
        Assert.Equal(SteamOffKind.Incompatible, SteamApi.OffKind);
    }

    [Theory]
    [InlineData(1, SteamOffKind.InitFailed, "couldn't start for this game")]
    [InlineData(2, SteamOffKind.NoSteamClient, "isn't running")]
    [InlineData(3, SteamOffKind.VersionMismatch, "update Steam")]
    [InlineData(7, SteamOffKind.InitFailed, "couldn't start for this game")]
    public void InitResults_EachHaveTheirReason(int result, SteamOffKind kind, string words)
    {
        Assert.Equal(kind, SteamApi.InitResultKind(result));
        var text = SteamApi.InitResultText(result, "No appID found");
        Assert.Contains(words, text);
        Assert.Contains("No appID found", text);
        Assert.Contains("Steam gave no reason", SteamApi.InitResultText(result, ""));
    }
}

public class SteamAddressTests
{
    [Theory]
    [InlineData("steam:76561197960287930", 76561197960287930UL, 0)]
    [InlineData("  steam:76561197960287930  ", 76561197960287930UL, 0)]
    [InlineData("STEAM:76561197960287930", 76561197960287930UL, 0)]
    [InlineData("steam:76561197960287930:3", 76561197960287930UL, 3)]
    public void Parses_ASteamNumber(string text, ulong id, int port)
    {
        Assert.True(NetAddress.TryParse(text, 27960, out var a));
        Assert.Equal(NetAddressKind.Steam, a.Kind);
        Assert.Equal(id, a.SteamId);
        Assert.Equal(port, a.Port);     // Steam's virtual port, never the UDP default
        Assert.Equal(NetAddress.Steam(id, (ushort)port), a);
    }

    [Theory]
    [InlineData("steam:")]
    [InlineData("steam:abc")]
    [InlineData("steam:-76561197960287930")]
    [InlineData("steam:7656119796028793")]          // 16 digits: an account number of another universe/type
    [InlineData("steam:12345")]
    [InlineData("steam:76561197960287930:")]
    [InlineData("steam:76561197960287930:99999")]
    [InlineData("steam:76561197960287930x")]
    [InlineData("steam:103582791429521408")]        // a group's SteamID (account type 7), not a player's
    [InlineData("steam:76561197960265728")]         // account number 0
    public void Refuses_WhatIsNotAPlayersSteamNumber(string text)
    {
        Assert.False(NetAddress.TryParse(text, 27960, out _));
    }

    [Fact]
    public void OtherAddresses_ParseAsBefore()
    {
        Assert.True(NetAddress.TryParse("127.0.0.1", 27960, out var a));
        Assert.Equal(NetAddress.LoopbackIPv4(27960), a);
        Assert.True(NetAddress.TryParse("loopback:2", 27960, out a));
        Assert.Equal(NetAddress.Loopback(2), a);
        Assert.True(NetAddress.TryParse("[::1]:5", 27960, out a));
        Assert.Equal(NetAddress.LoopbackIPv6(5), a);
    }

    [Fact]
    public void ToString_ReadsBackTheSameAddress()
    {
        var a = NetAddress.Steam(76561197960287930UL, 2);
        Assert.Equal("steam:76561197960287930:2", a.ToString());
        Assert.True(NetAddress.TryParse(a.ToString(), 27960, out var b));
        Assert.Equal(a, b);
    }
}

public class SteamLibraryFileTests
{
    // A clone without Git LFS: the library is a pointer file, and the reason says what to do.
    [Fact]
    public void GitLfsPointer_IsNamedAsSuch()
    {
        var dir = Path.Combine(Path.GetTempPath(), "noz-steam-lfs-" + Environment.ProcessId);
        Directory.CreateDirectory(dir);
        var pointer = Path.Combine(dir, "steam_api64.dll");
        File.WriteAllText(pointer, "version https://git-lfs.github.com/spec/v1\noid sha256:0000\nsize 319128\n");
        try
        {
            Assert.True(SteamApi.IsGitLfsPointer(pointer));
            Assert.False(SteamApi.IsGitLfsPointer(typeof(NetAddress).Assembly.Location));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}

[Collection("SteamNative")]
public class SteamLibraryExportsTests
{
    // Valve's library for this system, as external/ has it, exports every function and versioned
    // interface accessor the binding resolves (SteamNative.Load). Loaded and let go: Steam is
    // never started.
    [SteamSdkFact]
    public void ValvesLibrary_HasEveryFunctionTheBindingCalls()
    {
        var bin = Path.Combine(SteamSdk.Folder!, "redistributable_bin");
        var path = OperatingSystem.IsMacOS() ? Path.Combine(bin, "osx", "libsteam_api.dylib") : Path.Combine(bin, "win64", "steam_api64.dll");
        Assert.False(SteamApi.IsGitLfsPointer(path), $"{path} is a Git LFS pointer: git lfs pull");
        Assert.True(SteamApi.CheckLibrary(path, out var error), error);
    }
}
