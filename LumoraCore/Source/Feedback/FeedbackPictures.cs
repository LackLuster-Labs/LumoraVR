// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core.Assets;
using Lumora.Core.Photos;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Feedback;

public enum FeedbackPictureResult
{
    Added,
    Full,
    // the dash's own world has nothing to take a picture of
    NoWorld,
    AlreadyIn,
    TakeFailed,
    ReadFailed,
    // dropped or cleared while it was still loading
    Dropped,
}

// Taken = a picture of the view. PreviewAddress is where a taken one sits in the local store so an image provider can
// show it, PhotoHash is the inventory photo a picked one came from
public sealed record FeedbackPicture(ReportImage Image, bool Taken, string? PreviewAddress, string? PhotoHash);

// up to four pictures for a ticket. both kinds are written out again small by ReportPicture so no file metadata leaves.
// any thread, Revision moves on every change for the panel to notice -xlinka
public sealed class FeedbackPictures
{
    private readonly object _gate = new();
    private readonly List<FeedbackPicture> _items = new();
    private int _pending;
    private int _ticket;
    private int _revision;
    private int _max = FeedbackLimits.PicturesMax;

    public int Max
    {
        get { lock (_gate) return _max; }
        set
        {
            lock (_gate)
                _max = System.Math.Max(0, value);
        }
    }

    public int Revision => Volatile.Read(ref _revision);

    public IReadOnlyList<FeedbackPicture> Items
    {
        get { lock (_gate) return _items.ToArray(); }
    }

    public int Count
    {
        get { lock (_gate) return _items.Count; }
    }

    // being taken or fetched right now
    public int Pending
    {
        get { lock (_gate) return _pending; }
    }

    public bool Busy => Pending > 0;

    // nothing more fits, counting the ones still loading
    public bool Full
    {
        get { lock (_gate) return _items.Count + _pending >= _max; }
    }

    public async Task<FeedbackPictureResult> TakeAsync(World? world)
    {
        if (world == null || world.IsDestroyed || world.IsDisposed || world.IsUserspace)
            return FeedbackPictureResult.NoWorld;
        if (!Reserve(out int ticket))
            return FeedbackPictureResult.Full;
        ReportImage? image = null;
        string? address = null;
        try
        {
            image = await ReportPicture.TakeAsync(world).ConfigureAwait(false);
            var db = Engine.Current?.LocalDB;
            if (image != null && db != null)
                address = await db.SaveAssetAsync(image.Bytes, image.Encoding.Extension()).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"Feedback: the picture failed: {ex.Message}");
        }
        if (image == null)
        {
            Release(ticket);
            Forget(address);
            return FeedbackPictureResult.TakeFailed;
        }
        return Land(ticket, new FeedbackPicture(image, true, address, null));
    }

    // an inventory photo, fetched and written out again small
    public async Task<FeedbackPictureResult> AddPhotoAsync(string hash)
    {
        if (string.IsNullOrEmpty(hash))
            return FeedbackPictureResult.ReadFailed;
        lock (_gate)
        {
            foreach (var item in _items)
            {
                if (string.Equals(item.PhotoHash, hash, StringComparison.Ordinal))
                    return FeedbackPictureResult.AlreadyIn;
            }
        }
        if (!Reserve(out int ticket))
            return FeedbackPictureResult.Full;
        ReportImage? image = null;
        try
        {
            var client = Engine.Current?.CDNClient;
            var fetched = client != null ? await client.FetchContent(hash).ConfigureAwait(false) : null;
            if (fetched is { Success: true, Data: { Length: > 0 } bytes })
                image = await ReportPicture.PrepareAsync(bytes).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"Feedback: the photo could not be read: {ex.Message}");
        }
        if (image == null)
        {
            Release(ticket);
            return FeedbackPictureResult.ReadFailed;
        }
        return Land(ticket, new FeedbackPicture(image, false, null, hash));
    }

    public bool Remove(FeedbackPicture picture)
    {
        bool removed;
        lock (_gate)
        {
            removed = _items.Remove(picture);
            if (removed)
                _revision++;
        }
        if (removed)
            Forget(picture.PreviewAddress);
        return removed;
    }

    // drops everything, a picture still loading is thrown away when it lands
    public void Clear()
    {
        FeedbackPicture[] dropped;
        lock (_gate)
        {
            dropped = _items.ToArray();
            _items.Clear();
            _pending = 0;
            _ticket++;
            _revision++;
        }
        foreach (var picture in dropped)
            Forget(picture.PreviewAddress);
    }

    // picture1.jpg to picture4.jpg in the order they were added
    public IReadOnlyList<FeedbackFile> Files()
    {
        var items = Items;
        var files = new List<FeedbackFile>(items.Count);
        for (int i = 0; i < items.Count; i++)
        {
            var image = items[i].Image;
            files.Add(new FeedbackFile(image.Bytes, image.ContentType, $"picture{i + 1}{image.Encoding.Extension()}"));
        }
        return files;
    }

    private bool Reserve(out int ticket)
    {
        lock (_gate)
        {
            ticket = _ticket;
            if (_items.Count + _pending >= _max)
                return false;
            _pending++;
            _revision++;
            return true;
        }
    }

    private void Release(int ticket)
    {
        lock (_gate)
        {
            if (ticket != _ticket)
                return;
            _pending--;
            _revision++;
        }
    }

    private FeedbackPictureResult Land(int ticket, FeedbackPicture picture)
    {
        lock (_gate)
        {
            if (ticket == _ticket)
            {
                _pending--;
                _items.Add(picture);
                _revision++;
                return FeedbackPictureResult.Added;
            }
        }
        Forget(picture.PreviewAddress);
        return FeedbackPictureResult.Dropped;
    }

    private static void Forget(string? address)
    {
        var db = Engine.Current?.LocalDB;
        if (db != null && !string.IsNullOrEmpty(address))
            _ = db.DeleteAssetAsync(address!);
    }
}
