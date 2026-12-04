// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// a ring entry that opens the two axis pad instead of pressing, the dot writes Value, x right y up, each -1 to 1.
// goes anywhere a ContextMenuEntry goes, under an Opens branch or pinned to the root - xlinka
[ComponentCategory("UI/Context Menu")]
public sealed class ContextMenuPadEntry : ContextMenuEntry
{
    public readonly SyncRef<IField<float2>> Value;
    // four ways reads as reach up, right, down and left, the value is still the dots position
    public readonly Sync<bool> FourWay;
    public readonly Sync<string> UpLabel;
    public readonly Sync<string> RightLabel;
    public readonly Sync<string> DownLabel;
    public readonly Sync<string> LeftLabel;
    // how far the dot may go, -1 to 1 on each axis. a min and max the same holds that axis still
    public readonly Sync<float2> Min;
    public readonly Sync<float2> Max;

    public ContextMenuPadEntry()
    {
        Value = new SyncRef<IField<float2>>(this);
        FourWay = new Sync<bool>(this, false);
        UpLabel = new Sync<string>(this, string.Empty);
        RightLabel = new Sync<string>(this, string.Empty);
        DownLabel = new Sync<string>(this, string.Empty);
        LeftLabel = new Sync<string>(this, string.Empty);
        Min = new Sync<float2>(this, new float2(-1f, -1f));
        Max = new Sync<float2>(this, new float2(1f, 1f));
    }

    public override ContextMenuItem ToMenuItem()
    {
        var item = base.ToMenuItem();
        item.OnButton = null;
        item.KeepsOpen = true;
        item.Pad = new ContextMenuPad { Read = Read, Write = Write };
        Shape(item.Pad);
        var shown = item.Refresh;
        item.Refresh = it =>
        {
            bool changed = shown?.Invoke(it) ?? false;
            // a pad has no branch of its own, an Opens left on it does nothing here
            if (it.OpensPage)
            {
                it.OpensPage = false;
                it.OpensKey = null;
                changed = true;
            }
            bool usable = it.IsEnabled && Value.Target is { IsDestroyed: false };
            if (it.IsEnabled != usable)
            {
                it.IsEnabled = usable;
                changed = true;
            }
            if (it.Pad != null)
                Shape(it.Pad);
            return changed;
        };
        item.Refresh(item);
        return item;
    }

    private void Shape(ContextMenuPad pad)
    {
        pad.FourWay = FourWay.Value;
        pad.Labels = new[] { Plain(UpLabel.Value), Plain(RightLabel.Value), Plain(DownLabel.Value), Plain(LeftLabel.Value) };
        var min = Min.Value;
        var max = Max.Value;
        pad.Min = new float2(Limit(MathF.Min(min.x, max.x)), Limit(MathF.Min(min.y, max.y)));
        pad.Max = new float2(Limit(MathF.Max(min.x, max.x)), Limit(MathF.Max(min.y, max.y)));
    }

    private static float Limit(float value) => float.IsFinite(value) ? System.Math.Clamp(value, -1f, 1f) : 0f;

    private float2 Read() => !IsDestroyed && Value.Target is { IsDestroyed: false } field ? field.Value : float2.Zero;

    // a driven field belongs to whatever drives it, the dot leaves it be like a refused write
    private void Write(float2 at)
    {
        if (IsDestroyed || !Enabled.Value || !Interactable.Value || Value.Target is not { IsDestroyed: false } field)
            return;
        if (field is ILinkable { IsDriven: true } || field.Value == at)
            return;
        try
        {
            field.Value = at;
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
