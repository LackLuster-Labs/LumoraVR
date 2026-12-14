// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core;
using Lumora.Core.Math;

namespace Helio.UI;

[ComponentCategory("UI/Helio/Interaction")]
public sealed class Radio : PointerElement
{
    public readonly Sync<bool> IsChecked;
    public readonly Sync<string> Group;
    // drives the dot's active state. declared member so the target replicates and saves
    [OldName("CheckVisual")]
    public readonly FieldDrive<bool> CheckMark = new();

    // picks on release, not on press. see Button.ActOnRelease
    public readonly Sync<bool> ActOnRelease;

    public event Action<Radio, bool>? ValueChanged;

    public Radio()
    {
        IsChecked = new Sync<bool>(this, false);
        Group = new Sync<string>(this, string.Empty);
        ActOnRelease = new Sync<bool>(this, false);
    }

    protected override bool ActsOnPress => !ActOnRelease.Value && !InReleaseList();
    protected override bool IsClickControl => true;

    // a drag past DragPassThreshold scrolls the parent list, same as from a button
    public override bool PassDragToParent(in float2 dragDelta)
        => System.Math.Abs(dragDelta.x) > DragPassThreshold || System.Math.Abs(dragDelta.y) > DragPassThreshold;

    public override void OnStart()
    {
        base.OnStart();
        // only for a radio built by hand or duplicated, the link replicates and persists -xlinka
        if (CheckMark.ShouldApplyDefault && IsMintedHere)
        {
            var dot = Slot?.FindChild("Ring", recursive: false)?.FindChild("Dot", recursive: false);
            if (dot != null)
                CheckMark.DriveTarget(dot.ActiveSelf);
        }
        UpdateCheckVisual();
    }

    public override void OnChanges()
    {
        base.OnChanges();
        UpdateCheckVisual();
    }

    public void SetCheckVisual(IField<bool> target)
    {
        CheckMark.DriveTarget(target);
        UpdateCheckVisual();
    }

    protected override void OnSubmit(in UIInteractionContext context)
    {
        if (IsChecked.Value) return;

        IsChecked.Value = true;
        UpdateCheckVisual();
        ValueChanged?.Invoke(this, true);

        var group = Group.Value;
        if (string.IsNullOrEmpty(group)) return;

        foreach (var radio in context.Canvas.Slot.GetComponentsInChildren<Radio>(true))
        {
            if (ReferenceEquals(radio, this) || radio.Group.Value != group || !radio.IsChecked.Value)
            {
                continue;
            }

            radio.IsChecked.Value = false;
            radio.UpdateCheckVisual();
            radio.ValueChanged?.Invoke(radio, false);
        }
    }

    private void UpdateCheckVisual()
    {
        if (CheckMark.IsLinkValid)
        {
            CheckMark.SetValue(IsChecked.Value);
        }
    }
}
