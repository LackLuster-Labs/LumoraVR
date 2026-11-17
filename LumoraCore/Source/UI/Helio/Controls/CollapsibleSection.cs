// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core;
using Lumora.Core.Math;

namespace Helio.UI;

// Toggles the Content child active state and updates the optional Indicator child; both are addressed by name.
[ComponentCategory("UI/Helio/Interaction")]
public sealed class CollapsibleSection : InteractionElement
{
    public readonly Sync<bool> Expanded;

    // drives the content slot's active state. declared member, so the target replicates and saves
    public readonly FieldDrive<bool> ContentVisual = new();
    // optional, drives an indicator like an expanded-state arrow active
    public readonly FieldDrive<bool> IndicatorVisual = new();

    // duplicable change action, see Button.Pressed
    public readonly SyncDelegate<Action<CollapsibleSection, bool>> ChangeAction;

    // folds on release, not on press. see Button.ActOnRelease
    public readonly Sync<bool> ActOnRelease;

    public event Action<CollapsibleSection, bool>? ExpandedChanged;

    public CollapsibleSection()
    {
        Expanded = new Sync<bool>(this, false);
        ChangeAction = new SyncDelegate<Action<CollapsibleSection, bool>>(this);
        ActOnRelease = new Sync<bool>(this, false);
    }

    protected override bool ActsOnPress => !ActOnRelease.Value && !InReleaseList();
    protected override bool IsClickControl => true;

    // a drag starting here scrolls the parent list, same as from a button
    public override bool PassDragToParent(in float2 dragDelta)
        => System.Math.Abs(dragDelta.x) > DragPassThreshold || System.Math.Abs(dragDelta.y) > DragPassThreshold;

    public void SetAction(Action<CollapsibleSection, bool>? action)
    {
        if (action == null)
            return;
        if (action.Target is IWorldElement)
            ChangeAction.Target = action;
        else
            ExpandedChanged += action;
    }

    public override void OnStart()
    {
        base.OnStart();
        RebindVisuals();
    }

    public override void OnChanges()
    {
        base.OnChanges();
        UpdateVisuals();
    }

    // default visual drive from built children only where no target is named, a link from a save or peer is already bound
    private void RebindVisuals()
    {
        // the maker sets the links, a receiver waits for them like any other value
        bool here = IsMintedHere;
        if (here && ContentVisual.ShouldApplyDefault)
        {
            var content = Slot?.FindChild("Content", recursive: false);
            if (content != null)
                ContentVisual.DriveTarget(content.ActiveSelf);
        }

        if (here && IndicatorVisual.ShouldApplyDefault)
        {
            var indicator = Slot?.FindChild("Indicator", recursive: false)
                            ?? Slot?.FindChild("Header", recursive: false)?.FindChild("Indicator", recursive: false);
            if (indicator != null)
                IndicatorVisual.DriveTarget(indicator.ActiveSelf);
        }

        UpdateVisuals();
    }

    protected override void OnSubmit(in UIInteractionContext context) => Toggle();

    // open to binding for a Button header row. hit scan gives the press to the deepest interactable so a Button on a
    // "Header" child takes it and the sections OnSubmit never fires -xlinka
    [SyncMethod]
    public void Toggle()
    {
        Expanded.Value = !Expanded.Value;
        UpdateVisuals();
        ExpandedChanged?.Invoke(this, Expanded.Value);
        // anything the section's maker didn't aim it at only gets the presser's own rights
        if (ChangeAction.Target is { } changed)
        {
            using (ForeignActionScope(this, changed.Target))
                changed.Invoke(this, Expanded.Value);
        }
    }

    // header Button action. bound as a component method so a duplicated section's header toggles the COPY, not the original
    [SyncMethod]
    public void OnHeaderPressed(Button button, UIInteractionContext context) => Toggle();

    private void UpdateVisuals()
    {
        if (ContentVisual.IsLinkValid)
            ContentVisual.SetValue(Expanded.Value);
        if (IndicatorVisual.IsLinkValid)
            IndicatorVisual.SetValue(Expanded.Value);
    }
}
