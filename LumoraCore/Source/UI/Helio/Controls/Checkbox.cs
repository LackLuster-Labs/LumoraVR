// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core;
using Lumora.Core.Math;

namespace Helio.UI;

[ComponentCategory("UI/Helio/Interaction")]
public sealed class Checkbox : PointerElement
{
    public readonly Sync<bool> IsChecked;
    [OldName("CheckVisual")]
    public readonly FieldDrive<bool> CheckMark = new();

    // a field the box shows and flips in place of its own IsChecked, for ticking a setting that lives elsewhere
    public readonly SyncRef<IField<bool>> StateField = new();

    public bool Checked => StateField.Target is { } field ? field.Value : IsChecked.Value;

    // duplicable change action, see Button.Pressed
    public readonly SyncDelegate<Action<Checkbox, bool>> ChangeAction;

    // flips on release, not on press. see Button.ActOnRelease
    public readonly Sync<bool> ActOnRelease;

    public event Action<Checkbox, bool>? ValueChanged;

    public Checkbox()
    {
        IsChecked = new Sync<bool>(this, false);
        ChangeAction = new SyncDelegate<Action<Checkbox, bool>>(this);
        ActOnRelease = new Sync<bool>(this, false);
    }

    protected override bool ActsOnPress => !ActOnRelease.Value && !InReleaseList();
    protected override bool IsClickControl => true;

    // a drag starting here scrolls the parent list, same as from a button
    public override bool PassDragToParent(in float2 dragDelta)
        => System.Math.Abs(dragDelta.x) > DragPassThreshold || System.Math.Abs(dragDelta.y) > DragPassThreshold;

    public void SetAction(Action<Checkbox, bool>? action)
    {
        if (action == null)
            return;
        if (action.Target is IWorldElement)
            ChangeAction.Target = action;
        else
            ValueChanged += action;
    }

    public override void OnStart()
    {
        base.OnStart();
        // default the tick drive from the built child structure ONLY when nothing set it. a link from a save or a
        // peer already names its target and cant get stomped
        // only the fallback for a checkbox built by hand or duplicated without a stored link
        if (CheckMark.ShouldApplyDefault && IsMintedHere)
        {
            var check = Slot?.FindChild("Box", recursive: false)?.FindChild("Check", recursive: false);
            if (check != null)
                CheckMark.DriveTarget(check.ActiveSelf);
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
        if (StateField.Target is { } field)
            field.Value = !field.Value;
        else
            IsChecked.Value = !IsChecked.Value;
        UpdateCheckVisual();
        ValueChanged?.Invoke(this, Checked);
        using (ForeignActionScope(this, ChangeAction.Target?.Target))
            ChangeAction.Target?.Invoke(this, Checked);
    }

    // the external field can change under the box, the tick follows it
    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (StateField.Target != null)
            UpdateCheckVisual();
    }

    private void UpdateCheckVisual()
    {
        if (CheckMark.IsLinkValid && CheckMark.Target!.Value != Checked)
        {
            CheckMark.SetValue(Checked);
        }
    }
}
