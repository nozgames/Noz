//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The program that stays holds nothing up: the game's folder goes while it runs, with the build it was
//  started from in it, and then it ends.
//

using System.Diagnostics;
using NoZ.Art;
using Xunit;

namespace ArtTool.Tests;

public sealed class AwayTests
{
    [PictureFact, Trait("Binds", "loopback")]
    public void A_folder_can_be_removed_while_the_program_runs()
    {
        var game = new TestGame();
        var home = Path.Combine(game.Root, "src", "noz", ".noz", "art", "app", "1");
        string? copy = null;
        try
        {
            foreach (var file in Directory.EnumerateFiles(AppContext.BaseDirectory))
            {
                Directory.CreateDirectory(home);
                File.Copy(file, Path.Combine(home, Path.GetFileName(file)));
            }
            WithShaders(game);

            // A picture: the engine is up, and has compiled and read all it draws with.
            var told = Path.Combine(game.Root, "box.png");
            var start = new ProcessStartInfo(Path.Combine(home, "art.exe"), ["look", "box", "out=" + told]) { WorkingDirectory = game.Root, UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
            using (var call = Process.Start(start)!)
            {
                var error = call.StandardError.ReadToEnd();
                call.WaitForExit();
                Assert.True(call.ExitCode == 0, error);
            }
            Assert.True(File.Exists(told));
            copy = Away.CopyOf(home);
            var running = Assert.Single(Running(copy));

            foreach (var file in Directory.EnumerateFiles(game.Root, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(game.Root, recursive: true);
            Assert.True(running.WaitForExit(20_000), "it runs on without its game");
            Assert.False(Directory.Exists(game.Root));
        }
        finally
        {
            if (copy != null)
            {
                foreach (var left in Running(copy)) { left.Kill(); left.WaitForExit(); }
                Upkeep.Delete(copy);
            }
            if (Directory.Exists(game.Root)) game.Dispose(); else game.Studio.Dispose();
        }
    }

    // The engine's, for the program itself: it finds none beside itself here.
    public static void WithShaders(TestGame game)
    {
        var engine = new DirectoryInfo(AppContext.BaseDirectory);
        while (!Directory.Exists(Path.Combine(engine.FullName, "assets", "graphics3d"))) engine = engine.Parent!;
        game.Write("editor.cfg", $"[editor]\noutput_path = ./artifacts/assets\nsave_path = ./assets\n\n[source]\nassets\n{engine.FullName}/assets/engine\n{engine.FullName}/assets/graphics3d\n");
    }

    private static Process[] Running(string folder) => [.. Process.GetProcessesByName("art").Where(p =>
    {
        try { return p.MainModule?.FileName.StartsWith(folder, StringComparison.OrdinalIgnoreCase) == true; }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { return false; }
    })];
}
