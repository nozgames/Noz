//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A mesh that art.cfg calls stiff ([skeleton turret*] stiff = on): parts on bones and no skin that bends, so nothing is bent to judge it.
//  Whether it is so is told here once, for `rig`, `poses` and `ready`: each vertex hangs on one bone and each face on one, or which don't.
//

using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

// Two: faces that hang on more than one bone, as `mesh`, the one whose faces steps name, counts them.
public sealed record StiffParts(int[] Two, string Says, string Step)
{
    private const float Whole = 0.999f;

    // Null: it isn't called stiff.
    public static StiffParts? Of(Game game, Model model)
    {
        if (!model.Rigged || !Skeleton.Of(game, model).Stiff) return null;
        var (mesh, two, mixed) = (model.Source, new List<int>(), new Dictionary<int, string>());
        var f = 0;
        foreach (var group in mesh.Groups)
            foreach (var face in group.Faces)
            {
                var hangs = group.Drawn ? face.Vertices.Select(v => Most(mesh.WeightsOf(v))).ToArray() : [];
                if (hangs.Any(h => h.Weight is > 0f and < Whole) || hangs.Where(h => h.Weight > 0f).Select(h => h.Bone).Distinct().Count() > 1) two.Add(f);
                for (var i = 0; i < hangs.Length; i++) if (hangs[i].Weight is > 0f and < Whole) mixed[face.Vertices[i]] = hangs[i].Bone;
                f++;
            }
        const string its = "stiff parts on bones, no skin bends (art.cfg [skeleton] stiff)";
        if (two.Count == 0) return new([], its + ": each vertex hangs on one bone", "");
        // A vertex of two goes to what it hangs on most; a face between two parts is somebody's to cut or to move.
        var step = string.Join("; ", mixed.GroupBy(m => m.Value).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"weights vertices:{string.Join(',', g.Select(m => m.Key).Order())} to={MeshWhole.LastOf(g.Key)}"));
        return new([.. two], $"art.cfg [skeleton] calls it stiff parts on bones, but {Steps.Of(two.Count, "faces")} {(two.Count == 1 ? "hangs" : "hang")} on two bones and {(two.Count == 1 ? "bends" : "bend")}: {Check.Listed(two)}", step);

        static (string Bone, float Weight) Most(MeshWeight[]? weights) => weights is { Length: > 0 } ? weights.MaxBy(w => w.Weight) is var most ? (most.Bone, most.Weight / weights.Sum(w => w.Weight)) : default : default;
    }

    public ReadyRow Row(Model model) => Two.Length == 0 ? new ReadyRow { Id = "rig", State = ReadyState.Passed, Says = Says }
        : new ReadyRow { Id = "rig.stiff", Says = Says, Past = 2f, Size = Two.Length, Unit = " faces", At = Choice.Middle(model.Source, model.Source.Faces.ElementAt(Two[0])), Try = Step.Length > 0 ? $"edit {model.Name} do=\"{Step}\"" : "", Picture = $"look {model.Name} mark={Check.Listed(Two, 400)}" };

    public Answer Answer(Model model) => new() { Text = $"{model.Name}: {Says}{(Step.Length > 0 ? $"\nto try: edit {model.Name} do=\"{Step}\"" : "")}", Code = Two.Length > 0 ? 1 : 0 };
}
