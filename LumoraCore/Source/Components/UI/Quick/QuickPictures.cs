// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Assets;

namespace Lumora.Core.Components.UI;

// world pictures for the simple browser, one provider per source on a host slot of their own
// the session list re-reports every second, so a source already held is never made again - xlinka
internal sealed class QuickPictures
{
    private const int Keep = 96;

    private readonly Slot _host;
    private readonly Dictionary<string, ImageProvider> _bySource = new(StringComparer.Ordinal);
    private readonly LinkedList<string> _order = new();

    public QuickPictures(Slot host) => _host = host;

    public int Count => _bySource.Count;

    public ImageProvider? For(QuickWorldEntry entry)
    {
        string? source = !string.IsNullOrEmpty(entry.PictureHash) ? "lumora:///" + entry.PictureHash
            : Uri.TryCreate(entry.PictureUrl, UriKind.Absolute, out var url) && (url.Scheme == Uri.UriSchemeHttps || url.Scheme == Uri.UriSchemeHttp)
                ? url.AbsoluteUri : null;
        if (source == null)
            return null;
        if (_bySource.TryGetValue(source, out var held) && !held.IsDestroyed)
            return held;
        var provider = _host.AddSlot("Picture").AttachComponent<ImageProvider>();
        provider.URL.Value = new Uri(source);
        provider.GenerateMipmaps.Value = false;
        provider.MaxSizeOverride.Value = -1;
        _bySource[source] = provider;
        _order.AddLast(source);
        while (_order.Count > Keep)
        {
            string oldest = _order.First!.Value;
            _order.RemoveFirst();
            if (_bySource.Remove(oldest, out var gone) && !gone.IsDestroyed)
                gone.Slot.Destroy();
        }
        return provider;
    }
}
