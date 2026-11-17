// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core;
using Lumora.Core.Math;

namespace Helio.UI;

[ComponentCategory("UI/Helio/Interaction")]
public sealed class HoverArea : UIComponent
{
    [NonPersistent]
    public readonly Sync<bool> IsHovering;

    private readonly HashSet<int> _pointers = new();

    public HoverArea()
    {
        IsHovering = new Sync<bool>(this, false);
        IsHovering.MarkUiState();
    }

    public bool Covers(in float2 point)
        => !IsDestroyed && Enabled.Value && RectTransform is { } rect && rect.LocalComputeRect.Contains(point);

    internal void PointerEntered(int pointer)
    {
        if (_pointers.Add(pointer))
            Refresh();
    }

    internal void PointerLeft(int pointer)
    {
        if (_pointers.Remove(pointer))
            Refresh();
    }

    public override void OnDuplicate()
    {
        base.OnDuplicate();
        _pointers.Clear();
        IsHovering.Value = false;
    }

    // pointing shows on every peer, so the flag is shared. without write rights the local user still sees hover
    private void Refresh()
    {
        if (IsDestroyed)
            return;
        bool over = _pointers.Count > 0;
        if (IsHovering.Value == over)
            return;
        if (IsHovering.IsWriteAllowedQuietly())
            IsHovering.Value = over;
        else
            IsHovering.SetValueSilently(over);
    }
}
