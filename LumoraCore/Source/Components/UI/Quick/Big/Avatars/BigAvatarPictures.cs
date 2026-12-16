// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Lumora.Core.Assets;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components.UI;

// only what a card shows right now gets asked for, newest ask first, and a picture no card holds gets let go
// once theres more than a few pages of them. the file stays on this machine so it comes back without the
// service - xlinka
internal sealed class BigAvatarPictures
{
    private const int Keep = 48;
    private const int AtOnce = 6;

    public sealed class Picture
    {
        internal InventoryEntry Entry;
        internal string? Url;
        internal int Holders;
        internal bool Running;
        internal bool Failed;
        internal long LetGo;

        public ImageProvider? Provider { get; internal set; }
        public BigAvatarShape? Shape { get; internal set; }

        public bool Gone => Failed;
        public bool Ready => Provider is { IsDestroyed: false, Asset: { Width: > 0, Height: > 0 } };
    }

    private readonly Worker _owner;
    private readonly Slot _host;
    private readonly Dictionary<string, Picture> _byHash = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Picture> _waiting = new();
    private int _running;
    private long _clock;

    public BigAvatarPictures(Worker owner, Slot host)
    {
        _owner = owner;
        _host = host;
    }

    public int Held
    {
        get
        {
            int count = 0;
            foreach (var picture in _byHash.Values)
                count += picture.Provider is { IsDestroyed: false } ? 1 : 0;
            return count;
        }
    }

    public bool Busy => _running > 0 || _waiting.Count > 0;

    // null for an avatar saved without a picture. every Hold needs its Drop
    public Picture? Hold(in InventoryEntry entry)
    {
        if (string.IsNullOrEmpty(entry.ThumbnailHash))
            return null;
        if (!_byHash.TryGetValue(entry.ThumbnailHash!, out var picture))
            _byHash[entry.ThumbnailHash!] = picture = new Picture();
        picture.Entry = entry;
        picture.Holders++;
        if (picture.Provider is not { IsDestroyed: false } && !picture.Running && !picture.Failed)
        {
            _waiting.Remove(picture);
            _waiting.Add(picture);
            Pump();
        }
        return picture;
    }

    public void Drop(Picture? picture)
    {
        if (picture == null)
            return;
        picture.Holders = System.Math.Max(0, picture.Holders - 1);
        if (picture.Holders > 0)
            return;
        picture.LetGo = ++_clock;
        _waiting.Remove(picture);
        Trim();
    }

    // lets failed pictures be asked for again, called when the page opens
    public void Forgive()
    {
        foreach (var picture in _byHash.Values)
            picture.Failed = false;
    }

    private void Trim()
    {
        int held = Held;
        while (held > Keep)
        {
            Picture? oldest = null;
            foreach (var picture in _byHash.Values)
            {
                if (picture.Holders == 0 && picture.Provider is { IsDestroyed: false } && (oldest == null || picture.LetGo < oldest.LetGo))
                    oldest = picture;
            }
            if (oldest == null)
                return;
            oldest.Provider!.Slot?.Destroy();
            oldest.Provider = null;
            held--;
        }
    }

    private void Pump()
    {
        while (_running < AtOnce && _waiting.Count > 0)
        {
            var next = _waiting[^1];
            _waiting.RemoveAt(_waiting.Count - 1);
            if (next.Holders == 0)
                continue;
            if (next.Url != null)
            {
                Put(next);
                continue;
            }
            next.Running = true;
            _running++;
            _owner.StartTask(() => LoadAsync(next));
        }
    }

    private async Task LoadAsync(Picture picture)
    {
        string? url = null;
        BigAvatarShape? shape = null;
        var entry = picture.Entry;
        try
        {
            await WorldContext.ToBackground();
            var bytes = await Inventory.FetchThumbnailAsync(entry).ConfigureAwait(false);
            if (bytes is { Length: > 0 } && Engine.Current?.LocalDB is { } db)
            {
                shape = BigAvatarShape.Read(bytes);
                url = await db.SaveAssetAsync(bytes, bytes[0] == 0x89 ? ".png" : ".jpg").ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"Avatars: no picture for \"{entry.Name}\": {ex.Message}");
        }
        await WorldContext.ToWorld();
        picture.Running = false;
        _running--;
        if (_host.IsDestroyed)
            return;
        picture.Url = string.IsNullOrEmpty(url) ? null : url;
        picture.Shape = shape;
        picture.Failed = picture.Url == null;
        if (picture.Url != null && picture.Holders > 0)
            Put(picture);
        Pump();
    }

    private void Put(Picture picture)
    {
        var provider = _host.AddSlot("Picture").AttachComponent<ImageProvider>();
        provider.URL.Value = new Uri(picture.Url!);
        // a headset draws a card smaller than the picture, without mips that comes out speckled
        provider.GenerateMipmaps.Value = true;
        provider.MaxSizeOverride.Value = -1;
        picture.Provider = provider;
        Trim();
    }

    public void Clear()
    {
        foreach (var picture in _byHash.Values)
        {
            if (picture.Provider is { IsDestroyed: false } provider)
                provider.Slot?.Destroy();
        }
        _byHash.Clear();
        _waiting.Clear();
    }
}
