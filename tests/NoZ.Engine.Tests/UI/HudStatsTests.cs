//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The stats a player can turn on (UI/HudStats.cs): what each mode says of a game's numbers, the game's
//  own rows, where the box ends, and nothing allocated.
//

using System.Numerics;
using System.Reflection;
using NoZ.Platform;
using Xunit;

namespace NoZ.Tests;

[Collection("Alone")]
public sealed class HudStatsTests : IDisposable
{
    private static readonly FieldInfo Frame = typeof(UI).GetField("_frame", BindingFlags.Static | BindingFlags.NonPublic)!;
    private static readonly HudStatsStyle Style = new() { Font = MakeFont(), Top = 10f };
    private static readonly HudStatsNumbers Numbers = new()
    {
        IsActive = true, ClientNum = 3, Ping = 42, Snapshots = 1234, Entities = 56, PredictionError = 0.0025f, PredictionMisses = 7,
        Position = new Vector3(1f, 2f, -3f), Velocity = new Vector3(3f, 9f, 4f),
    };
    private static bool _ready;

    private readonly IPlatform? _oldPlatform = Application.Platform;

    public HudStatsTests()
    {
        SetPlatform(new NullPlatform());
        if (!_ready) ElementTree.InitTree();
        _ready = true;
    }

    public void Dispose() => SetPlatform(_oldPlatform);

    // A font without glyphs: nothing here reads the text's width.
    private static Font MakeFont()
    {
        if (Asset.GetDef(AssetType.Font) == null) Font.RegisterDef();
        return new Font();
    }

    private static void SetPlatform(IPlatform? platform) =>
        typeof(Application).GetProperty(nameof(Application.Platform))!.SetValue(null, platform);

    private static void Draw(int mode, in HudStatsNumbers numbers, string? row = null)
    {
        ElementTree.Begin(new Vector2(1920, 1080));
        using (var stats = HudStats.Begin(mode, numbers, Style))
            if (row != null) stats.Row("ROOM", row);
        ElementTree.End();
    }

    private static string Texts(int mode, in HudStatsNumbers numbers, string? row = null)
    {
        Frame.SetValue(null, (ushort)(UI.Frame + 1));
        Draw(mode, numbers, row);
        var texts = new List<(string Text, Rect)>();
        ElementTree.GetTexts(texts);
        return string.Join("|", texts.Select(t => t.Text));
    }

    [Fact]
    public void OffDrawsNothingNotEvenTheGamesRows()
    {
        Assert.Equal("", Texts(HudStats.Off, Numbers, "cellar"));
        Assert.Equal(0f, HudStats.Bottom);
    }

    [Fact]
    public void SlimHasThePingOrSaysHostAndLeavesOutTheGamesRows()
    {
        Assert.EndsWith("|MS|PING|42", Texts(HudStats.Slim, Numbers, "cellar"));
        Assert.Equal(44f, HudStats.Bottom);
        Assert.EndsWith("|MS|HOST", Texts(HudStats.Slim, Numbers with { IsHost = true }));
    }

    [Fact]
    public void DetailedHasTheGamesNumbersThenItsRows()
    {
        var plain = Texts(HudStats.Detailed, Numbers);
        Assert.Contains("|CLIENT #3|PING|42 ms|SNAPS|1234|ENTITIES|56|PRED ERR|2.5 mm|MISSES|7|POS|1.0  2.0  -3.0|SPEED|5.0|ALLOC|", plain);
        var bottom = HudStats.Bottom;
        Assert.EndsWith(" B/frame|ROOM|cellar", Texts(HudStats.Detailed, Numbers, "cellar"));
        Assert.Equal(bottom + 19f, HudStats.Bottom);
        Assert.Contains("|HOST #3 CONNECTING|", Texts(HudStats.Detailed, Numbers with { IsHost = true, IsActive = false }));
    }

    [Theory]
    [InlineData("off", HudStats.Off)]
    [InlineData("1", HudStats.Slim)]
    [InlineData("detail", HudStats.Detailed)]
    [InlineData("loud", -1)]
    public void AModeIsReadByNameOrNumber(string text, int mode)
    {
        Assert.Equal(mode >= 0, HudStats.TryParseMode(text, out var read));
        Assert.Equal(mode, read);
        if (mode >= 0)
        {
            Assert.True(HudStats.TryParseMode(HudStats.ModeName(mode), out read));
            Assert.Equal(mode, read);
        }
    }

    [Fact]
    public void AFrameAllocatesNothing()
    {
        for (var i = 0; i < 20; i++) { HudStats.Sample(HudStats.Detailed); Draw(HudStats.Detailed, Numbers, "cellar"); }
        Thread.Sleep(300);      // the next Sample is one that refreshes what is shown
        HudStats.Sample(HudStats.Detailed);
        Thread.Sleep(300);
        var before = GC.GetAllocatedBytesForCurrentThread();
        HudStats.Sample(HudStats.Detailed);
        for (var i = 0; i < 100; i++) Draw(HudStats.Detailed, Numbers, "cellar");
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.True(HudStats.WindowFrames > 0);
        Assert.InRange(HudStats.MaxMs, 250f, 10_000f);
    }
}
