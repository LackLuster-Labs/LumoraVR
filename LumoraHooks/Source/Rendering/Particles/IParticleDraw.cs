// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components;
using LumoraParticleSystem = Lumora.Core.Components.ParticleSystem;

namespace Lumora.Godot.Hooks.Particles;

internal interface IParticleDraw : IDisposable
{
    ParticleRendererBase Renderer { get; }

    void ApplyLodRange(in LodVisibilityRange range);

    void Update(LumoraParticleSystem system, bool systemVisible, in ParticleDrawSpace space, in ParticleView view, int queue, int index);

    // the material and its shader set up while hidden, a world loading in the background compiles them before it shows.
    // false while its mesh is still arriving - xlinka
    bool Prime(LumoraParticleSystem system, in ParticleDrawSpace space, int queue, int index);
}
