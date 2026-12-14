// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Shading;

// on an output nodes input, whatever feeds it is computed per vertex not per pixel
[AttributeUsage(AttributeTargets.Parameter, Inherited = false)]
public sealed class VertexStageAttribute : Attribute
{
}
