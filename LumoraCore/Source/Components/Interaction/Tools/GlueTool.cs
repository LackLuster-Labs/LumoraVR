// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.UI;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Interaction;

[ComponentCategory("Interaction/Tools")]
public sealed partial class GlueTool : EquippableTool
{
    private static readonly colorHDR IdleTint = new(0.55f, 0.9f, 0.6f, 1f);
    private static readonly colorHDR ArmedTint = new(1f, 0.85f, 0.25f, 1f);
    private static readonly colorHDR BakeTint = new(1f, 0.45f, 0.1f, 1f);

    public readonly SyncRef<Slot> PendingChild = new();
    public readonly Sync<GlueToolMode> Mode = new();

    private Slot? _bead;

    protected override colorHDR VisualTint => new(0.45f, 0.9f, 0.55f, 1f);

    // secondary bakes the slot reference held in this hand
    public override bool CanUseWhenHolding => Mode.Value == GlueToolMode.BakeMeshes;

    public override void OnInit()
    {
        base.OnInit();
        EquipName.Value = "Glue Tool";
    }

    protected override void BuildVisualExtras(Slot visual)
    {
        _bead = EnsureBead(visual, "Bead", float3.Up * 0.05f, 0.012f, IdleTint);
        RefreshBead();
    }

    public override bool OnPrimaryPress()
    {
        if (Mode.Value == GlueToolMode.BakeMeshes)
            return BakeUnderBeam();
        if (EditingBlocked || !TryGetAim(out var aim))
            return false;

        var target = ResolveObjectRoot(aim.HitSlot);
        if (target == null || IsOffLimits(target))
            return false;

        var pending = PendingChild.Target;
        if (pending == null || pending.IsDestroyed)
        {
            Guarded(() => PendingChild.Target = target);
            RefreshBead();
            return true;
        }

        Guarded(() => PendingChild.Target = null!);
        RefreshBead();

        if (ReferenceEquals(pending, target))
            return false;
        // a parent as a child of its own descendant loses the whole subtree
        if (target.IsDescendantOf(pending))
            return false;

        return Mode.Value == GlueToolMode.GroupUnderNew ? Group(pending, target) : Attach(pending, target);
    }

    public override bool OnSecondaryPress()
    {
        if (Mode.Value == GlueToolMode.BakeMeshes && HeldReference<Slot>(out var card) is { } held)
            return StartBake(held, alwaysGrabbable: false, card);
        if (PendingChild.Target == null)
            return false;
        Guarded(() => PendingChild.Target = null!);
        RefreshBead();
        return true;
    }

    public override void OnUnequipped()
    {
        base.OnUnequipped();
        Guarded(() => PendingChild.Target = null!);
        RefreshBead();
    }

    // preserveGlobalTransform is the whole point, gluing must not move anything
    private bool Attach(Slot child, Slot parent)
    {
        var record = SlotTransformUndoBatch.Begin(child, UndoLocale.Glue);
        if (!child.TrySetParent(parent, preserveGlobalTransform: true))
            return false;
        RecordUndo(record?.Commit());
        return true;
    }

    private bool Group(Slot a, Slot b)
    {
        var host = b.Parent ?? World?.RootSlot;
        if (host == null)
            return false;

        var group = TryAddSlot(host, "Glued Group");
        if (group == null)
            return false;

        var recordA = SlotTransformUndoBatch.Begin(a, UndoLocale.GlueGroup);
        var recordB = SlotTransformUndoBatch.Begin(b, UndoLocale.GlueGroup);
        bool grouped = Guarded(() =>
        {
            group.GlobalPosition = (a.GlobalPosition + b.GlobalPosition) * 0.5f;
            group.GlobalRotation = floatQ.Identity;
            a.SetParent(group, preserveGlobalTransform: true);
            b.SetParent(group, preserveGlobalTransform: true);
        });

        if (!grouped)
        {
            Guarded(() => group.Destroy());
            return false;
        }

        // restore transforms first, pulls both objects out of the group, BEFORE parking the group
        // or both objects ride it into the graveyard
        using (BeginUndoBatch(UndoLocale.GlueGroup))
        {
            RecordUndo(SlotExistenceUndoBatch.Created(World, new[] { group }, UndoLocale.GlueGroup));
            RecordUndo(recordA?.Commit());
            RecordUndo(recordB?.Commit());
        }
        return true;
    }

    public override void PopulateToolActions(ContextMenuPage page, ContextMenuContext context)
    {
        page.AddItem(new ContextMenuItem
        {
            Label = ModeLabel(Mode.Value).Resolve(),
            Hint = (Mode.Value switch
            {
                GlueToolMode.GroupUnderNew => RingHints.GlueGroup,
                GlueToolMode.BakeMeshes => RingHints.GlueBake,
                _ => RingHints.GlueParent,
            }).Resolve(),
            Colour = RingColour.Mode,
            IconPath = "workspace",
            FillColor = Mode.Value != GlueToolMode.ParentUnder ? ActiveFill : ItemFill,
            OnPressed = _ => NextMode(),
        });

        if (PendingChild.Target != null)
        {
            page.AddItem(new ContextMenuItem
            {
                Label = LocaleText.Keyed("Tools.Glue.ClearPick", "Clear Pick").Resolve(),
                Hint = RingHints.GlueClear.Resolve(),
                Colour = RingColour.ClearPick,
                IconPath = "close",
                FillColor = ClearFill,
                OnPressed = _ =>
                {
                    if (IsDestroyed)
                        return;
                    Guarded(() => PendingChild.Target = null!);
                    RefreshBead();
                },
            });
        }
    }

    private static LocaleText ModeLabel(GlueToolMode mode) => mode switch
    {
        GlueToolMode.GroupUnderNew => LocaleText.Keyed("Tools.Glue.Mode.Group", "Mode: Group Under New"),
        GlueToolMode.BakeMeshes => LocaleText.Keyed("Tools.Glue.Mode.Bake", "Mode: Bake Meshes"),
        _ => LocaleText.Keyed("Tools.Glue.Mode.Parent", "Mode: Parent Under"),
    };

    private void NextMode()
    {
        if (IsDestroyed)
            return;
        Mode.Value = Mode.Value switch
        {
            GlueToolMode.ParentUnder => GlueToolMode.GroupUnderNew,
            GlueToolMode.GroupUnderNew => GlueToolMode.BakeMeshes,
            _ => GlueToolMode.ParentUnder,
        };
        Guarded(() => PendingChild.Target = null!);
        RefreshBead();
    }

    private void RefreshBead()
    {
        bool armed = PendingChild.Target != null && !PendingChild.Target.IsDestroyed;
        SetBeadTint(_bead, armed ? ArmedTint : Mode.Value == GlueToolMode.BakeMeshes ? BakeTint : IdleTint);
    }
}
