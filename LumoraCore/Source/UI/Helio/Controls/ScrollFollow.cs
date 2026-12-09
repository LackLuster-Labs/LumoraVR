// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Helio.UI;

// chat lists with the newest line at the bottom. the view follows new lines only while it sits on the bottom, any
// scroll that leaves the bottom stops that at once and one that lands back on it starts it again. off the bottom the
// view stays on the lines it shows while more land under them - xlinka
public sealed class ScrollFollow
{
    // short of the end by this many units still counts as the end, far under the first eased step of a wheel notch
    // at any frame rate
    private const float EndSlack = 0.05f;

    private readonly ScrollRect _scroll;
    private bool _pinning;

    public ScrollFollow(ScrollRect scroll)
    {
        _scroll = scroll;
        scroll.HoldsPlace = true;
        scroll.ScrollChanged += OnScrolled;
    }

    public ScrollRect Scroll => _scroll;

    public bool Following { get; private set; } = true;

    public void Follow() => Following = true;

    public void Hold() => Following = false;

    // every frame the list shows, true when it moved the view
    public bool Tick()
    {
        if (!Following || _scroll.IsDestroyed || !(_scroll.ScrollRange.y > 0f) || _scroll.NormalizedPosition.y >= 1f)
            return false;
        _pinning = true;
        try
        {
            _scroll.NormalizedPosition = new float2(_scroll.NormalizedPosition.x, 1f);
        }
        finally
        {
            _pinning = false;
        }
        return true;
    }

    public void Detach()
    {
        if (!_scroll.IsDestroyed)
            _scroll.ScrollChanged -= OnScrolled;
    }

    // moves of the view only, a list growing under it raises nothing here
    private void OnScrolled(ScrollRect scroll, float2 absolute)
    {
        if (_pinning)
            return;
        float range = scroll.ScrollRange.y;
        Following = !(range > EndSlack) || absolute.y >= range - EndSlack;
    }
}
