//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The engine without an editor: a window that is never shown, no sound, and a frame drawn only when
//  a picture is wanted. Everything here is on the one thread that started it. Shaders and palettes
//  are built from the game's sources into <root>/.noz/art when they are older than them, by the
//  importer's own exports, so a picture needs no import and shows an edited shader or palette.
//

using NoZ.Editor;
using NoZ.Editor.Graphics3D;
using NoZ.Platform;
using NoZ.Platform.D3D12;
using NoZ.Platform.Windows;

namespace NoZ.Art;

public sealed class Host : IApplication, IDisposable
{
    private static readonly string[] Shaders = ["text", "ui", "lit3d", "lit3d_textured", "lit3d_skinned", "vfx3d", Shadows3D.BlocksShaderName, Glow3D.ShaderName, Glow3D.BlurShaderName];

    private readonly Game _game;
    private readonly Dictionary<string, (Texture Texture, string Mark)> _textures = new(StringComparer.Ordinal);
    private readonly List<(IDisposable Resource, int Frames)> _retired = [];
    private readonly HashSet<IDisposable> _held = [];
    private readonly D3D12GraphicsDriver _driver = new();
    private Action? _draw;
    private Exception? _failed;
    public Shader Vfx { get; private set; } = null!;
    public Places Places { get; }

    public Host(Game game)
    {
        _game = game;
        Places = new Places(game);
        game.Use();
        Graphics3DModule.RegisterAssetTypes();
        _made = Marks(game);
        Together.Of(Shaders.Length, i => { BuildShader(Shaders[i]); return true; });
        Graphics.PaceOccluded = false;                  // nobody sees the window: a frame need not wait for a display
        Application.Init(new ApplicationConfig
        {
            Title = "art",
            Width = 64, Height = 64, MinWidth = 64, MinHeight = 64,
            Hidden = true, Background = true,
            Gamepads = false, VSync = false, HotReload = false,
            Platform = new WindowsPlatform(),
            AudioBackend = new NullAudioDriver(),
            AssetPath = game.Work,
            Vtable = this,
            Graphics = new GraphicsConfig { Driver = _driver, Vsync = false, MaxMeshes = 1024, MaxGlobalSnapshots = 4096 },
        });
    }

    void IApplication.LoadAssets()
    {
        // The engine's own text, UI and shadows ask the registry for theirs.
        Asset.Load(AssetType.Shader, "text", libraryPath: _game.Work);
        Asset.Load(AssetType.Shader, "ui", libraryPath: _game.Work);
        Asset.Load(AssetType.Shader, Shadows3D.BlocksShaderName, libraryPath: _game.Work);
        Shapes3D.Init(Shader("lit3d"), Shader("lit3d_textured"), skinnedShader: Shader("lit3d_skinned"));
        Vfx = Shader("vfx3d");
        Glow3D.Init(Shader(Glow3D.ShaderName), Shader(Glow3D.BlurShaderName));
    }

    void IApplication.Update()
    {
        try { _draw?.Invoke(); }
        catch (Exception e) { _failed = e; }
    }

    // One frame with these draws in it; what they asked to read is there when this returns.
    // Where the engine has no room left, what only waits to be freed goes first, and once more.
    public void Frame(Action draw)
    {
        try { Once(draw); }
        catch (InvalidOperationException e) when (e.InnerException?.Message.Contains("budget exhausted", StringComparison.Ordinal) == true)
        {
            Log.Warning($"{e.Message} Freed what waited ({_retired.Count}), and drawn again.");
            Free();
            Once(draw);
        }
    }

    private void Once(Action draw)
    {
        for (var i = _retired.Count - 1; i >= 0; i--)
        {
            if (_retired[i].Frames > 0) { _retired[i] = (_retired[i].Resource, _retired[i].Frames - 1); continue; }
            _retired[i].Resource.Dispose();
            _retired.RemoveAt(i);
        }
        // What the frame before drew into is read by now: free again, and gone when nobody wants its size.
        for (var i = _targets.Count - 1; i >= 0; i--)
        {
            var (target, _, idle) = _targets[i];
            _targets[i] = (target, true, idle + 1);
            if (idle < 3) continue;
            target.Dispose();
            _targets.RemoveAt(i);
        }
        _draw = draw;
        _failed = null;
        try
        {
            using (Spent.On(Spent.Frame))
                if (!Application.RunFrame()) throw new InvalidOperationException("the engine has stopped");
            using (Spent.On(Spent.Back)) Graphics.FinishReadbacks();
        }
        finally { _draw = null; }
        if (_failed != null) throw new InvalidOperationException(_failed.Message, _failed);
    }

    public void Idle() => Application.Platform.PollEvents();

    // A mesh or a target that a frame still under way may draw: freed a few frames on.
    public void Retire(IDisposable resource)
    {
        _held.Remove(resource);
        _retired.Add((resource, 3));
    }

