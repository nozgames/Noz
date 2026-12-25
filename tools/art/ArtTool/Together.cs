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
}
