// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Simulation.Particles;

namespace Lumora.Core.Components;

// own slot is the emission space. any registered emitter switches off the system's built-in disc emission -xlinka
[ComponentCategory("Rendering/Particles")]
public abstract class ParticleEmitterBase : Component
{
    public readonly SyncRef<ParticleSystem> System = new();

    // particles per second
    public readonly Sync<float> Rate = new();

    // one-shot burst on start
    [OldName("BurstOnStart")]
    public readonly Sync<int> StartBurst = new();

    // blend toward a random direction, 1 = fully random
    [OldName("RandomDirectionWeight")]
    public readonly Sync<float> DirectionRandomness = new();

    private ParticleSystem? _registered;
    private float _accumulator;
    private bool _madeHere;

    // null while unbound
    internal ParticleSimEmitter? SimEmitter { get; set; }

    internal abstract ParticleSimEmitter CreateSimEmitter();

    // toSystemSpace maps this slot's space into the system's sim space
    internal abstract void PushParameters(ParticleSimEmitter emitter, in float4x4 toSystemSpace);

    public override void OnInit()
    {
        base.OnInit();
        Rate.Value = 10f;
        _madeHere = true;
    }

    // OnInit runs wherever the emitter was made, loaded or spawned, and on every peer in the session when it was
    // only a late joiner gets it in the full state without one, and that joiner would fire a burst the others saw
    // ages ago -xlinka
    public override void OnStart()
    {
        base.OnStart();
        // System is our SyncRef and Math is Lumora.Core.Math, both shadowed here so no Clamp/Max, cheers
        if (StartBurst.Value > 0 && _madeHere)
            _accumulator += StartBurst.Value;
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
        _registered?.UnregisterEmitter(this);
        _registered = target;
        _registered?.RegisterEmitter(this);
    }

    public override void OnDestroy()
    {
        _registered?.UnregisterEmitter(this);
        _registered = null;
        base.OnDestroy();
    }

    // fractional remainder carries, so rate 0.5 emits one every other second, not zero forever
    public int ConsumeEmissionCount(float dt)
    {
        if (!Enabled || Slot?.IsActive != true)
        {
            _accumulator = 0f;
            return 0;
        }
        float rate = Rate.Value;
        if (rate > 0f)
            _accumulator += rate * dt;
        int count = (int)_accumulator;
        _accumulator -= count;
        return count;
    }
}
