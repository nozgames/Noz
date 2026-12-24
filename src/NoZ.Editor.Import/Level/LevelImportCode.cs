//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Which code makes a level of its source, as a number: a hash of that code's own files, in every
//  level's header (Level3D.Write's importCode). A level with another number is imported again
//  (LevelDocument.IsExportIncomplete), so a change to the navigation's bake or to anything else of
//  the import reaches every level by itself. Sources is written by the build, a line `name hash` a
//  file (NoZ.Editor.Graphics3D.csproj, WriteLevelImportSources, has the folders).
//

using System.Security.Cryptography;
using System.Text;

namespace NoZ.Editor.Graphics3D;

public static partial class LevelImportCode
{
    public static readonly ushort Hash = Of(Sources);

    // Whatever order the build found the files in. Never 0: a level that says nothing of its code.
    public static ushort Of(string sources)
    {
        var lines = sources.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        Array.Sort(lines, StringComparer.Ordinal);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', lines)));
        return Math.Max((ushort)1, BitConverter.ToUInt16(hash));
    }
}
