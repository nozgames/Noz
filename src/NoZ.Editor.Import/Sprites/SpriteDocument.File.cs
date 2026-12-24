//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

namespace NoZ.Editor;

public abstract partial class SpriteDocument
{
    private string? _fileNewLine;

    // Reads the .sprite at Path (KDL, or the old format: SpriteFile) into this document.
    private void LoadFile()
    {
        Root.Clear();
        var file = SpriteFile.Parse(File.ReadAllText(Path), Path, Root);
        _fileNewLine = file.NewLine;

        Edges = file.Edges;
        if (file.Skeleton != null)
            Skeleton.Name = file.Skeleton;
        if (file.Bone != null)
            BoneName = file.Bone;
        if (file.Sort != null)
            SortOrderId = file.Sort;
        if (file.Animated)
            IsAnimated = true;

        LoadContent(file);

        foreach (var diagnostic in file.Diagnostics)
        {
            if (diagnostic.IsError)
                Log.Error(diagnostic.ToString());
            else
                Log.Warning(diagnostic.ToString());
        }
    }

    protected virtual void LoadContent(SpriteFile file) { }

    public override void Save(StreamWriter writer)
    {
        var file = new SpriteFile(Root)
        {
            File = Path,
            NewLine = _fileNewLine ?? writer.NewLine,
            Type = FileType,
            Edges = Edges,
            Skeleton = Skeleton.HasValue ? Skeleton.Name : null,
            Bone = BoneName,
            Sort = SortOrderId,
            Animated = IsAnimated,
        };
        SaveContent(file);
        writer.Write(file.Write());
    }

    // The file's `type` node: null for a vector sprite.
    protected virtual string? FileType => null;

    protected virtual void SaveContent(SpriteFile file) { }
}
