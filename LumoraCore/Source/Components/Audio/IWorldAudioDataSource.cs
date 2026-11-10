// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Audio;

namespace Lumora.Core.Components.Audio;

// marker for what an AudioOutput may point at, the mixer contract is IAudioDataSource
// stops a SyncRef<Component> pointing at a mesh renderer and silently doing nothing -xlinka
public interface IWorldAudioDataSource : IAudioDataSource
{
}
