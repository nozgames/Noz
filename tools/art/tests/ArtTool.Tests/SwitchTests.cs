//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The switches of art.cfg: every word that says on or off is read, and one that says neither is named.
//

using NoZ.Art;
using Xunit;

namespace ArtTool.Tests;

public sealed class SwitchTests(TestGame game) : IClassFixture<TestGame>
{
    [Theory]
    [InlineData("on", true)]
    [InlineData("true", true)]
    [InlineData("yes", true)]
    [InlineData("1", true)]
    [InlineData("On", true)]
    [InlineData("off", false)]
    [InlineData("false", false)]
    [InlineData("no", false)]
    [InlineData("0", false)]
    [InlineData("", false)]
    public void Every_word_for_it_is_read(string word, bool on) => With(word, () =>
    {
        Assert.Equal(on, game.Studio.Game.Switch("look", "rim_even"));
        Assert.Equal(on, game.Studio.Game.Switch("skeleton box*", "stiff"));
    });

    [Fact]
    public void Another_word_is_named() => With("perhaps", () =>
        Assert.Contains("art.cfg [look] rim_even: on or off, not perhaps", Assert.Throws<ArtException>(() => game.Studio.Game.Switch("look", "rim_even")).Message));

    private void With(string word, Action look)
    {
        var path = game.Write("art.cfg", $"[look]\nrim_even = {word}\n\n[skeleton box*]\nstiff = {word}\n");
        try { look(); }
        finally { File.Delete(path); }
    }
}
