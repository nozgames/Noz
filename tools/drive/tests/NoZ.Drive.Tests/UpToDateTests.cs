//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Diagnostics;
using System.Text.Json.Nodes;
using Xunit;

namespace NoZ.Drive.Tests;

// A checkout of two small projects, a program and the library it references in a folder of its own like a submodule's,
// built once with the real dotnet. No packages, so nothing is fetched.
public sealed class SmallCheckout : IDisposable
{
    public static readonly string[] Debug = ["-c", "Debug"];
    public string Root { get; } = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "drive-build-" + Guid.NewGuid().ToString("N")[..8])).FullName;
    public string App => Path.Combine(Root, "src", "app", "App.csproj");

    public SmallCheckout()
    {
        Write("Small.slnx", """<Solution><Project Path="src/app/App.csproj" /><Project Path="src/engine/lib/Lib.csproj" /></Solution>""");
        Write("Directory.Build.props", """
            <Project>
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <BaseOutputPath>$(MSBuildThisFileDirectory)artifacts/$(MSBuildProjectName)/bin/</BaseOutputPath>
                <BaseIntermediateOutputPath>$(MSBuildThisFileDirectory)artifacts/$(MSBuildProjectName)/obj/</BaseIntermediateOutputPath>
                <UseAppHost>false</UseAppHost>
                <GenerateAssemblyInfo>false</GenerateAssemblyInfo>
              </PropertyGroup>
            </Project>
            """);
        Write("global.json", "{}");
        Write("nuget.config", "<configuration><packageSources><clear /></packageSources></configuration>");
        Write("src/app/App.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><OutputType>Exe</OutputType><DefineConstants>$(DefineConstants);$(SMALL_WORD)</DefineConstants></PropertyGroup>
              <ItemGroup>
                <ProjectReference Include="../engine/lib/Lib.csproj" />
                <EmbeddedResource Include="../../data/**/*.txt" LogicalName="%(Filename)" />
                <None Include="copied.json" CopyToOutputDirectory="PreserveNewest" />
              </ItemGroup>
              <Import Project="more.targets" Condition="Exists('more.targets')" />
            </Project>
            """);
        Write("src/app/Program.cs", """
            var a = typeof(Program).Assembly;
            var names = a.GetManifestResourceNames(); System.Array.Sort(names, System.StringComparer.Ordinal);
            var said = Lib.Word.Said;
            foreach (var n in names) said += " " + n + "=" + new System.IO.StreamReader(a.GetManifestResourceStream(n)!).ReadToEnd();
            System.Console.Write(said);
            """);
        Write("src/app/copied.json", "{}");
        Write("src/app/notes.md", "not in the build");
        Write("src/engine/lib/Lib.csproj", """<Project Sdk="Microsoft.NET.Sdk" />""");
        Write("src/engine/lib/Word.cs", """namespace Lib; public static class Word { public const int Never = 0; public static string Said => "one"; }""");
        Write("data/a.txt", "a");
        Write("assets/rock.mesh", "a mesh");
        // The last write before the build is of its own tick of the clock.
        Thread.Sleep(50);
    }

    public string At(string path) => Path.Combine(Root, path.Replace('/', Path.DirectorySeparatorChar));

    public void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(At(path))!);
        File.WriteAllText(At(path), text);
    }

    // A change that keeps the size and puts the time back.
    public void WriteUnseen(string path, string from, string to)
    {
        var time = File.GetLastWriteTimeUtc(At(path));
        var text = File.ReadAllText(At(path));
        Assert.Contains(from, text);
        Assert.Equal(from.Length, to.Length);
        File.WriteAllText(At(path), text.Replace(from, to));
        File.SetLastWriteTimeUtc(At(path), time);
    }

    public Task<Built> Build(bool force = false, string[]? args = null, CancellationToken ct = default) =>
        UpToDate.BuildAsync(Root, App, args ?? Debug, force, Path.Combine(Root, "artifacts", $"log-{Guid.NewGuid():N}.txt"), TimeSpan.FromMinutes(10), ct);

    public async Task<Built> MustBuild(bool force = false)
    {
        var b = await Build(force);
        Assert.True(b is { Code: 0, UpToDate: false }, $"{b}\n{(b.Log == null ? "" : File.ReadAllText(b.Log))}");
        Assert.Null(Why());
        return b;
    }

    public string? Why(string[]? args = null) => UpToDate.Why(Root, App, args ?? Debug);

    public string Run()
    {
        using var p = Process.Start(new ProcessStartInfo(Driver.DotnetExe(), [At("artifacts/App/bin/Debug/net11.0/App.dll")]) { RedirectStandardOutput = true, UseShellExecute = false })!;
        var said = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return said;
    }

    public void Dispose()
    {
        try
        {
            // git's objects are read only, and Windows deletes no such file.
            foreach (var f in new DirectoryInfo(Root).EnumerateFiles("*", SearchOption.AllDirectories)) if (f.IsReadOnly) f.IsReadOnly = false;
            Directory.Delete(Root, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

// What makes a build necessary, and what doesn't: one build, then each change is made, asked about and taken back.
public sealed class UpToDateTests(UpToDateTests.Once once) : IClassFixture<UpToDateTests.Once>
{
    public sealed class Once : IAsyncLifetime
    {
        public readonly SmallCheckout Small = new();
        public Task InitializeAsync() => Small.MustBuild();
        public Task DisposeAsync() { Small.Dispose(); return Task.CompletedTask; }
    }

    SmallCheckout Small => once.Small;

    // Does it, asks, and takes it back, with every time as it was; then nothing is to be built again.
    string? Asked(Action change, Action back)
    {
        Assert.Null(Small.Why());
        change();
        var why = Small.Why();
        back();
        Assert.Null(Small.Why());
        return why;
    }

    string? AskedOf(string path, Action change)
    {
        var at = Small.At(path);
        var there = File.Exists(at);
        var (text, time) = there ? (File.ReadAllBytes(at), File.GetLastWriteTimeUtc(at)) : ([], default);
        return Asked(change, () =>
        {
            File.Delete(at);
            if (!there) return;
            File.WriteAllBytes(at, text);
            File.SetLastWriteTimeUtc(at, time);
        });
    }

    [Theory]
    [InlineData("src/app/Program.cs")]
    [InlineData("src/engine/lib/Word.cs")]
    [InlineData("src/app/App.csproj")]
    [InlineData("src/engine/lib/Lib.csproj")]
    [InlineData("Directory.Build.props")]
    [InlineData("global.json")]
    [InlineData("nuget.config")]
    [InlineData("data/a.txt")]              // embedded
    [InlineData("src/app/copied.json")]     // copied to the output
    public void AChangedInputBuilds(string path)
    {
        Assert.Contains(path.Split('/')[^1], AskedOf(path, () => File.AppendAllText(Small.At(path), " ")));
        Assert.Contains(path.Split('/')[^1], AskedOf(path, () => File.SetLastWriteTimeUtc(Small.At(path), DateTime.UtcNow)));
        Assert.Contains(path.Split('/')[^1], AskedOf(path, () => File.Delete(Small.At(path))));
    }

    [Theory]
    [InlineData("src/app/New.cs")]
    [InlineData("src/engine/lib/deep/New.cs")]
    [InlineData("data/deep/b.txt")]
    [InlineData("src/app/more.targets")]            // a condition looks for it
    [InlineData("src/app/App.csproj.user")]
    [InlineData("src/Directory.Build.props")]
    [InlineData("src/Directory.Build.targets")]
    [InlineData("Directory.Packages.props")]
    [InlineData("Directory.Build.rsp")]
    [InlineData("src/engine/.editorconfig")]
    public void AnAddedInputBuilds(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Small.At(path))!);
        // Also one with an old time.
        Assert.Contains(path.Split('/')[^1], AskedOf(path, () => { Small.Write(path, " "); File.SetLastWriteTimeUtc(Small.At(path), new(2020, 1, 1)); }));
    }

    [Theory]
    [InlineData("assets/rock.mesh")]
    [InlineData("assets/new.mesh")]
    [InlineData("src/app/notes.md")]
    [InlineData("src/app/new.md")]
    [InlineData("data/a.png")]
    [InlineData("src/app/obj/New.cs")]
    [InlineData("src/app/bin/New.cs")]
    [InlineData("artifacts/App/obj/New.cs")]
    [InlineData("artifacts/App/bin/Debug/net11.0/run.log")]
    public void WhatIsNotInTheBuildDoesNot(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Small.At(path))!);
        Assert.Null(AskedOf(path, () => Small.Write(path, "something else")));
    }

    [Fact]
    public void ARenamedInputBuilds()
    {
        string from = Small.At("src/app/Program.cs"), to = Small.At("src/app/Main.cs");
        Assert.Contains("changed", Asked(() => File.Move(from, to), () => File.Move(to, from)));
    }

    // The same size, the same time, other text: as a copy that keeps the time leaves it.
    [Theory]
    [InlineData("src/engine/lib/Word.cs", "one", "two")]
    [InlineData("data/a.txt", "a", "b")]
    public void AChangeThatTheTimeHidesBuilds(string path, string from, string to) =>
        Assert.Contains(Path.GetFileName(path), AskedOf(path, () => Small.WriteUnseen(path, from, to)));

    [Fact]
    public void AnotherConfigurationIsAnotherBuild() => Assert.Equal("no build of it on record", Small.Why(["-c", "Release"]));

    [Fact]
    public void AVariableThatAProjectReadsBuilds() =>
        Assert.Contains("SMALL_WORD", Asked(() => Environment.SetEnvironmentVariable("SMALL_WORD", "X"), () => Environment.SetEnvironmentVariable("SMALL_WORD", null)));

    [Theory]
    [InlineData("artifacts/App/bin/Debug/net11.0/App.dll")]
    [InlineData("artifacts/App/bin/Debug/net11.0/Lib.dll")]
    [InlineData("artifacts/App/bin/Debug/net11.0/App.runtimeconfig.json")]
    [InlineData("artifacts/App/bin/Debug/net11.0/copied.json")]
    [InlineData("artifacts/Lib/bin/Debug/net11.0/Lib.dll")]
    [InlineData("artifacts/App/obj/project.assets.json")]
    public void AMissingOrForeignOutputBuilds(string path)
    {
        Assert.Contains(Path.GetFileName(path), AskedOf(path, () => File.Delete(Small.At(path))));
        Assert.Contains(Path.GetFileName(path), AskedOf(path, () => File.SetLastWriteTimeUtc(Small.At(path), DateTime.UtcNow.AddMinutes(-5))));
    }

    // The SDK is what the build itself said it was: another one installed beside it, or its own files changed.
    [Fact]
    public void AnotherSdkBuilds()
    {
        var file = UpToDate.StampOf(Small.Root, Small.App, SmallCheckout.Debug);
        var was = File.ReadAllText(file);
        var stamp = JsonNode.Parse(was)!;
        var inputs = stamp["Inputs"]!.AsObject();
        var library = inputs.Select(i => i.Key).Single(k => Path.GetFileName(k) == "Microsoft.Build.dll");
        var installed = Path.GetDirectoryName(Path.GetDirectoryName(library))!;
        Assert.Contains(installed, inputs.Select(i => i.Key));
        foreach (var (key, part) in new[] { (library, "Size"), (installed, "Mark") })
        {
            var other = JsonNode.Parse(was)!;
            other["Inputs"]![key]![part] = part == "Size" ? 1 : "x";
            Assert.Contains("changed", Asked(() => File.WriteAllText(file, other.ToJsonString()), () => File.WriteAllText(file, was)));
        }
    }

    [Fact]
    public void AStampOfAnotherCheckoutIsNone()
    {
        var there = Directory.CreateDirectory(Small.Root + "-b").FullName;
        try
        {
            var stamp = UpToDate.StampOf(there, Path.Combine(there, "src", "app", "App.csproj"), SmallCheckout.Debug);
            Directory.CreateDirectory(Path.GetDirectoryName(stamp)!);
            File.Copy(UpToDate.StampOf(Small.Root, Small.App, SmallCheckout.Debug), stamp);
            Assert.Equal("no build of it on record", UpToDate.Why(there, "src/app/App.csproj", SmallCheckout.Debug));
        }
        finally { Directory.Delete(there, true); }
    }
}

// That what runs next is of today's files, also where MSBuild by itself, which goes by the time, would not see it.
public sealed class UpToDateRunTests : IDisposable
{
    readonly SmallCheckout _small = new();
    public void Dispose() => _small.Dispose();

    [Fact]
    public async Task TheNextRunHasTheChange()
    {
        await _small.MustBuild();
        Assert.Equal("one a=a", _small.Run());
        Assert.True((await _small.Build()).UpToDate);

        _small.Write("src/engine/lib/Word.cs", File.ReadAllText(_small.At("src/engine/lib/Word.cs")).Replace("one", "three"));
        Assert.Contains("Word.cs", (await _small.MustBuild()).Why);
        Assert.Equal("three a=a", _small.Run());

        // Hidden by its time.
        _small.WriteUnseen("src/engine/lib/Word.cs", "three", "seven");
        await _small.MustBuild();
        Assert.Equal("seven a=a", _small.Run());

        // An embedded file with an old time comes, and the other goes.
        _small.Write("data/b.txt", "b");
        File.SetLastWriteTimeUtc(_small.At("data/b.txt"), new(2020, 1, 1));
        await _small.MustBuild();
        Assert.Equal("seven a=a b=b", _small.Run());
        File.Delete(_small.At("data/a.txt"));
        await _small.MustBuild();
        Assert.Equal("seven b=b", _small.Run());

        // Asked for: runs, and leaves the next one out.
        Assert.Equal("asked for", (await _small.MustBuild(force: true)).Why);
    }

    [Fact]
    public async Task AnotherBranchIsBuilt()
    {
        void Git(params string[] args)
        {
            using var p = Process.Start(new ProcessStartInfo("git", ["-C", _small.Root, "-c", "user.name=t", "-c", "user.email=t@t", "-c", "commit.gpgsign=false", "-c", "core.hooksPath=none", .. args]) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false })!;
            p.StandardOutput.ReadToEndAsync();
            p.StandardError.ReadToEndAsync();
            p.WaitForExit();
            Assert.Equal(0, p.ExitCode);
        }
        _small.Write(".gitignore", "artifacts/\n");
        Git("init", "-q", "-b", "first");
        Git("add", "-A");
        Git("commit", "-q", "-m", "one");
        Git("checkout", "-q", "-b", "second");
        _small.Write("src/engine/lib/Word.cs", File.ReadAllText(_small.At("src/engine/lib/Word.cs")).Replace("one", "two"));
        Git("commit", "-q", "-a", "-m", "two");
        Thread.Sleep(50);
        await _small.MustBuild();
        Assert.Equal("two a=a", _small.Run());
        Git("checkout", "-q", "first");
        Assert.NotNull(_small.Why());
        await _small.MustBuild();
        Assert.Equal("one a=a", _small.Run());
    }

    [Fact]
    public async Task ABuildThatFailedOrWasCutOffDoesNotCount()
    {
        await _small.MustBuild();
        var good = File.ReadAllBytes(_small.At("src/app/Program.cs"));
        _small.Write("src/app/Program.cs", "no code");
        Assert.True((await _small.Build()).Code > 0);
        Assert.NotNull(_small.Why());
        File.WriteAllBytes(_small.At("src/app/Program.cs"), good);
        Thread.Sleep(50);
        Assert.NotNull(_small.Why());
        await _small.MustBuild();

        // Ended while it ran.
        File.AppendAllText(_small.At("src/app/Program.cs"), "\n");
        using (var stop = new CancellationTokenSource(TimeSpan.FromMilliseconds(700)))
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _small.Build(ct: stop.Token));
        Assert.NotNull(_small.Why());
        Assert.Contains("cut off", (await _small.MustBuild()).Why);
        Assert.Equal("one a=a", _small.Run());
    }

    // Changed after the build began: it may have read either.
    [Fact]
    public async Task AChangeWhileItRunsIsBuiltNext()
    {
        var running = _small.Build();
        var stamp = UpToDate.StampOf(_small.Root, _small.App, SmallCheckout.Debug);
        while (!File.Exists(stamp)) await Task.Delay(5);
        await Task.Delay(300);
        _small.Write("src/engine/lib/Word.cs", File.ReadAllText(_small.At("src/engine/lib/Word.cs")).Replace("one", "two"));
        Assert.Equal(0, (await running).Code);
        Assert.Contains("Word.cs changed while", _small.Why());
        await _small.MustBuild();
        Assert.Equal("two a=a", _small.Run());

        // The same with its time put back, so that only the text tells.
        _small.Write("src/app/Program.cs", File.ReadAllText(_small.At("src/app/Program.cs")) + "\n");
        running = _small.Build();
        while (!File.ReadAllText(stamp).Contains("did not succeed", StringComparison.Ordinal)) await Task.Delay(5);
        await Task.Delay(300);
        _small.WriteUnseen("src/engine/lib/Word.cs", "two", "six");
        Assert.Equal(0, (await running).Code);
        Assert.Contains("Word.cs changed while", _small.Why());
        await _small.MustBuild();
        Assert.Equal("six a=a", _small.Run());
    }

    // Two calls at once: one builds, the other waits and finds it done.
    [Fact]
    public async Task TwoAtOnceBuildOnce()
    {
        var both = await Task.WhenAll(_small.Build(), _small.Build());
        Assert.All(both, b => Assert.Equal(0, b.Code));
        Assert.Single(both, b => b.UpToDate);
        Assert.Equal("one a=a", _small.Run());
    }

    // A target that runs a program and doesn't say what it reads: never left out, and the reason is said.
    [Fact]
    public async Task WhatCannotBeToldIsBuiltAlways()
    {
        _small.Write("src/app/more.targets", """<Project><Target Name="Odd" AfterTargets="Build"><Exec Command="echo hello" StandardOutputImportance="low" /></Target></Project>""");
        Thread.Sleep(50);
        for (var i = 0; i < 2; i++) Assert.True(await _small.Build() is { Code: 0, UpToDate: false });
        Assert.Contains("target Odd of more.targets runs Exec", _small.Why());
        // With Inputs it is known; so is every file in the folder of a project with targets of its own.
        _small.Write("src/app/more.targets", """<Project><Target Name="Odd" AfterTargets="Build" Inputs="../../assets/rock.mesh" Outputs="none"><Exec Command="echo hello" StandardOutputImportance="low" /></Target></Project>""");
        Thread.Sleep(50);
        await _small.MustBuild();
        _small.Write("assets/rock.mesh", "another mesh");
        Assert.Contains("rock.mesh", _small.Why());
        await _small.MustBuild();
        _small.Write("src/app/notes.md", "other words");
        Assert.Contains("notes.md", _small.Why());
    }
}
