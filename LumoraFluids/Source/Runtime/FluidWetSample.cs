// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Fluids;

// positions in the part bone's space. volume in m3, summed over the particle frames -xlinka
public readonly record struct FluidWetSample(int Person, int Part, float3 Local, float3 Normal, int Contacts, float Volume, int FrameSubstance);
