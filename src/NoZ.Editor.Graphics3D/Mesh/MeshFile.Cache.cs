//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Parsed `.mesh` files shared by everything that reads one: a document's Source and its
//  imports (MeshDocument, SkinnedMeshDocument), a variant's parent and a holder's
//  props (Resolve reads them here) and the type claim (SkinnedMeshDocument.HasBones). A
//  file is parsed once however many read it, and again as soon as it changes: every read reads
//  the file and compares its hash (a read is cheap next to a parse; a write time can miss a
//  quick second write). A MeshFile is never changed in place (Copy, the With... methods), so
//  one parse is safely shared, also across threads (the cache is locked; two threads reading
//  the same new file may both parse it). A failed parse is not kept: the next read parses
//  again and throws the same.
//
//  Keyed by the full path; a hit read under another spelling of the path (a document's
//  `E:/a/b.mesh`, a prop's `E:\a\b.mesh`) is a copy with that spelling, as a parse of it would
//  be (File, and the file of its diagnostics).
//
//  Prefetch is the document type's DocumentDef.Prefetch: the project parses every .mesh on
//  worker threads when it loads, before it claims and loads them on the editor thread.
//

using System.Security.Cryptography;
using System.Text;

namespace NoZ.Editor.Graphics3D;

public sealed partial class MeshFile
{
    private static readonly UTF8Encoding CacheUtf8 = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly Dictionary<string, CacheEntry> _cache = new(StringComparer.OrdinalIgnoreCase);

    private sealed record CacheEntry(byte[] Hash, MeshFile Mesh);

    // Whether the file has a top-level `bones` node (an empty one too).
    public bool HasBonesNode;

    // The file parsed (Parse; the same exceptions, and IOException when it can't be read), shared:
    // never change what it returns.
    public static MeshFile LoadShared(string path)
    {
        var full = System.IO.Path.GetFullPath(path);
        var bytes = System.IO.File.ReadAllBytes(full);
        var hash = SHA256.HashData(bytes);
        CacheEntry? entry;
        lock (_cache)
            _cache.TryGetValue(full, out entry);
        if (entry != null && entry.Hash.AsSpan().SequenceEqual(hash))
            return Respelled(entry.Mesh, path);

        var text = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF
            ? CacheUtf8.GetString(bytes, 3, bytes.Length - 3)
            : CacheUtf8.GetString(bytes);
        var mesh = Parse(text, path);
        lock (_cache)
            _cache[full] = new CacheEntry(hash, mesh);
        return mesh;
    }

    // Parse the file into the cache, any thread; a file that doesn't parse is left to whoever
    // reads it next (it reports the error).
    public static void Prefetch(string path)
    {
        try { LoadShared(path); }
        catch (Exception) { }
    }

    private static MeshFile Respelled(MeshFile mesh, string file)
    {
        if (string.Equals(mesh.File, file, StringComparison.Ordinal)) return mesh;
        var copy = mesh.Copy();
        var from = mesh.File;
        copy.File = file;
        if (mesh.Diagnostics.Count > 0)
            copy.Diagnostics = [.. mesh.Diagnostics.Select(d => d.File == from ? d with { File = file } : d)];
        return copy;
    }
}
