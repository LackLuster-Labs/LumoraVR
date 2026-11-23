// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components.Interaction;

[ComponentCategory("Interaction")]
public sealed class RayTarget : Component, IInteractionTarget
{
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> HoverRadius = new();
    public readonly Sync<bool> AllowActivation = new();
    public readonly Sync<int> InteractionPriority = new();

    // laser writes this, read-only from outside -xlinka
    public readonly Sync<bool> IsHovered = new();

    public event Action HoverEntered = null!;

    // also fires when the beam is destroyed while hovering, not just on exiting the sphere
    public event Action HoverExited = null!;

    // float3 param is the world-space intersection point on the hover sphere
    public event Action<float3> Activated = null!;

    public int InteractionTargetPriority => InteractionPriority.Value;

    public InteractionDescription GetInteractionDescription(InteractionLaser laser)
    {
        return new InteractionDescription
        {
            Name = Slot?.SlotName.Value,
            Cursor = AllowActivation.Value ? LaserCursor.Default : LaserCursor.Disabled,
            ForceActivate = false,
        };
    }

    // a beam on a held tool only points, not an edit
    public override void OnAwake()
    {
        base.OnAwake();
        IsHovered.MarkUiState();
    }

    public override void OnInit()
    {
        base.OnInit();
        HoverRadius.Value = 0.05f;
        AllowActivation.Value = true;
        InteractionPriority.Value = 0;
    }

    // local hover state, a plain users write to the shared flag is refused so an exit read off that flag would never fire
    private bool _hoveredHere;

    private void SetHovered(bool hovered)
    {
        _hoveredHere = hovered;
        if (IsHovered.IsWriteAllowedQuietly())
            IsHovered.Value = hovered;
    }

    internal void NotifyHoverEntered()
    {
        if (_hoveredHere) return;
        SetHovered(true);
        HoverEntered?.Invoke();
    }

    internal void NotifyHoverExited()
    {
        if (!_hoveredHere) return;
        SetHovered(false);
        HoverExited?.Invoke();
    }

    internal void NotifyActivated(float3 hitPoint)
    {
        if (AllowActivation.Value)
            Activated?.Invoke(hitPoint);
    }

    public override void OnDestroy()
    {
        // final HoverExited so listeners always get a matched enter/exit
        if (_hoveredHere)
        {
            SetHovered(false);
            HoverExited?.Invoke();
        }
        base.OnDestroy();
    }
}
