// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

[ComponentCategory("Hidden")]
[UserspaceOnly]
public class DashboardScreen : UIComponent
{
    public readonly Sync<string> Label;
    public readonly Sync<color> ActiveColor;
    public readonly Sync<bool> Placeholder;

    // idle nav label colour, override to make a tab stand out like Exit does
    public virtual color NavLabelColor => DashTheme.TextDim;

    // count on the dock plate, 0 shows nothing. read every frame, keep it cheap -xlinka
    public virtual int DockBadge => 0;

    private bool _built;
    private Slot? _contentSlot;
    // overlays outside the content slot dont hide with it so HideScreen deactivates them. register at build time -xlinka
    private System.Collections.Generic.List<Slot>? _offRootOverlays;

    public Slot? ContentSlot
    {
        get
        {
            EnsureContent();
            return _contentSlot;
        }
    }

    public DashboardScreen()
    {
        Label = new Sync<string>(this, string.Empty);
        ActiveColor = new Sync<color>(this, new color(0.28f, 0.72f, 1f, 1f));
        Placeholder = new Sync<bool>(this, false);
    }

    public override void OnStart()
    {
        base.OnStart();
        // content builds lazily on first ShowScreen or ContentSlot access not here, eager is a one frame comp spike -xlinka
    }

    public void ShowScreen()
    {
        EnsureContent();
        Slot.ActiveSelf.Value = true;
        OnShow();
        // activating the slot doesnt even dirty the canvas so chunks stay unbuilt till a full dirty. force
        // layout+render here
        Slot.GetComponentInParents<Canvas>()?.MarkLayoutDirty();
    }

    public void HideScreen()
    {
        Slot.ActiveSelf.Value = false;
        OnHide();
        Slot.GetComponentInParents<ModalHost>()?.CloseAll();
        // safety net for off-root overlays like canvas-root modals/backdrops. stateful screens still override OnHide
        // to reset
        // this stops anything parented above the content surviving the switch and drawing over the next screen -xlinka
        if (_offRootOverlays != null)
        {
            for (int i = 0; i < _offRootOverlays.Count; i++)
            {
                var overlay = _offRootOverlays[i];
                if (overlay != null && !overlay.IsDestroyed)
                    overlay.ActiveSelf.Value = false;
            }
        }
    }

    // for slots parented OUTSIDE the content slot like a canvas-root modal/backdrop
    // HideScreen deactivates them so they cant draw over the next screen -xlinka
    protected void RegisterOverlay(Slot overlay)
    {
        if (overlay == null)
            return;
        _offRootOverlays ??= new System.Collections.Generic.List<Slot>();
        if (!_offRootOverlays.Contains(overlay))
            _offRootOverlays.Add(overlay);
    }

    protected virtual void OnShow()
    {
    }

    protected virtual void OnHide()
    {
    }

    protected virtual void OnContentReady(Slot contentSlot)
    {
    }

    protected virtual void BuildContent(UIBuilder builder)
    {
    }

    private void EnsureContent()
    {
        ComponentExecutionPolicy.Demand(GetType(), World);
        if (_built) return;
        _built = true;

        var rect = RectTransform ?? Slot.GetComponent<RectTransform>() ?? Slot.AttachComponent<RectTransform>();
        Fill(rect);

        _contentSlot = Slot.AddSlot("Content");
        Fill(_contentSlot.AttachComponent<RectTransform>());
        OnContentReady(_contentSlot);
        BuildContent(new UIBuilder(_contentSlot));
    }

    private static void Fill(RectTransform rect)
    {
        rect.AnchorMin.Value = float2.Zero;
        rect.AnchorMax.Value = float2.One;
        rect.OffsetMin.Value = float2.Zero;
        rect.OffsetMax.Value = float2.Zero;
    }
}