    // One that is some call's: retired at its end at the latest, also when it fails.
    public T Hold<T>(T resource) where T : IDisposable
    {
        _held.Add(resource);
        return resource;
    }

    public void Settle()
    {
        foreach (var resource in _held) _retired.Add((resource, 3));
        _held.Clear();
    }

    // Between frames: all that waits, now. The driver itself keeps what the device still reads.
    public void Free()
    {
        foreach (var (resource, _) in _retired) resource.Dispose();
        _retired.Clear();
        foreach (var (target, _, _) in _targets) target.Dispose();
        _targets.Clear();
    }

    public int Meshes => _driver.MeshCount;

    // A picture to draw into, this frame's alone: to make a new one for each takes longer than to draw it.
    public RenderTexture Target(int width, int height, int samples, bool depth)
    {
        var at = _targets.FindIndex(t => t.Free && t.Target.Width == width && t.Target.Height == height && t.Target.SampleCount == samples);
        var target = at >= 0 ? _targets[at].Target : RenderTexture.Create(width, height, sampleCount: samples, format: TextureFormat.RGBA8, name: "art", depth: depth);
        if (at >= 0) _targets.RemoveAt(at);
        _targets.Add((target, false, 0));
        return target;
    }

    private readonly List<(RenderTexture Target, bool Free, int Idle)> _targets = [];

    // ---- the game's shaders and palettes ----

    private readonly string _made;                      // what the shaders were made from

    // Whether they would be the same made now. Another program may have written them, an import or an editor.
    public bool IsCurrent => _made == Marks(_game);

    private static string Marks(Game game)
    {
        var all = game.ByName(ShaderDocument.Extension);
        return string.Join('\n', Shaders.Select(name => !all.TryGetValue(name, out var source) ? name
            : string.Join(' ', ShaderDocument.SourceFiles(source).Append(source + ".meta").Select(f => $"{f}|{MeshConvert.FileMark.Of(f)}"))));
    }

    private Shader Shader(string name) =>
        Asset.Load(AssetType.Shader, name, useRegistry: false, libraryPath: _game.Work) as Shader ?? throw new ArtException($"the shader `{name}` does not load");

    private void BuildShader(string name)
    {
        var source = _game.Source(name, ShaderDocument.Extension) ?? throw new ArtException($"no shader `{name}` in {string.Join(", ", _game.Sources)}");
        var output = Path.Combine(_game.Work, "shader", name);
        var document = new ShaderDocument { Path = source, Name = name };
        var stamp = output + ".source";                 // which files, and what is in them: another branch's shader may be older
        var wanted = string.Join('\n', ShaderDocument.SourceFiles(source).Append(source + ".meta").Select(f => $"{f}|{MeshConvert.FileMark.Of(f)}").Append($"{typeof(ShaderDocument).Module.ModuleVersionId}"));
        if (File.Exists(output) && File.Exists(stamp) && File.ReadAllText(stamp) == wanted) return;
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        File.Delete(stamp);
        try { document.Export(output, Meta(source)); }
        catch (InvalidOperationException e) { throw new ArtException($"the shader {_game.Short(source)}: {e.Message}"); }
        File.WriteAllText(stamp, wanted);
    }

    public static PropertySet Meta(string source) =>
        File.Exists(source + ".meta") ? PropertySet.LoadFile(source + ".meta") ?? new PropertySet() : new PropertySet();

    // What a mesh without its colours is made of: light enough to show its shading, dark enough not to burn out.
    public Texture Clay => _clay ??= Texture.Create(1, 1, [176, 176, 176, 255], name: "clay");
    private Texture? _clay;
    public Texture Leaks => _leaks ??= LeakSight.Paint();
    private Texture? _leaks;

    // A palette's texture, again when its source is newer. Its export writes a .png beside the source,
    // so it works on a copy.
    public Texture? Palette(string name)
    {
        if (name.Length == 0 || _game.Source(name, MeshPaletteDocument.Extension) is not { } source) return null;
        var mark = MeshConvert.FileMark.Of(source);
        if (_textures.TryGetValue(name, out var known) && known.Mark == mark) return known.Texture;
        var copy = Path.Combine(_game.Work, "palette", name + MeshPaletteDocument.Extension);
        var output = Path.Combine(_game.Work, "texture", name);
        Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        File.Copy(source, copy, overwrite: true);
        using (var document = new MeshPaletteDocument { Path = copy, Name = name }) document.Export(output, Meta(source));
        var texture = Asset.Load(AssetType.Texture, name, useRegistry: false, libraryPath: _game.Work) as Texture ?? throw new ArtException($"the palette `{name}` does not load");
        if (known.Texture != null) Retire(known.Texture);
        _textures[name] = (texture, mark);
        return texture;
    }

    public void Dispose()
    {
        Places.Dispose();
        Settle();
        Free();
        Glow3D.Shutdown();
        Shapes3D.Shutdown();
        Application.Shutdown();
    }
}
