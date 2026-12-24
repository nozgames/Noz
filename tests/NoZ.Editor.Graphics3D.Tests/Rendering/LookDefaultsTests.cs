//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What the 3D look is when a game sets nothing: every public static setting of NoZ.Graphics3D and
//  LevelEnvironment.Defaults, held to fixtures/look/defaults.txt. Another default changes the picture of
//  every game that didn't ask for it. A new look is off by default and exact when off; the game that
//  wants it sets it. NOZ_LOOK_DEFAULTS=1 writes the file anew: read its diff before it is committed.
//
//  What a shader does whatever the settings say is not seen here.
//

using System.Globalization;
using System.Numerics;
using System.Reflection;
using System.Runtime.Loader;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class LookDefaultsTests
{
    [Fact]
    public void NoDefaultHasChanged()
    {
        var file = Path.Combine(EngineFolder.Path, "tests", "NoZ.Editor.Graphics3D.Tests", "fixtures", "look", "defaults.txt");
        var now = Defaults();
        Assert.Contains("Environment3D.ModelNeutral = 0", now);
        if (Environment.GetEnvironmentVariable("NOZ_LOOK_DEFAULTS") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllLines(file, now);
        }
        var held = File.ReadAllLines(file);
        var changed = held.Except(now).Select(l => "was  " + l).Concat(now.Except(held).Select(l => "now  " + l)).Order(StringComparer.Ordinal).ToArray();
        Assert.True(changed.Length == 0, "the look of a game that sets nothing would change:\n" + string.Join('\n', changed));
    }

    // From a copy of the assembly of its own, so what other tests have set is not read.
    private static string[] Defaults()
    {
        var context = new AssemblyLoadContext("look defaults", isCollectible: false);
        var assembly = context.LoadFromAssemblyPath(typeof(Environment3D).Assembly.Location);
        var lines = new List<string>();
        foreach (var type in assembly.GetExportedTypes())
        {
            if (type.ContainsGenericParameters) continue;       // no one value to read: its settings are another type's
            const BindingFlags Static = BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly;
            foreach (var p in type.GetProperties(Static))
                if (p is { CanRead: true, SetMethod.IsPublic: true } && IsValue(p.PropertyType))
                    lines.Add($"{type.Name}.{p.Name} = {Text(p.GetValue(null))}");
            foreach (var f in type.GetFields(Static))
                if (!f.IsInitOnly && !f.IsLiteral && IsValue(f.FieldType))
                    lines.Add($"{type.Name}.{f.Name} = {Text(f.GetValue(null))}");
        }
        var environment = assembly.GetType(typeof(LevelEnvironment).FullName!)!;
        var defaults = environment.GetProperty("Defaults")?.GetValue(null) ?? environment.GetField("Defaults")!.GetValue(null);
        foreach (var f in environment.GetFields(BindingFlags.Public | BindingFlags.Instance))
            lines.Add($"LevelEnvironment.{f.Name} = {Text(f.GetValue(defaults))}");
        lines.Sort(StringComparer.Ordinal);
        return [.. lines];
    }

    private static bool IsValue(Type type) => type.IsValueType && !type.IsPointer && !type.IsByRefLike;

    private static string Text(object? value) => value switch
    {
        null => "none",
        Vector3 v => FormattableString.Invariant($"{v.X:R} {v.Y:R} {v.Z:R}"),
        Vector4 v => FormattableString.Invariant($"{v.X:R} {v.Y:R} {v.Z:R} {v.W:R}"),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString()!,
    };
}
