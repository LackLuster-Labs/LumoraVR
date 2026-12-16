// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Assets;
using Lumora.Core.Components.UI.Worlds;

namespace Lumora.Core.Components.UI;

// world pictures for the simple browser, one provider per source on a host slot of their own
// the session list re-reports every second, so a source already held is never made again - xlinka
internal sealed class QuickPictures
{
    // three screens worth of cards, so scrolling back doesnt load the pictures again
    private const int Keep = 96;
    private const int CardSize = 512;
    private const int PageSize = 1024;

    private readonly Slot _host;
    private readonly Dictionary<string, LinkedListNode<(string Key, ImageProvider Provider)>> _bySource = new(StringComparer.Ordinal);
    private readonly LinkedList<(string Key, ImageProvider Provider)> _order = new();
    private ThumbnailCache? _inline;

    public QuickPictures(Slot host) => _host = host;

    public int Count => _bySource.Count;

    public ImageProvider? For(QuickWorldEntry entry, bool large = false)
    {
        string? source = SourceOf(entry);
        if (source == null)
            return Inline(entry);
        string key = large ? "page|" + source : source;
        if (_bySource.TryGetValue(key, out var node))
        {
            if (!node.Value.Provider.IsDestroyed)
            {
                _order.Remove(node);
                _order.AddLast(node);
                return node.Value.Provider;
            }
            _order.Remove(node);
            _bySource.Remove(key);
        }
        var provider = _host.AddSlot("Picture").AttachComponent<ImageProvider>();
        provider.URL.Value = new Uri(source);
        // drawn far below its full size, without mipmaps it comes out speckled as shit - xlinka
        provider.GenerateMipmaps.Value = true;
        provider.MaxSizeOverride.Value = large ? PageSize : CardSize;
        _bySource[key] = _order.AddLast((key, provider));
        while (_order.Count > Keep)
        {
            var oldest = _order.First!;
            _order.RemoveFirst();
            _bySource.Remove(oldest.Value.Key);
            if (!oldest.Value.Provider.IsDestroyed)
                oldest.Value.Provider.Slot.Destroy();
        }
        return provider;
    }

    private static string? SourceOf(QuickWorldEntry entry)
    {
        if (!string.IsNullOrEmpty(entry.PictureHash))
            return "lumora:///" + entry.PictureHash;
        return Uri.TryCreate(entry.PictureUrl, UriKind.Absolute, out var url) && (url.Scheme == Uri.UriSchemeHttps || url.Scheme == Uri.UriSchemeHttp)
            ? url.AbsoluteUri : null;
    }

    private ImageProvider? Inline(QuickWorldEntry entry)
    {
        if (string.IsNullOrEmpty(entry.PictureInline))
            return null;
        _inline ??= new ThumbnailCache(_host, _host.AddSlot("Inline"));
        _inline.OfferBase64(entry.Key, entry.PictureInline, null);
        return _inline.Get(entry.Key);
    }
}
