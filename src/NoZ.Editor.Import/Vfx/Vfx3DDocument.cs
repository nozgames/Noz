//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A `.vfx3d` effect: the text file is the source and the document's only state (authored by
//  hand, by agents or in the editor; see docs/Vfx3D.md). The editor changes it through
//  Vfx3DTextEdit, which rewrites only the lines an edit is about, and the document re-reads it:
//  Parsed is what the text says now (as much as reads, when it has errors) for the inspector,
//  Source the last version without errors for the preview. Undo keeps the text; Save writes it
//  as it is. Export bakes the file on disk into a Vfx3D asset. The file changed by another
//  program while it is edited here is put together with the edits (MergedDocument, Vfx3DMerge).
//

using System.Numerics;
using System.Text;

namespace NoZ.Editor.Graphics3D;

public sealed class Vfx3DDocument : MergedDocument
{
    public const string Extension = ".vfx3d";

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    public string Text { get; private set; } = "";
    // Empty until the text reads without errors once (a file opened broken previews nothing).
    public Vfx3DSource Source { get; private set; } = new();
    public Vfx3DSource Parsed { get; private set; } = Vfx3DSource.Default();
    public IReadOnlyList<Vfx3DDiagnostic> Errors { get; private set; } = [];
    public int PreviewRevision { get; private set; }

    // Bumped on every change of Text (edits, undo, reload): the editor's views follow it.
    public int TextRevision { get; private set; }

    private bool _bom;

    // Puts two edits of one effect together: base, mine and theirs to the text (null: refused), what
    // clashed and why refused. NoZ.Editor.MeshTools' (Vfx3DMerge); MeshMerge.Register sets it.
    public static Func<string, string, string, (string? Text, List<string> Clashes, string Why)>? Merge { get; set; }

    public override bool CanSave => true;

    public static void RegisterDef()
    {
        DocumentDef<Vfx3DDocument>.Register(new DocumentDef
        {
            Type = Vfx3D.Type, Name = "Vfx3D", Extensions = [Extension], Folder = "vfx",
            Factory = _ => new Vfx3DDocument(),
        });
    }

    // Without a position (a script's `vfx new`) the new effect goes beside the other effects, in
    // their collection, not onto the workspace's origin over whatever already sits there.
    public static Document? CreateNew(string? name = null, Vector2? position = null)
    {
        Vfx3DDocument? last = null;
        if (position == null)
            foreach (var other in Project.Documents)
                if (other is Vfx3DDocument effect && (last == null || effect.Position.X > last.Position.X))
                    last = effect;
        var doc = Project.New(Vfx3D.Type, Extension, name, (StreamWriter writer) => writer.Write(Vfx3DSource.Default().ToText()),
            position ?? (last != null ? last.Position + new Vector2(1.5f, 0f) : null));
        if (doc != null && position == null && last != null)
        {
            doc.CollectionId = last.CollectionId;
            doc.SaveMetadata();
        }
        return doc;
    }

    public override void Load() => ReadFile();

    protected override string Content => Text;

    protected override string ReadContent()
    {
        var bytes = File.ReadAllBytes(Path);
        _bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        return Utf8.GetString(bytes, _bom ? 3 : 0, bytes.Length - (_bom ? 3 : 0));
    }

    protected override void SetContent(string text) => SetText(text, log: true);

    protected override bool ReadState()
    {
        try
        {
            var text = ReadContent();
            if (text != Text || !Loaded) SetText(text, log: true);
            return true;
        }
        catch (IOException e)
        {
            Errors = [new Vfx3DDiagnostic(0, 0, e.Message)];
            PreviewRevision++;
            return false;
        }
    }

    protected override (string? Text, List<string> Clashes, string Why) MergeTexts(string from, string mine, string theirs) =>
        Merge?.Invoke(from, mine, theirs) ?? (null, [], "nothing here puts two edits of an effect together");

    // ---- edits ----

    // An edit: one undo step, then the new text. A drag records its step once when it starts
    // (an inspector field through UI.WasChangeStarted, the curve and gradient editors when the
    // key is grabbed) and changes the text with Apply while it lasts.
    public bool Edit(string text)
    {
        if (text == Text) return false;
        Undo.Record(this);
        SetText(text);
        return true;
    }

    public void Apply(string text)
    {
        if (text != Text) SetText(text);
    }

    // ---- the text pane ----

    // The text as the editor's text area shows it: "\n" lines (a CRLF file stays CRLF on disk).
    public string ShownText => Text.Contains("\r\n") ? Text.Replace("\r\n", "\n") : Text;

    public const float TypingPause = 1f;
    private float _typedAt = float.NegativeInfinity;
    private int _typedRevision = -1;

    // Text typed in the pane (as ShownText): it becomes the document's text, line endings as the
    // file has them. A burst of typing is one undo step: a pause of TypingPause seconds or more
    // (or a save, or any other change of the text in between) starts the next.
    public bool Typed(string shown, float now)
    {
        var text = Text.Contains("\r\n") ? shown.Replace("\r\n", "\n").Replace("\n", "\r\n") : shown;
        if (text == Text) return false;
        if (now - _typedAt >= TypingPause || _typedRevision != TextRevision || !IsModified) Undo.Record(this);
        _typedAt = now;
        SetText(text);
        _typedRevision = TextRevision;
        return true;
    }

    public void SetText(string text, bool log = false)
    {
        Text = text;
        var errors = new List<Vfx3DDiagnostic>();
        Parsed = Vfx3DSource.Parse(text, errors);
        Errors = errors;
        if (errors.Count == 0) Source = Parsed;
        else if (log) Log.Error($"{Path}: {errors[0]}{(errors.Count > 1 ? $" (and {errors.Count - 1} more)" : "")}");
        TextRevision++;
        PreviewRevision++;
    }

    protected override void Save(Stream stream)
    {
        if (_bom) stream.Write([0xEF, 0xBB, 0xBF]);
        stream.Write(Utf8.GetBytes(Text));
    }

    public override void Export(string outputPath, PropertySet meta)
    {
        var source = Vfx3DSource.Parse(File.ReadAllText(Path));
        var baked = source.Bake();
        using var stream = File.Create(outputPath);
        baked.Write(stream);
    }

    public override void Clone(Document source)
    {
        var other = (Vfx3DDocument)source;
        if (!TakeStep(other, out var text)) return;
        _bom = other._bom;
        text ??= other.Text;
        if (Text != text || TextRevision == 0) SetText(text);
    }

    public override void OnUndoRedo() => PreviewRevision++;

    public override void GetDependencies(List<(AssetType Type, string Name)> dependencies)
    {
        dependencies.Add((AssetType.Shader, "vfx3d"));
        foreach (var texture in Source.TextureNames()) dependencies.Add((AssetType.Texture, texture));
        foreach (var mesh in Source.MeshNames()) dependencies.Add((Mesh.Type, mesh));
    }

    public override void GetReferences(List<Document> references)
    {
        var textures = Source.TextureNames().ToHashSet();
        var meshes = Source.MeshNames().ToHashSet();
        foreach (var document in Project.Documents)
            if (document.Def.Type == AssetType.Texture && textures.Contains(document.Name) || document.Def.Type == Mesh.Type && meshes.Contains(document.Name))
                references.Add(document);
    }
}
