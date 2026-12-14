// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Godot;
using Lumora.Core;
using Lumora.Core.Components;

namespace Lumora.Godot.Hooks;

// restore the winning skys ambient settings when this world-level override is removed - xlinka
[ImplementableHook(typeof(AmbientLight))]
public sealed class AmbientLightHook : ComponentHook<AmbientLight>
{
    private bool _claimed;

    public static IHook<AmbientLight> Constructor() => new AmbientLightHook();

    public override void Initialize()
    {
        base.Initialize();
        ApplyChanges();
    }

    public override void ApplyChanges()
    {
        if (Owner == null)
            return;
        // all nine at zero is a source that measured nothing yet (a probe still filming, a sky picture still loading),
        // so while a sky is up its own ambient stays instead of a flat black one - xlinka
        bool unmeasured = Owner.Harmonics.Value == default(Lumora.Core.Math.SphericalHarmonicsL2) && Skybox.ActiveIn(Owner.World) != null;
        if (Owner.IsActiveAmbient && Owner.Enabled && Owner.Slot?.IsActive == true && !unmeasured)
        {
            var light = Owner.AverageLight;
            _claimed = true;
            SkyEnvironment.AmbientClaimed(this, Owner.World, new Color(light.x, light.y, light.z), attachedNode);
        }
        else if (_claimed)
        {
            _claimed = false;
            SkyEnvironment.AmbientReleased(this);
        }
    }

    public override void Destroy(bool destroyingWorld)
    {
        SkyEnvironment.AmbientReleased(this);
        _claimed = false;
        base.Destroy(destroyingWorld);
    }
}
