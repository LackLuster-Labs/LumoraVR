// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components;

[ComponentCategory("Assets/Textures")]
public class PhotoDetails : Component
{
    public readonly Sync<string> TakenBy = new();
    public readonly Sync<string> TakenById = new();
    // UTC, ISO 8601
    public readonly Sync<string> TakenAt = new();
    public readonly Sync<string> WorldName = new();
    public readonly Sync<string> Camera = new();
    public readonly Sync<float3> Position = new();
    public readonly Sync<floatQ> Rotation = new();
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> FieldOfView = new();
    public readonly SyncFieldList<string> People = new();
}
