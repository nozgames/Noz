//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Generated files written only when their bytes change, so an import that changes nothing
//  leaves every write time as it was (a build or a stamp that reads write times sees nothing new).
//

namespace NoZ.Editor;

public static class OutputFiles
{
    // The file is there and holds exactly these bytes.
    public static bool HasBytes(string path, ReadOnlySpan<byte> contents)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length != contents.Length) return false;
            return File.ReadAllBytes(path).AsSpan().SequenceEqual(contents);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // Writes the bytes unless the file already holds them; true when it wrote.
    public static bool WriteIfChanged(string path, byte[] contents)
    {
        if (HasBytes(path, contents)) return false;
        File.WriteAllBytes(path, contents);
        return true;
    }
}
