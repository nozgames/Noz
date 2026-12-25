//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What goes wrong in the tool itself, and not in what it was asked of: it is told in the place of that one answer, with its trace in the log,
//  and takes nothing else along.
//

using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static class Unforeseen
{
    // Many at once wrap what one of them threw.
    private static Exception Its(Exception e) => e is AggregateException { InnerException: { } inner } ? inner : e;

    // Not what a file or a call can bring about, which its message says.
    public static bool Is(Exception e) => Its(e) is not (ArtException or InvalidDataException or KdlException or IOException or UnauthorizedAccessException);

    // what: the call or the part, for the log.
    public static string Tell(string what, Exception e)
    {
        var its = Its(e);
        if (!Is(e)) return $"NOT LOOKED AT: {its.Message}";
        Log.Error($"{what}: {e}");
        return $"NOT LOOKED AT: the tool itself failed here, which says nothing of what was asked: {its.Message} ({its.GetType().Name}; .noz/art/log.txt has the rest)";
    }
}
