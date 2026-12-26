//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

// A loop on several cores: how many, and who waits for whom, is one place's to say.
global using Parallel = NoZ.Editor.Graphics3D.Share;

// (By hand: Directory.Build.props has no assembly info made, and with it goes what a project file says of this.)
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("ArtTool.Tests")]
