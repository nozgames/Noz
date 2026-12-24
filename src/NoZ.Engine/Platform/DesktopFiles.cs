//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The files a desktop platform keeps for the engine: asset files under the library folder,
//  and persistent data (settings) under the user's local application data, or NOZ_DATA_DIR.
//  Shared by the desktop platforms so they behave the same.
//

using Microsoft.Win32.SafeHandles;

namespace NoZ.Platform;

public enum PersistentRead
{
    Missing,        // no such file
    Read,
    Unreadable,     // it is there and can't be read (held open, no access): not "no data"
}

public static class DesktopFiles
{
    public static Stream? OpenAssetStream(AssetType type, string name, string extension, string? libraryPath = null)
    {
        var typeName = Asset.GetDef(type)?.Name.ToLowerInvariant() ?? type.ToString().ToLowerInvariant();
        var fileName = string.IsNullOrEmpty(extension) ? name : name + extension;
        var fullPath = Path.Combine(libraryPath ?? Application.AssetPath, typeName, fileName);
        return File.Exists(fullPath) ? File.OpenRead(fullPath) : null;
    }

    public static string GetPersistentDataPath(string name, string? appName)
    {
        // NOZ_DATA_DIR: this run's settings live there instead (a test machine's work folder).
        var dataDir = Environment.GetEnvironmentVariable("NOZ_DATA_DIR");
        if (!string.IsNullOrEmpty(dataDir))
            return Path.Combine(dataDir, name);
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        appName ??= Application.Config?.Title ?? "NoZ";
        return Path.Combine(appData, appName, name);
    }

    // Several instances (a host and its clients on one machine) share these files, so neither
    // side may throw when the other has the file open: a failed load reads as "no data", a failed
    // save is logged and skipped.
    public static Stream? LoadPersistentData(string name, string? appName = null)
    {
        var path = GetPersistentDataPath(name, appName);
        if (!File.Exists(path))
            return null;
        try
        {
            return new MemoryStream(File.ReadAllBytes(path), writable: false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Warning($"Could not read {path}: {e.Message}");
            return null;
        }
    }

    // Writes a temp file next to the target, then replaces the target with it, so a reader never
    // sees a half-written file and concurrent savers don't collide on one open handle. The last
    // replace wins; a replace that keeps failing (the file is held open) gives up with a warning.
    // False when it wasn't saved: the file there is the one before.
    public static bool SavePersistentData(string name, Stream data, string? appName = null)
    {
        const int Attempts = 5;
        const int RetryDelayMs = 20;

        var path = GetPersistentDataPath(name, appName);
        var temp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            using (var file = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                data.CopyTo(file);
                file.Flush(flushToDisk: true);
            }

            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    File.Move(temp, path, overwrite: true);
                    return true;
                }
                catch (Exception e) when (attempt < Attempts && e is IOException or UnauthorizedAccessException)
                {
                    Thread.Sleep(RetryDelayMs);
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Warning($"Could not save {path}: {e.Message}");
            try { File.Delete(temp); } catch (Exception) { }
            return false;
        }
    }

    // LoadPersistentData for data that must not be taken as empty when it can't be read: a busy
    // file is tried again for a moment, then said to be Unreadable.
    public static PersistentRead ReadPersistentData(string name, string? appName, out byte[] data)
    {
        const int Attempts = 5;
        const int RetryDelayMs = 20;

        data = [];
        var path = GetPersistentDataPath(name, appName);
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                data = File.ReadAllBytes(path);
                return PersistentRead.Read;
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
            {
                return PersistentRead.Missing;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (attempt < Attempts)
                {
                    Thread.Sleep(RetryDelayMs);
                    continue;
                }
                Log.Warning($"Could not read {path}: {e.Message}");
                return PersistentRead.Unreadable;
            }
        }
    }

    // A file held open by this process alone until the handle is disposed (the system lets go of it
    // when the process ends, however it ends), for small writes in place with RandomAccess, which
    // reach the system's cache at once and so outlive a crash of the process. Null when another
    // process has it, or it can't be made.
    public static SafeFileHandle? HoldPersistentFile(string name, string? appName = null)
    {
        var path = GetPersistentDataPath(name, appName);
        try
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            return File.OpenHandle(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Info($"Could not hold {path}: {e.Message}");
            return null;
        }
    }

    // Moves a file out of the way under a dated name beside it (a damaged one, kept to be looked
    // at). Its new name, null when it couldn't be moved.
    public static string? SetAsidePersistentData(string name, string why, string? appName = null)
    {
        var path = GetPersistentDataPath(name, appName);
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
        var aside = $"{name}.{why}-{stamp}";
        try
        {
            File.Move(path, GetPersistentDataPath(aside, appName), overwrite: true);
            return aside;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Warning($"Could not move {path} aside: {e.Message}");
            return null;
        }
    }
}
