// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Components.Interaction;

[ComponentCategory("Interaction/Tools")]
public sealed class ScriptedTool : ToolItem
{
    public readonly Sync<bool> UsesBeam;
    public readonly Sync<bool> ClaimsSecondary;
    public readonly Sync<bool> UsableWhileHolding;

    // args: tool, secondary, down
    public event Action<ScriptedTool, bool, bool>? Pressed;

    public ScriptedTool()
    {
        UsesBeam = new Sync<bool>(this, true);
        ClaimsSecondary = new Sync<bool>(this, true);
        UsableWhileHolding = new Sync<bool>(this, false);
    }

    public override bool UsesLaser => UsesBeam.Value;

    public override bool UsesSecondary => ClaimsSecondary.Value;

    public override bool CanUseWhenHolding => UsableWhileHolding.Value;

    public override bool OnPrimaryPress() => Tell(secondary: false, down: true);

    public override bool OnPrimaryRelease() => Tell(secondary: false, down: false);

    public override bool OnSecondaryPress() => Tell(secondary: true, down: true);

    public override bool OnSecondaryRelease() => Tell(secondary: true, down: false);

    // claiming the press stops the hand also acting on what the beam is over
    private bool Tell(bool secondary, bool down)
    {
        if (IsDestroyed || !Enabled.Value)
            return false;
        try
        {
            Pressed?.Invoke(this, secondary, down);
        }
        catch (Exception ex)
        {
            Logging.Logger.Error($"ScriptedTool on {ParentHierarchyToString()}: a listener threw: {ex.Message}");
        }
        return true;
    }
}
