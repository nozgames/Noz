//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Who writes a file and asks at once is told of what is in it now, though the clock says that nothing happened: two
//  writes within one step of it have the same time.
//

using MeshConvert;
using NoZ.Art;
using Xunit;

namespace ArtTool.Tests;

public sealed class FileMarkTests : IDisposable
{
    private readonly TestGame _game = new();
    public void Dispose() => _game.Dispose();

    // Asks, writes the other text with the time of the first, and asks again.
    private (T Before, T After) Ask<T>(string file, string first, string other, Func<T> ask, DateTime? at = null)
    {
        var (path, time) = (Path.Combine(_game.Root, file), at ?? DateTime.UtcNow);
        _game.Write(file, first);
        File.SetLastWriteTimeUtc(path, time);
        var before = ask();
        _game.Write(file, other);
        File.SetLastWriteTimeUtc(path, time);
        return (before, ask());
    }

    // art.cfg also when somebody gave it an old time back, and with as many letters.
    [Theory]
    [InlineData(0)]
    [InlineData(-2)]
    public void Art_cfg_is_read_as_it_is_now(int hours) =>
        Assert.Equal(("3", "4"), Ask("art.cfg", "[motion]\nslide = 3\n", "[motion]\nslide = 4\n", () => _game.Studio.Game.Art.GetString("motion", "slide", ""), DateTime.UtcNow.AddHours(hours)));

    [Fact]
    public void A_mesh_is_read_as_it_is_now() =>
        Assert.Equal((2f, 3f), Ask("assets/crate.mesh", TestGame.Box(2f), TestGame.Box(3f), () => _game.Studio.Model("crate", _game.Root).Source.Vertices.Max(v => v.Y)));

    [Fact]
    public void A_palette_is_read_as_it_is_now()
    {
        var text = File.ReadAllText(Path.Combine(_game.Root, "assets/paint.palette"));
        var (before, after) = Ask("assets/paint.palette", text, text.Replace("#ff2020", "#2020ff", StringComparison.Ordinal), () => _game.Studio.Game.Palette("paint"));
        Assert.NotSame(before, after);
        Assert.Same(after, _game.Studio.Game.Palette("paint"));
    }

    [Fact]
    public void A_clip_the_mesh_does_not_list_is_read_as_it_is_now()
    {
        _game.Write("assets/puppet.mesh", MotionTests.Figure(""));
        static string Clip(int end) => MotionTests.Clip($"fps=30 end={end}", ("RightArm", "r 0 0 0 0; r 5 0 20 0"));
        Assert.Equal((10f, 20f), Ask("assets/nod.anim", Clip(10), Clip(20), () => Clips.Find(_game.Studio, _game.Studio.Model("puppet", _game.Root), "assets/nod.anim", _game.Root, out _).Last));
    }

    [Fact]
    public void A_file_that_has_rested_is_read_again_when_its_time_or_size_is_another()
    {
        var path = Path.Combine(_game.Root, "note.txt");
        string Marked(string text, int hours)
        {
            _game.Write("note.txt", text);
            File.SetLastWriteTimeUtc(path, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddHours(hours));
            return FileMark.Of(path);
        }
        var first = Marked("one", 0);
        Assert.NotEqual(first, Marked("two", 1));
        Assert.NotEqual(first, Marked("three", 0));
        Assert.Equal(first, Marked("one", 5));                      // the same again: what was made of it still holds
        File.Delete(path);
        Assert.Equal("-", FileMark.Of(path));
    }
}
