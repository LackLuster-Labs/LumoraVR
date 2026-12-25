// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Godot;
using Lumora.Core;
using Lumora.Core.Components;
using Lumora.Core.Math;

namespace Lumora.Godot.Hooks;

// a zone's values and layer kept on the main thread for WorldLook and the PostProcessingEffect beside it. the place
// comes from the slot's node every time it is asked, a zone riding something keeps up without a change - xlinka
[ImplementableHook(typeof(PostProcessingZone))]
public sealed class PostProcessingZoneHook : ComponentHook<PostProcessingZone>
{
    public readonly PostLookLayer Layer = new();

    public int Priority { get; private set; }
    public ulong Order { get; private set; }

    private PostProcessingZoneShape _shape;
    private float3 _size;
    private float _radius;
    private float _blend;
    private float _weight;
    private bool _present;
    private bool _personal;
    private bool _live;
    private World? _world;
    private Slot? _slot;

    public static IHook<PostProcessingZone> Constructor() => new PostProcessingZoneHook();

    public override void Initialize()
    {
        base.Initialize();
        ApplyChanges();
    }

    public override void ApplyChanges()
    {
        if (Owner == null)
            return;
        _world = Owner.World;
        _slot = Owner.Slot;
        _shape = Owner.Shape.Value;
        _size = Owner.Size.Value;
        _radius = Owner.Radius.Value;
        _blend = Owner.BlendDistance.Value;
        _weight = Owner.Weight.Value;
        Priority = Owner.Priority.Value;
        Order = Owner.ReferenceID.RawValue;
        _present = Owner.Enabled && Owner.Slot?.IsActive == true;
        _personal = WorldEffectRules.IsPersonal(Owner);
        Recheck();
        Layer.Clear();
        Owner.Contribute(Layer);
        WorldLook.ZoneChanged(_world, this, true, attachedNode);
        PokeEffects();
    }

    public override void Destroy(bool destroyingWorld)
    {
        WorldLook.ZoneChanged(_world, this, false, attachedNode);
        _live = false;
        if (!destroyingWorld)
            PokeEffects();
        _world = null;
        _slot = null;
        base.Destroy(destroyingWorld);
    }

    // the world's switch for people's own effects moved
    internal void Recheck() => _live = _present && (!_personal || WorldEffectRules.AllowsPeoples(_world));

    // 0 to 1, world space
    public float InfluenceAt(float3 point)
    {
        var node = attachedNode;
        if (!_live || node == null || !GodotObject.IsInstanceValid(node) || !node.IsInsideTree())
            return 0f;
        var transform = node.GlobalTransform;
        var scale = transform.Basis.Scale;
        var turn = transform.Basis.GetRotationQuaternion();
        return PostLookResolver.Influence(_shape, _size, _radius, _blend, _weight,
            new float3(transform.Origin.X, transform.Origin.Y, transform.Origin.Z),
            new floatQ(turn.X, turn.Y, turn.Z, turn.W),
            new float3(scale.X, scale.Y, scale.Z), point);
    }

    // a PostProcessingEffect on this slot reads this zone when it changes
    private void PokeEffects()
    {
        var slot = _slot;
        if (slot == null || slot.IsDestroyed)
            return;
        var components = slot.Components;
        for (int i = 0; i < components.Count; i++)
        {
            if (components[i] is PostProcessingEffect { IsDestroyed: false } effect)
                effect.MarkChangeDirty();
        }
    }
}
