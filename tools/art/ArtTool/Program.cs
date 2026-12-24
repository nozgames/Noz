//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  art <mesh> ...: four views of each, under <root>/.noz/art/pictures.
//

using NoZ.Art;
using SixLabors.ImageSharp;

var game = new Game(Game.FindRoot(Directory.GetCurrentDirectory()) ?? throw new ArtException("no art.cfg or editor.cfg here or above"));
using var host = new Host(game);
var photographer = new Photographer(host, game);
var pictures = Directory.CreateDirectory(Path.Combine(game.Work, "pictures")).FullName;
foreach (var name in args)
{
    var model = new Model(game.Mesh(name));
    var surfaces = model.Pose();
    var points = surfaces.SelectMany(s => s.Vertices.Select(v => v.Position)).ToArray();
    var shots = View.Named.Take(4).Select(view =>
    {
        var aspect = 0f;
        var from = Viewpoint.Fit(points, view, model.Yaw, ref aspect);
        return new Shot { Surfaces = surfaces, From = from, Width = (int)(512 * aspect), Height = 512 };
    }).ToArray();
    photographer.Take(shots);
    for (var i = 0; i < shots.Length; i++)
    {
        var path = Path.Combine(pictures, $"{model.Name}_{View.Named[i].Name}.png");
        shots[i].Image!.SaveAsPng(path);
        Console.WriteLine(path);
    }
}
