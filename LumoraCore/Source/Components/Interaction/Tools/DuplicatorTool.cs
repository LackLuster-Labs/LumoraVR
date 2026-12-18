// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.UI;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Interaction;

[ComponentCategory("Interaction/Tools")]
public sealed class DuplicatorTool : EquippableTool
{
    private const float MinOffset = 0.05f;
    private const float MaxOffset = 5f;
    private const float DefaultOffset = 0.25f;

    public readonly Sync<bool> OffsetCopy = new();

    protected override colorHDR VisualTint => new(0.55f, 1f, 0.75f, 1f);

    public override void OnInit()
    {
        base.OnInit();
        EquipName.Value = "Duplicator";
        OffsetCopy.Value = true;
    }

    protected override void BuildVisualExtras(Slot visual)
    {
        EnsureBead(visual, "Bead A", new float3(-0.012f, 0.05f, 0f), 0.009f, VisualTint);
        EnsureBead(visual, "Bead B", new float3(0.012f, 0.05f, 0f), 0.009f, new colorHDR(1f, 0.95f, 0.4f, 1f));
    }

    public override bool OnPrimaryPress()
    {
        if (EditingBlocked || !TryGetAim(out var aim))
            return false;

        var source = ResolveObjectRoot(aim.HitSlot);
        if (source == null || IsOffLimits(source) || Security.ItemSeals.RefusesHere(source, Security.SealRule.SaveCopy))
            return false;
        // the copy is its maker's own, and an own object saves freely
        if (PublishedWorldCopies.RefusesObject(source, World?.LocalUser, out var copyRefusal))
        {
            ToolNotice.Say(World, PublishedWorldCopies.RefusedShort.Resolve(), copyRefusal ?? string.Empty);
            return false;
        }

        var parent = source.Parent ?? World?.RootSlot;
        if (parent == null)
            return false;

        var copy = TryDuplicate(source, parent);
        if (copy == null)
            return false;

        if (OffsetCopy.Value)
        {
            // offset the copy along the surface normal by the source's size so it lands next to the original, not inside it
            float offset = OffsetFor(source, aim.Normal);
            var placed = copy;
            Guarded(() => placed.GlobalPosition += aim.Normal * offset);
        }

        RecordUndo(SlotExistenceUndoBatch.Created(World, new[] { copy }, UndoLocale.Duplicate));
        return true;
    }

    private static float OffsetFor(Slot source, float3 normal)
    {
        if (!SlotBoundsHelper.TryComputeWorldBounds(source, out var bounds))
            return DefaultOffset;

        var size = bounds.Size;
        float span = MathF.Abs(size.x * normal.x) + MathF.Abs(size.y * normal.y) + MathF.Abs(size.z * normal.z);
        return System.Math.Clamp(span, MinOffset, MaxOffset);
    }

    public override void PopulateToolActions(ContextMenuPage page, ContextMenuContext context)
    {
        page.AddItem(new ContextMenuItem
        {
            Label = (OffsetCopy.Value ? ToolMenuLocale.PlaceBeside : ToolMenuLocale.PlaceInPlace).Resolve(),
            Hint = (OffsetCopy.Value ? RingHints.PlaceBeside : RingHints.PlaceInPlace).Resolve(),
            Colour = RingColour.Place,
            IconPath = "restore",
            FillColor = OffsetCopy.Value ? ActiveFill : ItemFill,
            OnPressed = _ => { if (!IsDestroyed) OffsetCopy.Value = !OffsetCopy.Value; },
        });
    }
}
