//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Tests of what there is one of in a process (Input, the pad, the window, the collision
//  world, the log, the allocation check,
//  which a collection another test brings on would disturb): one after another, beside no other.
//

using Xunit;

namespace NoZ.Tests;

[CollectionDefinition("Alone", DisableParallelization = true)]
public class AloneCollection;
