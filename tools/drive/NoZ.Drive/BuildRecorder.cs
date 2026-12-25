//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Collections;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Microsoft.Build.Framework;

namespace NoZ.Drive;

// What a build reads and writes, for UpToDate.cs. Paths are whole ones.
public sealed class BuildPlan
{
    // A project: Folder is walked for files that could be one of its inputs (All: every file in it, for a project with
    // targets of its own, which may read anything there), Cache is the file whose absence makes MSBuild compile it again.
    public sealed record Project(string File, string Folder, bool All, string Cache);
    // A wildcard: files below Root whose path from there matches Pattern (a regex).
    public sealed record Glob(string Root, string Pattern, int Owner);

    public List<Project> Projects { get; set; } = [];
    public List<Glob> Globs { get; set; } = [];
    // A file, or one that is not there and would count if it were; with the projects it belongs to (none: all).
    public Dictionary<string, List<int>> Files { get; set; } = new(PathComparer);
    public SortedSet<string> Listings { get; set; } = new(PathComparer);     // folders of the SDK: what is installed
    public SortedSet<string> Variables { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public SortedSet<string> OutputFolders { get; set; } = new(PathComparer);
    public SortedSet<string> Outputs { get; set; } = new(PathComparer);
    // Also made by it, but a run may write to it: only that it is there counts.
    public SortedSet<string> Kept { get; set; } = new(PathComparer);
    // Why it can never be known whether this build is up to date. Null: it can.
    public string? CantTell { get; set; }

    public static readonly StringComparer PathComparer = OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;

    // Read by the SDK or the compiler where they stand, though no item names them.
    static readonly string[] Unnamed = [@".*\.cs", @".*\.resx", @".*\.config", @"runtimeconfig\.template\.json", @"packages\.lock\.json", @"\.editorconfig", @".*\.globalconfig", @".*\.ruleset"];
    public static readonly string UnnamedPattern = string.Join('|', Unnamed);

    public static bool Under(string path, string folder) =>
        path.Length > folder.Length && (path[folder.Length] is '\\' or '/' || folder.EndsWith(Path.DirectorySeparatorChar)) && path.StartsWith(folder, OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);
}

// A logger that MSBuild loads out of this library (-logger:): writes the build's BuildPlan to the file it is given. It
// asks MSBuild itself, not the project files alone: every project evaluated, its items and properties, every file
// imported. The project files' own text adds what an evaluation doesn't tell: the wildcards that matched nothing yet,
// the files a condition looks for, the targets that run a program. Only this class needs Microsoft.Build.Framework, which is
// there inside a build and nowhere else: the driver itself must not touch it, its name aside.
public sealed class BuildRecorder : ILogger
{
    public LoggerVerbosity Verbosity { get; set; } = LoggerVerbosity.Quiet;
    public string? Parameters { get; set; }

    readonly record struct Item(string Type, string Include, bool Copied, string Hint);

    sealed class Evaluation
    {
        public string Project = "";
        public readonly Dictionary<string, string> Properties = new(StringComparer.OrdinalIgnoreCase);
        public List<Item> Items = [];
        public HashSet<string> Imports = new(BuildPlan.PathComparer);
    }

    readonly Dictionary<int, Evaluation> _evaluations = [];
    readonly Dictionary<(int, int, int), (string File, string Name)> _targets = [];
    readonly HashSet<(string File, string Target, string Task)> _ran = [];
    string? _failed;

