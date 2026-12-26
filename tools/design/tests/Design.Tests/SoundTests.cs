using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace NoZ.Design.Tests;

// {{sound <file>}} among the words and in a table's cell: what the page shows, what is wrong, and the files' kinds.
// That it plays is the drive's to try (drive.mjs).
public sealed class SoundTests
{
    const string Lfs = "version https://git-lfs.github.com/spec/v1\noid sha256:0\nsize 1\n";

    static byte[] Bytes(Action<BinaryWriter> write)
    {
        var to = new MemoryStream();
        using (var w = new BinaryWriter(to)) write(w);
        return to.ToArray();
    }

    // 8 bit at 1000 Hz, silent, with a block before the sound that is no sound. said: the length its head gives.
    static byte[] Wav(int ms, uint? said = null) => Bytes(w =>
    {
        w.Write("RIFF"u8); w.Write(0); w.Write("WAVE"u8);
        w.Write("LIST"u8); w.Write(3); w.Write(new byte[4]);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(1000); w.Write(1000); w.Write((short)1); w.Write((short)8);
        w.Write("data"u8); w.Write(said ?? (uint)ms); w.Write(new byte[ms]);
    });

    static byte[] Ogg(bool opus, long samples) => Bytes(w =>
    {
        void Page(long at) { w.Write("OggS"u8); w.Write((short)0); w.Write(at); w.Write(new byte[14]); }
        Page(0);
        if (opus) { w.Write("OpusHead"u8); w.Write((byte)1); w.Write((byte)2); w.Write((short)480); w.Write(44100); }
        else { w.Write("\u0001vorbis"u8); w.Write(0); w.Write((byte)2); w.Write(44100); }
        w.Write(new byte[600]);
        Page(samples);
    });

    static async Task<string> Page(TestSite site, string words)
    {
        site.Page("x.page", "name: Page\narea: a", "Words.\n\n" + words);
        return await site.Get("/a/page");
    }

    static string Error(TestSite site, string sound)
    {
        site.Page("x.page", "name: Page\narea: a", $"Words.\n\n| | Now |\n|---|---|\n| Bump | {sound} |");
        var error = Assert.Single(site.Data.Errors);
        Assert.Equal(9, error.Line);
        return error.Text;
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task APlayerStandsInACellAndAmongWords()
    {
        await using var site = await TestSite.Start("a");
        foreach (var f in new[] { "now", "new" }) site.File($"design/images/x.page/{f}.wav", Wav(420));
        var html = await Page(site, "It goes {{sound x.page/now.wav}} there.\n\n{{sound x.page/new.wav \"The <new>\"}}\n\n| | Now | New |\n|---|---|---|\n| **Bump** | {{sound x.page/now.wav}} | {{sound x.page/new.wav \"softer\"}} |");
        Assert.Empty(site.Data.Errors);
        // What a screen reader says: the words, else the row and the column, else the file; and the length.
        Assert.Equal(["Play now, 0.42 s", "Play The <new>, 0.42 s", "Play Bump, Now, 0.42 s", "Play Bump, New, softer, 0.42 s"],
            Regex.Matches(html, "aria-label=\"(Play [^\"]*)\"").Select(m => WebUtility.HtmlDecode(m.Groups[1].Value)));
        Assert.Contains("data-src=\"/images/x.page/now.wav\"", html);
        Assert.Contains("</button> The &lt;new&gt;</span>", html);
        // A column of sounds is none of numbers, and nothing is loaded with the page.
        Assert.DoesNotContain("class=\"n\"", html);
        Assert.DoesNotContain("<audio", html);
        Assert.DoesNotContain("class=\"error\"", html);
        var file = await site.Http.GetAsync("/images/x.page/now.wav");
        Assert.Equal("audio/wav", file.Content.Headers.ContentType!.ToString());
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task OneThatGitLfsHasNotBroughtSaysSo()
    {
        await using var site = await TestSite.Start("a");
        site.File("design/images/x.page/far.wav", Lfs);
        var html = await Page(site, "| | Now |\n|---|---|\n| Bump | {{sound x.page/far.wav}} |");
        Assert.Empty(site.Data.Errors);
        Assert.Contains("git lfs pull", html);
        Assert.DoesNotContain("class=\"play\"", html);
    }

    [Fact]
    public async Task CheckNamesWhatCannotBePlayed()
    {
        await using var site = await TestSite.Start("a");
        site.File("design/images/x.page/a.wav", Wav(100));
        site.File("design/images/x.page/broken.wav", "no sound");
        site.File("design/images/x.page/run.mp4", "a film");
        Assert.Contains("no design/images/x.page/gone.wav", Error(site, "{{sound x.page/gone.wav}}"));
        Assert.Contains("broken.wav is no sound", Error(site, "{{sound x.page/broken.wav}}"));
        Assert.Contains("a sound is a .wav or .ogg by its path in design/images", Error(site, "{{sound x.page/run.mp4}}"));
        Assert.Contains("a sound is a .wav or .ogg", Error(site, "{{sound ../items.wav}}"));
        foreach (var wrong in new[] { "{{sound}}", "{{sound \"Bump\"}}", "{{sound x.page/a.wav Bump}}", "{{sound x.page/a.wav \"Bump}}", "{{sound x.page/a.wav \"\"}}" })
            Assert.Contains("it is {{sound <file>}}", Error(site, wrong));
        // Whoever guesses wrong is told.
        Assert.Contains("{{sound <file>}}", Error(site, "{{play x.page/a.wav now}}"));
        site.Page("x.page", "name: Page\narea: a", "Words.\n\n{{picture x.page/a.wav \"Bump\"}}\n\n{{play x.page/a.wav}}");
        Assert.Contains("a sound is {{sound x.page/a.wav}}", site.Data.Errors[0].Text);
        Assert.Contains("sound", site.Data.Errors[1].Text);
    }

    // The length is read from the file, so that the page has it without loading one.
    [Fact]
    public async Task ALengthIsTheFiles()
    {
        await using var site = await TestSite.Start("a");
        double? Of(string name, byte[] bytes) => Sound.Seconds(site.File(name, bytes));
        Assert.Equal(0.42, Of("a.wav", Wav(420)));
        // Written in one go, its size not known.
        Assert.Equal(0.42, Of("b.wav", Wav(420, uint.MaxValue)));
        Assert.Equal(2, Of("c.ogg", Ogg(opus: false, 88200)));
        Assert.Equal(2, Of("d.ogg", Ogg(opus: true, 96480)));
        foreach (var bad in new[] { "e.wav", "e.ogg" })
        {
            Assert.Null(Of(bad, []));
            Assert.Null(Of(bad, Encoding.UTF8.GetBytes("RIFF")));
            Assert.Null(Of(bad, new byte[2000]));
        }
        Assert.Null(Of("f.wav", Wav(0)));
        Assert.Equal(["0.42 s", "9.50 s", "12.5 s", "1:00", "2:05"], new[] { .42, 9.5, 12.5, 59.96, 125 }.Select(Sound.Length));
    }
}
