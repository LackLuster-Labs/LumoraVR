// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Simulation.Particles;

namespace Lumora.Core.Components;

// registration order decides pipeline order within a phase -xlinka
[ComponentCategory("Rendering/Particles")]
public abstract class ParticleModuleBase : Component
{
    public readonly SyncRef<ParticleSystem> System = new();

    private ParticleSystem? _registered;

    // null while unbound
    internal ParticleSimModule? SimModule { get; set; }

    // keep false, the envelope reads each sim modules LookRole and yields per channel. true switches the whole
    // envelope off and a colour module drops the systems size to the 1 m placeholder, which is shit -xlinka
    internal virtual bool OverridesAppearance => false;

    internal virtual bool RequiresRotationSimulation => false;

    // true when rotation needs no per-frame integration, e.g. a birth-time roll. renderer must honour rotations
    // either way, or a static roll gets computed then dropped at draw time -xlinka
    internal virtual bool ProducesRotation => RequiresRotationSimulation;

    internal abstract ParticleSimModule CreateSimModule();

    internal abstract void PushParameters(ParticleSimModule module);

    public override void OnStart()
    {
        base.OnStart();
        Reregister();
    }

    public override void OnChanges()
    {
        base.OnChanges();
        Reregister();
    }

    private void Reregister()
    {
        var target = System.Target;
        if (ReferenceEquals(target, _registered))
            return;
        _registered?.UnregisterModule(this);
        _registered = target;
        _registered?.RegisterModule(this);
    }

    public override void OnDestroy()
    {
        _registered?.UnregisterModule(this);
        _registered = null;
        base.OnDestroy();
    }
}