    public void Initialize(IEventSource source)
    {
        if (source is IEventSource4 all) all.IncludeEvaluationPropertiesAndItems();
        source.StatusEventRaised += (_, e) => Safely(() =>
        {
            if (e is not ProjectEvaluationFinishedEventArgs f) return;
            var v = Of(f);
            v.Project = f.ProjectFile ?? "";
            // Of a project built in this process it is the project itself, whose targets already run and change the lists. What one of
            // them took out by now is still known: from the restore's evaluation of it, and by the project files' text (AddText).
            foreach (var p in Whole(() => (f.Properties ?? Array.Empty<object>()).Cast<object>().ToList()))
            {
                var (name, value) = Pair(p, "Name", "EvaluatedValue");
                v.Properties[name] = value?.ToString() ?? "";
            }
            v.Items.AddRange(Whole(() =>
            {
                var items = new List<Item>();
                foreach (var i in f.Items ?? Array.Empty<object>())
                {
                    var (type, of) = Pair(i, "ItemType", "");
                    AddItem(items, type, of);
                }
                return items;
            }));
        });
        source.MessageRaised += (_, e) => Safely(() =>
        {
            if (e is ProjectImportedEventArgs { ImportedProjectFile.Length: > 0 } i) Of(i).Imports.Add(Path.GetFullPath(i.ImportedProjectFile));
        });
        source.TargetStarted += (_, e) => Safely(() => _targets[Key(e)] = (e.TargetFile, e.TargetName));
        source.TaskStarted += (_, e) => Safely(() =>
        {
            if (_targets.TryGetValue(Key(e), out var t)) _ran.Add((Path.GetFullPath(t.File), t.Name, e.TaskName));
        });
    }

    static bool Copies(string? word) => !string.IsNullOrEmpty(word) && !word.Equals("Never", StringComparison.OrdinalIgnoreCase);

    static (int, int, int) Key(BuildEventArgs e) => e.BuildEventContext is { } c ? (c.NodeId, c.ProjectContextId, c.TargetId) : default;

    // MSBuild's other processes send pairs; the one the logger is in gives its own objects, whose types only it has, and
    // items one by one or a list a type.
    static (string, object?) Pair(object? o, string name, string value)
    {
        if (o is DictionaryEntry { Key: string key } d) return (key, d.Value);
        if (o is KeyValuePair<string, string> p) return (p.Key, p.Value);
        if (Of(o, "Key") is string k) return (k, Of(o, "Value"));
        if (Of(o, name) is string own) return (own, value.Length > 0 ? Of(o, value) : o);
        throw new NotSupportedException($"{o?.GetType()} can't be read");
    }

    static object? Of(object? o, string property) => o?.GetType().GetProperty(property)?.GetValue(o);

    // Read again when it changed meanwhile.
    static T Whole<T>(Func<T> read)
    {
        for (var tries = 0; ; tries++)
        {
            try { return read(); }
            catch (InvalidOperationException) when (tries < 200) { Thread.Sleep(1); }
        }
    }

    static void AddItem(List<Item> items, string type, object? o)
    {
        if (o is ITaskItem item) Add(item.ItemSpec, item.GetMetadata);
        else if (Of(o, "EvaluatedInclude") is string include && o!.GetType().GetMethod("GetMetadataValue", [typeof(string)]) is { } said) Add(include, name => said.Invoke(o, [name]) as string);
        else if (o is IEnumerable list and not string) foreach (var one in list) AddItem(items, type, one);
        else throw new NotSupportedException($"an item of {type}, {o?.GetType()}, can't be read");

        void Add(string include, Func<string, string?> of) =>
            items.Add(new(type, include, Copies(of("CopyToOutputDirectory")) || Copies(of("CopyToPublishDirectory")), of("HintPath") ?? ""));
    }

    Evaluation Of(BuildEventArgs e)
    {
        var id = e.BuildEventContext?.EvaluationId ?? -1;
        return _evaluations.TryGetValue(id, out var v) ? v : _evaluations[id] = new Evaluation();
    }

    // A logger that throws ends the build.
    void Safely(Action what)
    {
        try { what(); }
        catch (Exception e) { _failed ??= $"{e.GetType().Name}: {e.Message}"; }
    }

    public void Shutdown() => Safely(() =>
    {
        BuildPlan plan;
        try { plan = Plan(); }
        catch (Exception e) { plan = new BuildPlan { CantTell = $"{e.GetType().Name}: {e.Message}" }; }
        plan.CantTell ??= _failed;
        File.WriteAllText(Parameters!, JsonSerializer.Serialize(plan));
    });

    // ---- from what was heard to what counts ----

