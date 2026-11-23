// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Interaction;

// nearest enabled one above a surface wins so AllowPaint inside a refused branch reopens it
// tooling rule, stops the tool, never code writing a material -xlinka
[ComponentCategory("Interaction/Tools")]
[SingleInstancePerSlot]
public sealed class MaterialPaintPolicy : Component
{
    public readonly Sync<bool> AllowPaint;

    public MaterialPaintPolicy()
    {
        AllowPaint = new Sync<bool>(this, false);
    }

    public static bool Allows(Slot? slot)
    {
        var policy = slot?.GetComponentInParents<MaterialPaintPolicy>(p => p.Enabled.Value);
        return policy == null || policy.AllowPaint.Value;
    }
}
