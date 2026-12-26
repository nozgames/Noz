//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Many things of one kind worked out side by side, told in their order as if one after the other.
//

using System.Runtime.ExceptionServices;

namespace NoZ.Art;

public static class Together
{
    // What fails is told as itself, the first in their order.
    public static T[] Of<T>(int count, Func<int, T> make)
    {
        var (made, failed) = (new T[count], new ExceptionDispatchInfo?[count]);
        Parallel.For(0, count, Skin.Quarter, i =>
        {
            try { made[i] = make(i); }
            catch (Exception e) { failed[i] = ExceptionDispatchInfo.Capture(e); }
        });
        foreach (var one in failed) one?.Throw();
        return made;
    }

    // What is asked one after the other further on and stays when it was worked out (Kept, KeptOf): all of it at once beforehand.
    // What fails is told where it is asked, if it fails there too: so the log has it, one that comes only now and then is seen by nothing else.
    public static void Ahead(string of, params Action[] parts) => Of(parts.Length, i =>
    {
        try { parts[i](); }
        catch (Exception e) { Log.Warning($"{of}, part {i + 1} of {parts.Length} ahead: {e}"); }
        return true;
    });
}
