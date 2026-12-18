// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Assets;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Components.UI;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components.Interaction;

[ComponentCategory("Interaction/Tools")]
public sealed class LightTool : EquippableTool
{
    private const float MinRange = 0.5f;
    private const float MaxRange = 60f;
    private const float MaxIntensity = 4f;
    // minimum for the press-time hand-to-lamp distance (the drag unit). without it a lamp placed right under the hand
    // turns every mm of drift into a huge multiplier
    private const float MinDragReference = 0.2f;

    public readonly Sync<LightType> Kind = new();
    public readonly Sync<color> Tint = new();
    public readonly Sync<float> Intensity = new();
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Range = new();
    public readonly Sync<ShadowType> Shadows = new();
    // keeps the model it came with, nothing gets built over it. set on tools that brought their own look in
    public readonly Sync<bool> OwnLook = new();

    // in-progress press state, local on purpose, replicating a half-finished lamp size would fight the owners own writes
    private Light? _placing;
    private float3 _placedAt;
    private float _dragReference;

    protected override colorHDR VisualTint => new(1f, 0.85f, 0.35f, 1f);

    protected override bool KeepsOwnLook => OwnLook.Value;

    public override void OnInit()
    {
        base.OnInit();
        EquipName.Value = "Light Tool";
        Kind.Value = LightType.Point;
        Tint.Value = new color(1.00f, 0.72f, 0.42f, 1f);
        Intensity.Value = 3.2f;
        Range.Value = 6f;
        Shadows.Value = ShadowType.Soft;
    }

    // not "Bulb", the scratch space touch console already has one and a second slot by that name breaks anything that
    // finds it by name -xlinka
    protected override void BuildVisualExtras(Slot visual)
    {
        EnsureBead(visual, "Tool Bulb", float3.Up * 0.055f, 0.014f, VisualTint);
    }

    public override bool OnPrimaryPress()
    {
        if (EditingBlocked || SpawnBlocked || !TryGetAim(out var aim))
            return false;

        var parent = World?.RootSlot;
        if (parent == null)
            return false;

        var kind = Kind.Value;
        var slot = TryAddSlot(parent, kind + " Light");
        if (slot == null)
            return false;

        Light? light = null;
        bool built = Guarded(() =>
        {
            // lamp sits off the surface, a point light flush on the floor lights half a sphere of nothing
            slot.GlobalRotation = AlignUpTo(aim.Normal);
            slot.GlobalPosition = aim.Point + aim.Normal * 0.3f;
            if (kind != LightType.Point)
            {
                // a spot flat on its mount lights the mount, aim it back down the placing beam
                slot.GlobalRotation = AlignUpTo(-aim.Direction);
            }

            light = slot.AttachComponent<Light>();
            light.Type.Value = kind;
            light.LightColor.Value = Tint.Value;
            light.Intensity.Value = Intensity.Value;
            light.Shadows.Value = Shadows.Value;
            if (kind != LightType.Directional)
            {
                light.Range.Value = Range.Value;
                light.SpotAngle.Value = 32f;
                // the shadow fades past 10 m so a 6 m lamp's shadow map isn't paid for from across the world, the light
                // itself stays lit at any distance
                light.ShadowFadeDistance.Value = 10f;
            }

            var bulb = slot.AddSlot("Bulb");
            var mesh = bulb.AttachComponent<SphereMesh>();
            mesh.Radius.Value = 0.06f;
            mesh.Segments.Value = 16;
            mesh.Rings.Value = 10;
            var material = bulb.AttachComponent<UnlitMaterial>();
            material.BaseColor.Value = new colorHDR(Tint.Value.r, Tint.Value.g, Tint.Value.b, 1f);
            material.UseVertexColor.Value = false;
            var renderer = bulb.AttachComponent<MeshRenderer>();
            renderer.Mesh.Target = mesh;
            renderer.Material.Target = material;
            renderer.ShadowCastMode.Value = ShadowCastMode.Off;

            slot.AttachComponent<SphereCollider>().Radius.Value = 0.06f;
            slot.AttachComponent<Grabbable>();
        });

        if (!built)
        {
            Guarded(() => slot.Destroy());
            return false;
        }

        _placing = light;
        _placedAt = slot.GlobalPosition;
        // hand distance when the lamp landed IS the drag unit so the range stays as authored till the hand moves
        // a fixed anchor collapses the range the moment you press -xlinka
        _dragReference = MathF.Max(MinDragReference, float3.Distance(Tip, _placedAt));
        RecordUndo(SlotExistenceUndoBatch.Created(World, new[] { slot }, UndoLocale.SpawnLight));
        return true;
    }

    public override bool OnPrimaryHold()
    {
        var light = _placing;
        if (light == null || light.IsDestroyed)
        {
            _placing = null;
            return false;
        }

        float scale = float3.Distance(Tip, _placedAt) / _dragReference;
        Guarded(() =>
        {
            if (light.Type.Value == LightType.Directional)
                light.Intensity.Value = System.Math.Clamp(Intensity.Value * scale, 0.02f, MaxIntensity);
            else
                light.Range.Value = System.Math.Clamp(Range.Value * scale, MinRange, MaxRange);
        });
        return true;
    }

    public override bool OnPrimaryRelease()
    {
        bool had = _placing != null;
        _placing = null;
        return had;
    }

    public override void OnUnequipped()
    {
        base.OnUnequipped();
        _placing = null;
    }

    public override void PopulateToolActions(ContextMenuPage page, ContextMenuContext context)
    {
        foreach (var kind in Enum.GetValues<LightType>())
        {
            var pick = kind;
            page.AddItem(new ContextMenuItem
            {
                Label = ToolMenuLocale.Light(kind).Resolve(),
                Hint = (kind switch
                {
                    LightType.Directional => RingHints.LightDirectional,
                    LightType.Spot => RingHints.LightSpot,
                    _ => RingHints.LightPoint,
                }).Resolve(),
                Colour = kind switch
                {
                    LightType.Directional => RingColour.LightDirectional,
                    LightType.Spot => RingColour.LightSpot,
                    _ => RingColour.LightPoint,
                },
                FillColor = Kind.Value == kind ? ActiveFill : ItemFill,
                IsToggle = true,
                IsChoice = true,
                IsToggled = Kind.Value == kind,
                OnPressed = _ => { if (!IsDestroyed) Kind.Value = pick; },
            });
        }

        page.AddItem(new ContextMenuItem
        {
            Label = ToolMenuLocale.Shadows(Shadows.Value).Resolve(),
            Hint = RingHints.Shadows.Resolve(),
            Colour = RingColour.Shadows,
            FillColor = ItemFill,
            OnPressed = _ =>
            {
                if (IsDestroyed)
                    return;
                var values = Enum.GetValues<ShadowType>();
                Shadows.Value = values[((int)Shadows.Value + 1) % values.Length];
            },
        });
    }
}
