//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What a game offers the film of its effects and of how its characters move (MomentFilm.cs): a list of moments by name, and its
//  own frame in steps. docs/Vfx3D.md "Moments" has the form with an example.
//

using System.Numerics;

namespace NoZ.Diagnostics;

// Where a moment is seen from. Look sets the game's camera; it is called before every frame drawn from there.
public sealed record MomentView(string Name, Action Look);

// An effect played by itself, where the game's own event is hard to come by.
public sealed record MomentPart(Vfx3D Effect, Matrix4x4 At)
{
    public Vector3 Velocity { get; init; }          // m/s: it moves on
    public float After { get; init; }               // seconds: starts so late
    public float For { get; init; }                 // seconds: stopped then; 0: never
    public float Every { get; init; }               // seconds: held, and bursts so often (VfxWorld3D.Hold); 0: played
    public float Size { get; init; } = 1f;          // Play's sizeScale
    public Vector4 Tint { get; init; } = Vector4.One;
    public float Strength { get; init; } = 1f;      // Play's or Burst's
}

// One thing that happens in the game, with all it throws.
public sealed class Moment(string name)
{
    public string Name { get; } = name;             // names its files: letters, digits, _ and -
    public Action? SetUp { get; init; }             // the scene, before anything is played
    public Action? Play { get; init; }              // the event
    public Action<float>? During { get; init; }     // before each step, with the seconds since Play, 0 first: what goes on
    public IReadOnlyList<MomentPart> Parts { get; init; } = [];     // or effects alone
    public IReadOnlyList<MomentView> Views { get; init; } = [];
    public Func<int>? Owner { get; init; }          // whom it belongs to: the number its draws have (Shapes3D.Owner); his motion is kept as a take
    public Func<Matrix4x4>? Carrier { get; init; }  // the take is told against this: the eye, for the arms in one's own view. null: the world
    public bool Motion { get; init; }               // it is there for how its owner moves: nothing is measured of effects
    public float Settle { get; init; } = 0.3f;      // seconds between SetUp and Play
    public float Seconds { get; init; } = 1.5f;     // how long it is watched; what still lives then is followed on
    public float[] Pictures { get; init; } = [0.0167f, 0.05f, 0.1f, 0.2f, 0.4f, 0.8f];      // the times to keep, in seconds
    public Func<bool>? Cue { get; init; }           // the times count from the first step this is true (a throw that has to land first)
    public float Wait { get; init; } = 4f;          // ... and it has so long to come
    public Action<bool>? LeaveOut { get; init; }    // leaves out less than every effect (one gun's alone), or puts it back
}

// The game under the film.
public sealed class MomentStage
{
    public required Func<bool> Ready { get; init; }                 // it plays, everything is loaded
    public required Func<IEnumerable<Moment>> Moments { get; init; }        // asked once, when it is ready
    // The next frame is so long whatever the wall says; 0: nothing moves, though it is drawn. A clock in whole
    // milliseconds takes MomentFilm.StepMs.
    public required Action<float> Step { get; init; }
    public Action<uint>? Reset { get; init; }                       // nothing left of the moment before, and every chance from this seed
    public Func<VfxWorld3D?[]> Worlds { get; init; } = static () => [VfxSystem3D.World];    // where its effects play, Parts in the first
    public Func<string>? Place { get; init; }                       // the level, the light: written beside the numbers
}