    // Looked for in the project's folder and every one above it.
    static readonly string[] Above = ["global.json", "Directory.Build.props", "Directory.Build.targets", "Directory.Build.rsp", "Directory.Packages.props", "Directory.Solution.props", "Directory.Solution.targets",
        "nuget.config", "NuGet.config", "NuGet.Config", ".editorconfig", ".globalconfig"];
    static readonly string[] AlwaysVariables = ["Configuration", "Platform", "RuntimeIdentifier", "TargetFramework", "OutputPath", "OutDir", "BaseOutputPath", "BaseIntermediateOutputPath", "ArtifactsPath", "DefineConstants",
        "Version", "Optimize", "CI", "ContinuousIntegrationBuild", "NUGET_PACKAGES", "DOTNET_ROOT", "DOTNET_ROLL_FORWARD", "MSBuildSDKsPath"];

    readonly BuildPlan _plan = new();
    readonly Dictionary<string, bool> _exists = new(BuildPlan.PathComparer);
    readonly Dictionary<string, XDocument?> _texts = new(BuildPlan.PathComparer);
    readonly List<string> _installed = [];     // the SDK's folder and the packages': never the checkout's own

    static string Slashes(string path) => OperatingSystem.IsWindows() ? path : path.Replace('\\', '/');
    static string Folder(string path) => Path.TrimEndingDirectorySeparator(path);

    static string? Full(string path, string from)
    {
        try { return Path.GetFullPath(Slashes(path.Trim()), from); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or IOException) { return null; }
    }

    bool Exists(string path) => _exists.TryGetValue(path, out var there) ? there : _exists[path] = File.Exists(path);
    bool Installed(string path) => _installed.Exists(f => BuildPlan.Under(path, f));
    bool IsOutput(string path) => _plan.OutputFolders.Any(f => BuildPlan.Under(path, f));

    void Add(string? path, int owner = -1)
    {
        if (path == null) return;
        if (!_plan.Files.TryGetValue(path, out var owners)) _plan.Files[path] = owners = [];
        if (owner >= 0 && !owners.Contains(owner)) owners.Add(owner);
    }

    void AddThere(string? path, int owner)
    {
        if (path != null && !IsOutput(path) && !Installed(path) && Exists(path)) Add(path, owner);
    }

