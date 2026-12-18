// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Components.Scripting;
using Lumora.Core.Components.UI;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Security;

namespace Lumora.Core.Components.Interaction;

// aims at whats drawn not colliders, the target pieces have none yet so the laser passes through them
// no mesh collider on a skinned mesh, it would stay in rest pose while the mesh moves -xlinka
[ComponentCategory("Interaction/Tools")]
public sealed class MeshColliderTool : EquippableTool
{
    private const float FlashSeconds = 0.5f;
    private static readonly color AddedFlash = new(0.2f, 1f, 0.2f, 1f);
    private static readonly color RemovedFlash = new(1f, 0.25f, 0.2f, 1f);

    public readonly Sync<bool> WholeObject = new();
    public readonly Sync<bool> StopsPeople = new();

    protected override colorHDR VisualTint => new(0.45f, 0.75f, 1f, 1f);

    public override void OnInit()
    {
        base.OnInit();
        EquipName.Value = "Mesh Collider Tool";
    }

    protected override void BuildVisualExtras(Slot visual)
    {
        EnsureBead(visual, "Bead", float3.Up * 0.05f, 0.012f, new colorHDR(0.2f, 1f, 0.2f, 1f));
    }

    public override bool OnPrimaryPress() => Apply(adding: true);

    public override bool OnSecondaryPress() => Apply(adding: false);

    private bool Apply(bool adding)
    {
        if (EditingBlocked || DrawnUnderBeam(skinned: false) is not MeshRenderer hit || hit.Slot == null)
            return false;
        var scope = WholeObject.Value ? ItemSeals.ObjectRootOf(hit.Slot) ?? hit.Slot : hit.Slot;
        if (IsOffLimits(scope) || ItemSeals.RefusesHere(scope, SealRule.Inspect))
            return false;

        var changed = new List<MeshRenderer>();
        using (BeginUndoBatch(adding ? UndoLocale.AddMeshColliders : UndoLocale.RemoveMeshColliders))
        {
            if (WholeObject.Value)
            {
                foreach (var piece in new List<MeshRenderer>(scope.GetComponentsInChildren<MeshRenderer>()))
                {
                    if (!piece.Slot.IsLocalElement && piece.Slot.ActiveUserRoot == null && (adding ? Add(piece) : Remove(piece)))
                        changed.Add(piece);
                }
            }
            else if (adding ? Add(hit) : Remove(hit))
            {
                changed.Add(hit);
            }
        }
        if (changed.Count == 0)
            return false;
        ScriptDrawingLayer.For(World!).AddFlash(changed, adding ? AddedFlash : RemovedFlash, FlashSeconds);
        return true;
    }

    private bool Add(MeshRenderer piece)
    {
        if (!MeshColliders.Fit(piece, StopsPeople.Value, UndoLocale.AddMeshColliders, out var undo))
            return false;
        RecordUndo(undo);
        return true;
    }

    private bool Remove(MeshRenderer piece)
    {
        bool any = false;
        foreach (var existing in new List<MeshCollider>(piece.Slot.GetComponents<MeshCollider>()))
        {
            if (!Guarded(() => RecordUndo(ComponentExistenceUndoBatch.CreateDestroy(existing))))
                continue;
            any = true;
        }
        return any;
    }

    public override void PopulateToolActions(ContextMenuPage page, ContextMenuContext context)
    {
        page.AddItem(new ContextMenuItem
        {
            Label = (WholeObject.Value
                ? LocaleText.Keyed("Tools.MeshCollider.Scope.Object", "Apply To: Whole Object")
                : LocaleText.Keyed("Tools.MeshCollider.Scope.Piece", "Apply To: Piece")).Resolve(),
            Hint = (WholeObject.Value ? RingHints.ColliderObject : RingHints.ColliderPiece).Resolve(),
            Colour = RingColour.ApplyTo,
            IconPath = WholeObject.Value ? "package" : "maximize",
            FillColor = WholeObject.Value ? ActiveFill : ItemFill,
            OnPressed = _ => { if (!IsDestroyed) WholeObject.Value = !WholeObject.Value; },
        });
        page.AddItem(new ContextMenuItem
        {
            Label = (StopsPeople.Value
                ? LocaleText.Keyed("Tools.MeshCollider.Stops.On", "Stops People: On")
                : LocaleText.Keyed("Tools.MeshCollider.Stops.Off", "Stops People: Off")).Resolve(),
            Word = LocaleText.Keyed("Tools.MeshCollider.Stops", "Stops People").Resolve(),
            Hint = RingHints.StopsPeople.Resolve(),
            Colour = RingColour.StopsPeople,
            IconPath = "shield",
            FillColor = StopsPeople.Value ? ActiveFill : ItemFill,
            IsToggle = true,
            IsToggled = StopsPeople.Value,
            OnPressed = _ => { if (!IsDestroyed) StopsPeople.Value = !StopsPeople.Value; },
        });
    }
}
