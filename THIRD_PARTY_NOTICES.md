# Third-Party Notices

Third-party source code included in this repository, and the terms it is used under. Libraries pulled in as NuGet packages carry their own license files and are not listed here, except Bouncy Castle at the end.

## Steamworks.NET

[ThirdParty/Steamworks](ThirdParty/Steamworks) contains the unmodified runtime source from [Steamworks.NET 2024.8.0](https://github.com/rlabrecque/Steamworks.NET/tree/a2fc889ab2672981ec3e6225d551d86ce6923121), commit `a2fc889ab2672981ec3e6225d551d86ce6923121`.
Copyright 2013-2022 Riley Labrecque. Used under the [MIT license](ThirdParty/Steamworks/LICENSE.txt).
The local project builds portable Mac bindings. Mac builds use Valve's native Steam library bundled with the same release.

[ThirdParty/SteamworksFrame](ThirdParty/SteamworksFrame) contains the unmodified runtime source from [Steamworks.NET 2025.165.0](https://github.com/rlabrecque/Steamworks.NET/tree/ea51b029a5dbcb47a99d3c1fac930b811672ed32), commit `ea51b029a5dbcb47a99d3c1fac930b811672ed32`, under the same [MIT license](ThirdParty/SteamworksFrame/LICENSE.txt). Linux ARM64 builds use these bindings with Steamworks SDK 1.65.

## Unidot humanoid conversion

[UnityHumanoidTables.cs](LumoraCore/Source/Assets/Interop/Unity/Avatars/UnityHumanoidTables.cs) and [UnityHumanoidPose.cs](LumoraCore/Source/Assets/Interop/Unity/Animation/UnityHumanoidPose.cs) adapt the tables and humanoid conversion in [Unidot](https://github.com/V-Sekai/unidot_importer/tree/main/humanoid).
Copyright 2023-present Lyuma and contributors; Copyright 2022-2023 lox9973.
These portions remain under the Apache License, Version 2.0; see [the full license](ThirdParty/Unidot-Apache-2.0.txt).
Lumora's modifications port the conversion to C#, add sparse animation coverage, and sample it at runtime.

The reference skeleton data in `UnityHumanoidTables.cs` also derives from Godot Engine's `SkeletonProfileHumanoid` (Godot 4.5), under the MIT license:

```
Copyright (c) 2014-present Godot Engine contributors.
Copyright (c) 2007-2014 Juan Linietsky, Ariel Manzur.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE.
```

## Art-Net

`LumoraCore/Source/Networking/ArtNet/` implements the Art-Net 4 protocol from its published specification, with no third-party code.
Art-Net™ Designed by and Copyright Artistic Licence.

## RNNoise

Voice noise suppression in `LumoraAudio/Source/Denoise/` is based on RNNoise (https://gitlab.xiph.org/xiph/rnnoise), including its model weights, and is used under the BSD 3-Clause License:

```
Copyright (c) 2007-2017, 2024 Jean-Marc Valin
Copyright (c) 2023 Amazon
Copyright (c) 2017, Mozilla
Copyright (c) 2005-2017, Xiph.Org Foundation
Copyright (c) 2003-2004, Mark Borgerding

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions
are met:

- Redistributions of source code must retain the above copyright
notice, this list of conditions and the following disclaimer.

- Redistributions in binary form must reproduce the above copyright
notice, this list of conditions and the following disclaimer in the
documentation and/or other materials provided with the distribution.

- Neither the name of the Xiph.Org Foundation nor the names of its
contributors may be used to endorse or promote products derived from
this software without specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS
``AS IS'' AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT
LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR
A PARTICULAR PURPOSE ARE DISCLAIMED.  IN NO EVENT SHALL THE FOUNDATION
OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL,
SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT
LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE,
DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY
THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT
(INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE
OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
```

## crunch

[CrnTranscoder.cs](LumoraCore/Source/Assets/Images/Codecs/CrnTranscoder.cs) is a C# port of the transcoding half of `crn_decomp.h` from crunch (https://github.com/Unity-Technologies/crunch), limited to BC1 and BC3. It is an altered version of the original and is used under the zlib license:

```
Copyright (c) 2010-2016 Richard Geldreich, Jr. and Binomial LLC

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

## OpenEXR

The EXR reader in `LumoraCore/Source/Assets/Images/Codecs/` (`ExrDecoder.cs`, `ExrHuffman.cs`, `ExrPiz.cs`, `ExrBlocks.cs`, `ExrDwa.cs`) reimplements in C# the decoding algorithms of the [OpenEXR](https://github.com/AcademySoftwareFoundation/openexr) reference library: the PIZ wavelet and Huffman coder, PXR24, B44 and DWA. It is written to give the same pixels. `ExrWriter.cs` writes the plain ZIP form. These portions are used under the BSD 3-Clause License:

```
Copyright (c) Contributors to the OpenEXR Project. All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are met:

1. Redistributions of source code must retain the above copyright notice,
this list of conditions and the following disclaimer.

2. Redistributions in binary form must reproduce the above copyright notice,
this list of conditions and the following disclaimer in the documentation
and/or other materials provided with the distribution.

3. Neither the name of the copyright holder nor the names of its
contributors may be used to endorse or promote products derived from this
software without specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS"
AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE
IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE
ARE DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT HOLDER OR CONTRIBUTORS BE
LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR
CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF
SUBSTITUTE GOODS OR SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS
INTERRUPTION) HOWEVER CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN
CONTRACT, STRICT LIABILITY, OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE)
ARISING IN ANY WAY OUT OF THE USE OF THIS SOFTWARE, EVEN IF ADVISED OF THE
POSSIBILITY OF SUCH DAMAGE.
```

The Radiance reader (`RadianceRowDecoder.cs`) is written from the format's published description, with no third-party code.

## Poiyomi Toon Shader

The shaders in `LumoraGodot/Shaders/Poiyomi/` and the shader generation in `LumoraCore/Source/Assets/Poiyomi/` derive from Poiyomi Toon Shader 10.0.24.
Copyright (c) 2026 Poiyomi Labs.
These portions remain under the MIT License; see [the full license](LumoraGodot/Shaders/Poiyomi/LICENSE.txt).
Lumora's port to Godot and its changes are under the LumoraVR Source Available License.

Poiyomi Toon Shader carries code from others, each under MIT, with its notice kept where the code sits: wraikny (`Core/PoiHelpers.gdshaderinc`), mmikk (`Core/PoiStochastic.gdshaderinc`), orels1 (`Modules/PoiReflections.gdshaderinc`), yoship1639's UniToon (`Modules/PoiNormalCorrect.gdshaderinc`), and Unity's `Skybox-Cubed.shader` (`Modules/PoiCubemap.gdshaderinc`).

The 2nd pass and Lil Fur parts derive from Poiyomi Toon Two Pass and Poiyomi Toon + Lil Fur 10.0.32, same copyright and license. The fur in them is lilxyzw's from lilToon, MIT, see [its license](LumoraGodot/Shaders/Poiyomi/ThirdPartyLicenses/LIL_LICENSE.txt).

## Xiexe's Unity Shaders

`LumoraGodot/Shaders/Xiexe_Core.gdshaderinc`, the `Mat_Xiexe` shaders and `ToonExtendedMaterial.cs` derive from XSToon.
Copyright (c) 2019 Xiexe.
These portions remain under the MIT License; see [the full license](ThirdParty/Xiexe-MIT.txt).
Lumora's port to Godot and its changes are under the LumoraVR Source Available License.

## Unity built-in shaders

`LumoraGodot/Shaders/PBS_Metallic_Core.gdshaderinc`, `PBS_Specular_Core.gdshaderinc`, `PBS_Specular_Light.gdshaderinc` and `Mat_PBS_Specular.gdshader` derive from Unity's built-in Standard shader.
Copyright (c) 2016 Unity Technologies.
These portions remain under the MIT License; see [the full license](ThirdParty/Unity-Built-in-Shaders-MIT.txt).
Lumora's port to Godot and its changes are under the LumoraVR Source Available License.

## LiteNetLib

`ThirdParty/LiteNetLib/` is LiteNetLib 2.0.2 (https://github.com/RevenantX/LiteNetLib, commit 90595d2ee804aaafce8a59d748fa339c362abf47, the commit the 2.0.2 package was built from), built from source.
Copyright (c) 2025 Ruslan Pyrch.
It remains under the MIT License; see [the full license](ThirdParty/LiteNetLib/LICENSE.txt).
Lumora's changes: a wider reliable window on the channels a manager names (`NetConstants.WideWindowSize`, `NetManager.WideChannels`) and its own `ProtocolId`.

## Bouncy Castle

`LumoraNexus/Source/Security/` uses the BouncyCastle.Cryptography 2.7.0 NuGet package (https://github.com/bcgit/bc-csharp, commit 4007498b13582d90ee1eda5d9920c324428b98b3) for P-256 keys and signatures in managed code, where the platform's crypto library has none. It is used unmodified, under the MIT License:

```
Copyright (c) 2000-2026 The Legion of the Bouncy Castle Inc. (https://www.bouncycastle.org).
Permission is hereby granted, free of charge, to any person obtaining a copy of this software and
associated documentation files (the "Software"), to deal in the Software without restriction,
including without limitation the rights to use, copy, modify, merge, publish, distribute,
sub license, and/or sell copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions: The above copyright notice and this
permission notice shall be included in all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT
NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND
NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM,
DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT
OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
```

## FFmpeg

Screen sharing (`LumoraCore/Source/Casting/`) encodes and decodes H.264 with FFmpeg (https://ffmpeg.org), loaded at run time from its own shared libraries in `data_*/ffmpeg` (`avcodec`, `avutil`, `swscale`, `swresample`). Windows and Linux use the BtbN FFmpeg-Builds `lgpl-shared` build of the FFmpeg 8.1 release branch (https://github.com/BtbN/FFmpeg-Builds). macOS builds FFmpeg 8.1.3 from pinned upstream source. Both builds exclude GPL parts and libx264.
FFmpeg is copyright the FFmpeg developers and is used unmodified under the GNU Lesser General Public License; the version and full text ship next to the libraries as `LICENSE-ffmpeg.txt`, and `SOURCE-ffmpeg.txt` names the exact build, its build scripts and the FFmpeg source it was built from.
The libraries are plain files next to the game, never linked into it, so they can be swapped for any compatible build of the same major version.
The Windows and Linux builds include Cisco's OpenH264 (https://github.com/cisco/openh264), built from source, under the BSD 2-Clause License, as the software encoder used when no hardware encoder opens.
LumoraCore reaches the libraries through the FFmpeg.AutoGen NuGet package, which carries its own MIT license.

## libVLC on Linux

Video playback on Linux uses libVLC (https://www.videolan.org/vlc/libvlc.html) from unmodified Debian packages: the bullseye build of VLC 3.0.23, plus the RTSP module and the LIVE555 Streaming Media libraries (http://www.live555.com/liveMedia/) from Debian buster, as later Debian releases build VLC without it. `ThirdParty/LibVlc/libvlc_linux.py` assembles them into `data_*/libvlc/linux-x64` from the packages pinned by version and SHA-256 in `ThirdParty/LibVlc/libvlc_linux.lock.json`.
libVLC and the VLC modules are copyright VideoLAN and the VLC authors and are used under the GNU Lesser General Public License, version 2.1 or later. LIVE555 is copyright Live Networks, Inc. and is used under the GNU Lesser General Public License, version 3 or later. Every other library in the bundle keeps its own license.
Each package's Debian copyright file ships in `data_*/libvlc/linux-x64/licenses`, together with the license texts those files refer to, and `SOURCE-libvlc.txt` there lists every package and version, whose source is in the Debian archive.
The libraries are plain files next to the game, loaded at run time and never linked into it, so they can be swapped for any compatible build.
Subtitle rendering includes libass under the ISC license and DejaVu Sans regular and bold fonts under the Bitstream Vera license, with the DejaVu changes in the public domain. Their full notices ship as `licenses/libass9.copyright` and `licenses/fonts-dejavu-core.copyright` in the Linux bundle.

## macOS native dependencies

Video playback uses the libraries and plugins from VideoLAN's VLC 3.0.23 macOS distribution (https://download.videolan.org/pub/videolan/vlc/3.0.23/macosx/). Bundled notices and source locations ship under `libvlc/osx-*/licenses`. Library install names are changed to relative paths and the binaries are signed ad hoc when staged.

Model import uses Assimp 6.0.4 (https://github.com/assimp/assimp), built against Apple's system C++ runtime. Its license and exact source revision ship under `licenses/assimp`.
