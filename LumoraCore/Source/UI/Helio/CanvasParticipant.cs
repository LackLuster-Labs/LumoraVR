// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Threading.Tasks;

namespace Helio.UI;

public abstract class CanvasParticipant : UIComponent
{
    // opt in if the component needs async work before layout like text shaping -xlinka
    public virtual bool NeedsLayoutPrep => false;

    public override void OnAwake()
    {
        base.OnAwake();
        RectTransform = Slot.GetComponent<RectTransform>();
        RectTransform?.RescanComponents();
    }

    public override void OnChanges()
    {
        base.OnChanges();
        var rt = RectTransform;
        if (rt != null && !rt.IsDestroyed)
        {
            MarkRectDirty(rt);
        }
    }

    public override void OnEnabled()
    {
        base.OnEnabled();
        RectTransform?.RescanComponents();
    }

    public override void OnDisabled()
    {
        base.OnDisabled();
        RectTransform?.RescanComponents();
    }

    public override void OnDestroying()
    {
        if (Slot != null && !Slot.IsRemoved)
        {
            Slot.GetComponent<RectTransform>()?.RescanComponents();
        }
        base.OnDestroying();
    }

    protected abstract void MarkRectDirty(RectTransform rect);

    public abstract void SnapshotState();

    public virtual ValueTask PrepareLayoutAsync() => default;
}
