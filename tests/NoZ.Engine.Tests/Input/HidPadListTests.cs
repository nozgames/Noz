//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The search for pads goes through Windows' list of devices every two seconds: it finds Sony's, and
//  allocates nothing while the list stays the same.
//

using NoZ.Platform.Windows;
using Xunit;

namespace NoZ.Engine.Tests;

public class HidPadListTests
{
    private static readonly char[] Both = "hid#vid_046d&pid_1\0hid#vid_054c&pid_2\0hid#VID_054C&pid_3\0\0".ToCharArray();
    private static readonly char[] Last = "hid#VID_054C&pid_3\0hid#vid_046d&pid_1\0\0".ToCharArray();

    [Fact]
    public void SonysAreFoundAndKept()
    {
        var paths = new List<string>();
        HidPad.KeepSonys(Both, paths);
        Assert.Equal(["hid#vid_054c&pid_2", "hid#VID_054C&pid_3"], paths);

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++) HidPad.KeepSonys(Both, paths);
        Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());

        var kept = paths[1];
        HidPad.KeepSonys(Last, paths);
        Assert.Same(kept, Assert.Single(paths));
        HidPad.KeepSonys("\0\0", paths);
        Assert.Empty(paths);
    }
}