    BuildPlan Plan()
    {
        var evaluations = _evaluations.Values.Where(v => v.Project.Length > 0).ToList();
        if (evaluations.Count == 0) throw new InvalidOperationException("the build told of no project");
        if (evaluations.Exists(v => v.Imports.Count == 0 && !v.Project.EndsWith(".metaproj", StringComparison.OrdinalIgnoreCase) && !IsSolution(v.Project)))
            throw new InvalidOperationException("the build told of no imported files");

        if (evaluations.Exists(v => v.Properties.Count == 0 && !v.Project.EndsWith(".metaproj", StringComparison.OrdinalIgnoreCase) && !IsSolution(v.Project)))
            throw new InvalidOperationException("the build told of no properties");

        // The SDK: what is installed beside it decides which one the next build takes.
        var sdk = Folder(AppContext.BaseDirectory);
        var dotnet = Path.GetDirectoryName(Path.GetDirectoryName(sdk));
        _installed.Add(dotnet ?? sdk);
        Add(Path.Combine(sdk, "Microsoft.Build.dll"));
        Add(Path.Combine(sdk, "MSBuild.rsp"));
        if (dotnet != null)
            foreach (var name in new[] { "sdk", "packs", "sdk-manifests" })
            {
                var folder = Path.Combine(dotnet, name);
                _plan.Listings.Add(folder);
                if (name != "sdk" && Directory.Exists(folder)) _plan.Listings.UnionWith(Directory.GetDirectories(folder));
            }
        _plan.Variables.UnionWith(AlwaysVariables);

        foreach (var v in evaluations)
        {
            var folder = Path.GetDirectoryName(Path.GetFullPath(v.Project))!;
            foreach (var name in new[] { "NuGetPackageRoot", "NuGetPackageFolders" })
                foreach (var f in v.Properties.GetValueOrDefault(name, "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    if (Full(f, folder) is { } packages && !_installed.Contains(Folder(packages))) _installed.Add(Folder(packages));
            foreach (var name in new[] { "OutDir", "OutputPath", "BaseOutputPath", "IntermediateOutputPath", "BaseIntermediateOutputPath", "MSBuildProjectExtensionsPath" })
                if (v.Properties.GetValueOrDefault(name) is { Length: > 0 } said && Full(said, folder) is { } made)
                {
                    // Not one that holds the project itself: its sources would no longer count.
                    made = Folder(made);
                    if (!BuildPlan.PathComparer.Equals(made, folder) && !BuildPlan.Under(folder, made)) _plan.OutputFolders.Add(made);
                }
        }

        foreach (var v in evaluations) AddEvaluation(v);

        foreach (var (file, target, task) in _ran.Order())
            if (_plan.CantTell == null && Own(file) && RunsUnknown(file, target, task))
                _plan.CantTell = $"target {target} of {Path.GetFileName(file)} runs {task} and names no Inputs";
        return _plan;
    }

    static bool IsSolution(string file) => file.EndsWith(".sln", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".slnf", StringComparison.OrdinalIgnoreCase);
    bool Own(string file) => !Installed(file) && !IsOutput(file);

    void AddEvaluation(Evaluation v)
    {
        var file = Path.GetFullPath(v.Project);
        var folder = Path.GetDirectoryName(file)!;
        AddAbove(folder);
        if (file.EndsWith(".metaproj", StringComparison.OrdinalIgnoreCase)) file = file[..^".metaproj".Length];
        if (IsSolution(file))
        {
            Add(file);
            foreach (var name in new[] { "before.", "after." }) Add(Path.Combine(folder, name + Path.GetFileName(file) + ".targets"));
            return;
        }

        var texts = v.Imports.Append(file).Select(f => (File: f, Own: Own(f), Text: IsOutput(f) || _installed.Count > 0 && BuildPlan.Under(f, _installed[0]) ? null : Read(f))).ToList();
        var known = v.Properties.GetValueOrDefault("UsingMicrosoftNETSdk") == "true" && !new[] { "UsingMicrosoftNETSdkWeb", "UsingMicrosoftNETSdkRazor", "UsingMicrosoftNETSdkBlazorWebAssembly", "UseWPF", "UseWindowsForms", "UseMaui" }.Any(n => v.Properties.GetValueOrDefault(n) == "true");
        var all = !known || texts.Exists(t => t.Own && t.Text?.Descendants().Any(e => e.Name.LocalName is "Target" or "UsingTask") == true);
        var cache = Full(Path.Combine(Slashes(v.Properties.GetValueOrDefault("IntermediateOutputPath", "")), Path.GetFileName(file) + ".CoreCompileInputs.cache"), folder)!;
        var owner = _plan.Projects.FindIndex(p => BuildPlan.PathComparer.Equals(p.File, file) && BuildPlan.PathComparer.Equals(p.Cache, cache));
        if (owner < 0)
        {
            owner = _plan.Projects.Count;
            _plan.Projects.Add(new(file, folder, all, cache));
        }
        Add(file, owner);
        Add(file + ".user", owner);
        foreach (var i in v.Imports) if (!BuildPlan.Under(i, _installed[0])) Add(i, owner);

        foreach (var (type, include, copied, hint) in v.Items)
        {
            if (hint.Length > 0 && Full(hint, folder) is { } reference && !Installed(reference))
            {
                AddThere(reference, owner);
                // What stands beside a library it needs is copied with it.
                if (Path.GetDirectoryName(reference) is { } beside && !IsOutput(reference)) AddGlob(new(beside, @"[^/]*\.dll", owner));
            }
            if (type == "None" && !copied) continue;
            AddThere(Full(include, folder), owner);
        }
        // A property that names a file: an icon, a manifest, a key. The environment's variables are properties too.
        foreach (var (name, value) in v.Properties)
            if (value.Length is > 2 and < 260 && value.IndexOfAny([';', '\n', '*', '|', '<']) < 0 && Regex.IsMatch(value, @"\.[A-Za-z]\w*$") && Environment.GetEnvironmentVariable(name) != value)
                AddThere(Full(value, folder), owner);

        foreach (var (from, own, text) in texts)
            if (text != null) AddText(v, folder, from, own, text, owner);

        // The commit's name goes into the program: then a commit or another branch makes another one.
        if (v.Properties.GetValueOrDefault("GenerateAssemblyInfo") == "true" && v.Properties.GetValueOrDefault("IncludeSourceRevisionInInformationalVersion") != "false") AddHead(folder);

        if (v.Properties.GetValueOrDefault("TargetPath") is { Length: > 0 } target && Full(target, folder) is { } made)
        {
            _plan.Outputs.Add(made);
            // What the packages' restore left, read by the next build and by a test run.
            if (v.Properties.GetValueOrDefault("MSBuildProjectExtensionsPath") is { Length: > 0 } restored && Full(restored, folder) is { } obj && File.Exists(Path.Combine(obj, "project.assets.json")))
                _plan.Outputs.Add(Path.Combine(obj, "project.assets.json"));
            // MSBuild's own list of what this project made; what is in obj only matters to the next build.
            var list = Path.Combine(Path.GetDirectoryName(cache)!, Path.GetFileName(file) + ".FileListAbsolute.txt");
            if (File.Exists(list))
                foreach (var line in File.ReadLines(list))
                    if (line.Length > 0 && BuildPlan.Under(line, Path.GetDirectoryName(made)!)) _plan.Outputs.Add(line);
            // It says nothing of what came from the projects referenced.
            if (Directory.Exists(Path.GetDirectoryName(made)))
                foreach (var there in Directory.EnumerateFiles(Path.GetDirectoryName(made)!, "*", SearchOption.AllDirectories))
                    (Path.GetExtension(there).ToLowerInvariant() is ".dll" or ".exe" or ".so" or ".dylib" ? _plan.Outputs : _plan.Kept).Add(there);
        }
    }

    void AddAbove(string folder)
    {
        for (var d = folder; d != null; d = Path.GetDirectoryName(d))
        {
            var first = Path.Combine(d, Above[0]);
            if (_plan.Files.ContainsKey(first)) return;
            foreach (var name in Above) Add(Path.Combine(d, name));
        }
        // The user's own package sources.
        foreach (var place in new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NuGet"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "NuGet") })
            Add(Path.Combine(place, "NuGet.Config"));
    }

    // HEAD, the list of all its moves, and what it points to.
    void AddHead(string folder)
    {
        for (var d = folder; d != null; d = Path.GetDirectoryName(d))
        {
            var git = Path.Combine(d, ".git");
            if (File.Exists(git) && File.ReadAllText(git) is var said && said.StartsWith("gitdir:", StringComparison.Ordinal)) git = Path.GetFullPath(said[7..].Trim(), d);
            if (!Directory.Exists(git)) continue;
            Add(Path.Combine(git, "HEAD"));
            Add(Path.Combine(git, "logs", "HEAD"));
            return;
        }
    }

    XDocument? Read(string file)
    {
        if (_texts.TryGetValue(file, out var text)) return text;
        try { text = XDocument.Load(file); }
        catch (Exception e) when (e is XmlException or IOException or UnauthorizedAccessException) { text = null; }
        return _texts[file] = text;
    }

    void AddGlob(BuildPlan.Glob g)
    {
        if (!_plan.Globs.Contains(g)) _plan.Globs.Add(g);
    }

    void AddText(Evaluation v, string folder, string from, bool own, XDocument text, int owner)
    {
        // Set while a target runs: no evaluation knows its value.
        var later = text.Descendants().Where(e => e.Name.LocalName == "PropertyGroup" && e.Ancestors().Any(a => a.Name.LocalName == "Target")).Elements().Select(e => e.Name.LocalName).ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var e in text.Descendants())
        {
            foreach (var (name, said) in e.Attributes().Select(a => (a.Name.LocalName, a.Value)).Append((e.Name.LocalName, e.HasElements ? "" : e.Value)))
            {
                if (own) foreach (Match m in Regex.Matches(said, @"\$\((\w+)[).]")) _plan.Variables.Add(m.Groups[1].Value);
                foreach (Match m in Regex.Matches(said, @"Exists\(\s*'([^']*)'\s*\)", RegexOptions.IgnoreCase))
                    if (Expand(m.Groups[1].Value, out var sure) is { Length: > 0 } looked && sure && Full(looked, folder) is { } place && !IsOutput(place) && !Installed(place)) Add(place, owner);
            }
            var isNone = e.Name.LocalName == "None" && !e.Attributes().Select(a => a.Name.LocalName).Concat(e.Elements().Select(c => c.Name.LocalName)).Any(n => n.StartsWith("CopyTo", StringComparison.Ordinal));
            foreach (var name in new[] { "Include", "Inputs", "Project", "SourceFiles", "AssemblyFile" })
            {
                if (e.Attribute(name)?.Value is not { Length: > 0 } said || isNone) continue;
                // MSBuild's own search for one of the files looked for above every project anyway.
                if (name == "Project" && said.Contains("FileAbove", StringComparison.Ordinal)) continue;
                var value = Expand(said, out var sure);
                if (!sure)
                {
                    if (own && (name is "Inputs" or "Project" || value.Contains('*'))) _plan.CantTell ??= $"{Path.GetFileName(from)} reads {said}";
                    continue;
                }
                foreach (var piece in value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    // A project's import is from the file it stands in, an item from the project.
                    if (piece.Contains("@(", StringComparison.Ordinal) || piece.Contains("%(", StringComparison.Ordinal)) continue;
                    if (piece.AsSpan().IndexOfAny('*', '?') >= 0) { if (GlobOf(piece, name == "Project" ? Path.GetDirectoryName(from)! : folder, owner) is { } g) AddGlob(g); }
                    else if (Full(piece, name == "Project" ? Path.GetDirectoryName(from)! : folder) is { } path && !IsOutput(path) && !Installed(path) && (name is "Inputs" or "Project" or "AssemblyFile" ? !Directory.Exists(path) : Exists(path))) Add(path, owner);
                }
            }
        }

        string Expand(string said, out bool sure)
        {
            var known = true;
            for (var round = 0; round < 4 && said.Contains("$(", StringComparison.Ordinal); round++)
                said = Regex.Replace(said, @"\$\((\w+)\)", m =>
                {
                    var name = m.Groups[1].Value;
                    if (name.Equals("MSBuildThisFileDirectory", StringComparison.OrdinalIgnoreCase)) return Path.GetDirectoryName(from) + Path.DirectorySeparatorChar;
                    if (name.Equals("MSBuildThisFile", StringComparison.OrdinalIgnoreCase)) return Path.GetFileName(from);
                    if (name.Equals("MSBuildThisFileName", StringComparison.OrdinalIgnoreCase)) return Path.GetFileNameWithoutExtension(from);
                    if (name.Equals("MSBuildThisFileFullPath", StringComparison.OrdinalIgnoreCase)) return from;
                    if (later.Contains(name)) known = false;
                    return v.Properties.GetValueOrDefault(name, "");
                });
            sure = known && !said.Contains("$(", StringComparison.Ordinal);
            return said;
        }
    }

    BuildPlan.Glob? GlobOf(string piece, string folder, int owner)
    {
        piece = piece.Replace('\\', '/');
        var cut = piece.LastIndexOf('/', piece.AsSpan().IndexOfAny('*', '?')) + 1;
        if (Full(cut == 0 ? "." : piece[..cut], folder) is not { } root || Installed(root) || IsOutput(Folder(root) + Path.DirectorySeparatorChar)) return null;
        var pattern = Regex.Escape(piece[cut..]).Replace(@"\*\*/", "(.*/)?").Replace(@"\*\*", ".*").Replace(@"\*", "[^/]*").Replace(@"\?", "[^/]");
        return new(Folder(root), pattern, owner);
    }

    // A program run by a target of the checkout's own, without Inputs: it runs in every build and may read anything.
    bool RunsUnknown(string file, string target, string task)
    {
        if (Read(file) is not { } text) return false;
        if (task != "Exec" && !_texts.Values.Any(t => t?.Descendants().Any(e => e.Name.LocalName == "UsingTask" && e.Attribute("TaskName")?.Value.Split('.')[^1] == task) == true)) return false;
        return text.Descendants().Any(e => e.Name.LocalName == "Target" && e.Attribute("Name")?.Value == target && e.Attribute("Inputs") == null);
    }
}
