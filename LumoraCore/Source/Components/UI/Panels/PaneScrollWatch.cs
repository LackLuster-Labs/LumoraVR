// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Helio.UI;

namespace Lumora.Core.Components.UI;

// a slim bar only hears about scrolling, not about the list growing under it. the content sizer pins the height a few
// frames after a build or a fold, so the window looks once a frame and only refreshes the bar when a height moved - xlinka
internal sealed class PaneScrollWatch
{
    private sealed class Watched
    {
        public DashScrollbar Bar = null!;
        public RectTransform Viewport = null!;
        public RectTransform Content = null!;
        public float Seen = -1f;
        public float Room = -1f;
    }

    private readonly List<Watched> _bars = new();

    public void Add(DashScrollbar bar, RectTransform viewport, RectTransform content)
        => _bars.Add(new Watched { Bar = bar, Viewport = viewport, Content = content });

    public void Tick()
    {
        for (int i = _bars.Count - 1; i >= 0; i--)
        {
            var watched = _bars[i];
            if (watched.Content.IsDestroyed || watched.Viewport.IsDestroyed)
            {
                _bars.RemoveAt(i);
                continue;
            }
            float seen = watched.Content.ArrangedRect.height;
            float room = watched.Viewport.ArrangedRect.height;
            if (seen == watched.Seen && room == watched.Room)
                continue;
            watched.Seen = seen;
            watched.Room = room;
            watched.Bar.Refresh();
        }
    }
}
