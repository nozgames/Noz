# Third-party code and data

NoZ is under the MIT license (`LICENSE`). What it has of others, and their terms:

| What | Where | License |
|---|---|---|
| msdfgen, Viktor Chlumsky | `src/NoZ.Editor.Import/Msdf/`: a port to C# | MIT |
| Recast and Detour, Mikko Mononen | `src/NoZ.Engine/Navigation/`: `NavBake*` follows Recast, `NavCrowd`'s avoidance is ported from Detour; both changed | zlib |
| Windows libm's `acosf`, AMD | `src/NoZ.Editor.Import/DeterministicMath.cs`, `Acos`: a port to C# | MIT |
| DirectXMath's `XMMatrixInverse`, Microsoft, as .NET has it | `src/NoZ.Editor.Import/DeterministicMath.cs`, `Invert`: a port to portable vectors | MIT |
| meshoptimizer's vertex, index and filter codecs, Arseny Kapoulkine | `tools/art/MeshConvert/MeshoptDecoder.cs`: written from the glTF extension's specification, checked against its decoders | MIT |
| Mesh2Motion's human skeleton and reference mesh, Scott Petrovic and contributors | `tools/art/MeshConvert/rigs/human.rig`: proportions and weights measured on them | CC0 1.0 (its art; its code, which is MIT, is not used) |
| Unicode character names | `src/NoZ.Editor.Import/TrueType/UnicodeNames.txt`: made from the Unicode Character Database | Unicode 3.0 |
| Roboto, The Roboto Project Authors | `assets/editor/fonts/roboto_*.ttf` | SIL OFL 1.1 (`assets/editor/fonts/Roboto-OFL.txt`) |
| KDL test cases, kdl-org | `tests/NoZ.Editor.Graphics3D.Tests/kdl/`: unchanged, tests only | CC BY-SA 4.0 (`LICENSE.md` there) |

NuGet fetches these when the editor is built; none is in this repository, and a published game has
none of them: Clipper2 (Boost 1.0), LibTessDotNet (MIT; SGI Free Software License B), ImageSharp
(Six Labors Split License: free for open source and small companies, read it before a larger one
builds on the editor), CrypticWizard.RandomWordGenerator (MIT), and Microsoft's DirectX Shader
Compiler (its own terms).

`tools/design` is built on its own, with these from NuGet, none in this repository either:
ModelContextProtocol.Core (Apache 2.0), System.Drawing.Common and the Microsoft packages both bring (MIT);
its tests with xunit (Apache 2.0) and Microsoft.NET.Test.Sdk (MIT). A version of it that a game takes has the
first two in it.

`tools/art` is built on its own: with ImageSharp (above), its tests with xunit (Apache 2.0) and Microsoft.NET.Test.Sdk (MIT).

## The MIT license, for

- msdfgen: Copyright (c) 2014 - 2026 Viktor Chlumsky
- Windows libm: Copyright (c) 2002-2019 Advanced Micro Devices, Inc.
- DirectXMath: Copyright (c) Microsoft Corporation.
- meshoptimizer: Copyright (c) 2016-2026 Arseny Kapoulkine
- .NET: Copyright (c) .NET Foundation and Contributors. All rights reserved.

```
Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## Recast and Detour

```
Copyright (c) 2009 Mikko Mononen memon@inside.org

This software is provided 'as-is', without any express or implied
warranty.  In no event will the authors be held liable for any damages
arising from the use of this software.

Permission is granted to anyone to use this software for any purpose,
including commercial applications, and to alter it and redistribute it
freely, subject to the following restrictions:

1. The origin of this software must not be misrepresented; you must not
claim that you wrote the original software. If you use this software
in a product, an acknowledgment in the product documentation would be
appreciated but is not required.
2. Altered source versions must be plainly marked as such, and must not be
misrepresented as being the original software.
3. This notice may not be removed or altered from any source distribution.
```

## Unicode data

```
UNICODE LICENSE V3

COPYRIGHT AND PERMISSION NOTICE

Copyright © 1991-2026 Unicode, Inc.

NOTICE TO USER: Carefully read the following legal agreement. BY
DOWNLOADING, INSTALLING, COPYING OR OTHERWISE USING DATA FILES, AND/OR
SOFTWARE, YOU UNEQUIVOCALLY ACCEPT, AND AGREE TO BE BOUND BY, ALL OF THE
TERMS AND CONDITIONS OF THIS AGREEMENT. IF YOU DO NOT AGREE, DO NOT
DOWNLOAD, INSTALL, COPY, DISTRIBUTE OR USE THE DATA FILES OR SOFTWARE.

Permission is hereby granted, free of charge, to any person obtaining a
copy of data files and any associated documentation (the "Data Files") or
software and any associated documentation (the "Software") to deal in the
Data Files or Software without restriction, including without limitation
the rights to use, copy, modify, merge, publish, distribute, and/or sell
copies of the Data Files or Software, and to permit persons to whom the
Data Files or Software are furnished to do so, provided that either (a)
this copyright and permission notice appear with all copies of the Data
Files or Software, or (b) this copyright and permission notice appear in
associated Documentation.

THE DATA FILES AND SOFTWARE ARE PROVIDED "AS IS", WITHOUT WARRANTY OF ANY
KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF
MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT OF
THIRD PARTY RIGHTS.

IN NO EVENT SHALL THE COPYRIGHT HOLDER OR HOLDERS INCLUDED IN THIS NOTICE
BE LIABLE FOR ANY CLAIM, OR ANY SPECIAL INDIRECT OR CONSEQUENTIAL DAMAGES,
OR ANY DAMAGES WHATSOEVER RESULTING FROM LOSS OF USE, DATA OR PROFITS,
WHETHER IN AN ACTION OF CONTRACT, NEGLIGENCE OR OTHER TORTIOUS ACTION,
ARISING OUT OF OR IN CONNECTION WITH THE USE OR PERFORMANCE OF THE DATA
FILES OR SOFTWARE.

Except as contained in this notice, the name of a copyright holder shall
not be used in advertising or otherwise to promote the sale, use or other
dealings in these Data Files or Software without prior written
authorization of the copyright holder.
```
