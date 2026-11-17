// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;

namespace Helio.UI;

// Requires Tip child and an InteractionElement on the same slot.
[ComponentCategory("UI/Helio")]
public sealed class HoverTip : UIComponent
{
    // declared member, the target replicates and saves
    public readonly FieldDrive<bool> TipVisual = new();

    private InteractionElement? _source;

    public override void OnStart()
    {
        base.OnStart();

        // only when nothing set the target, a loaded or replicated link already points at its tip
        // and only where it was made, a tip built on the host reaches a guest before its link does and the guests own
        // try at the link gets refused on every row -xlinka
        if (TipVisual.ShouldApplyDefault && IsMintedHere)
        {
            var tip = Slot?.FindChild("Tip", recursive: false);
            if (tip != null)
                TipVisual.DriveTarget(tip.ActiveSelf);
        }
        TipVisual.SetValue(false); // hidden until hovered

        _source = Slot?.GetComponent<InteractionElement>();
        if (_source != null)
        {
            _source.HoverEntered += OnHoverEnter;
            _source.HoverExited += OnHoverExit;
        }
    }

    public override void OnDestroy()
    {
        if (_source != null)
        {
            _source.HoverEntered -= OnHoverEnter;
            _source.HoverExited -= OnHoverExit;
            _source = null;
        }
        base.OnDestroy();
    }

    private void OnHoverEnter(UIInteractionContext context) => SetTip(true);
    private void OnHoverExit(UIInteractionContext context) => SetTip(false);

    private void SetTip(bool visible)
    {
        if (TipVisual.IsLinkValid)
            TipVisual.SetValue(visible);
    }
}
