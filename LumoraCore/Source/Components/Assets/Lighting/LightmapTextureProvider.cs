// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading.Tasks;

namespace Lumora.Core.Assets;

// reads the file on a worker without loading the full lightmap asset
// unused lightmaps wait for LoadUnused and nothing reads without a viewer - xlinka
[ComponentCategory("Assets/Textures")]
public sealed class LightmapTextureProvider : DynamicAssetProvider<TextureAsset>
{
    public const int DefaultSide = 256;
    private const double LookEvery = 0.5;

    public enum Look { NoFile, Unused, Reading, Shown, Failed, Unreadable }

    public readonly SyncRef<IAssetProvider<LightmapAsset>> Lightmap;
    // longest side of the picture in pixels
    public readonly Sync<int> Side;
    // someone pressed Load preview, a lightmap nothing here has loaded may be read from here on
    public readonly Sync<bool> LoadUnused;

    public Look State { get; private set; } = Look.Reading;
    public LightmapPicture? Picture { get; private set; }
    // the reader's own words when a read threw, null when the file simply had no light layer
    public string? Failure { get; private set; }

    private Uri? _shownFor;
    private Uri? _readingFor;
    private int _shownSide;
    private int _readingSide;
    private int _serial;
    private double _next;

    public LightmapTextureProvider()
    {
        Lightmap = new SyncRef<IAssetProvider<LightmapAsset>>(this);
        Side = new Sync<int>(this, DefaultSide);
        LoadUnused = new Sync<bool>(this, false);
    }

    public override void OnChanges()
    {
        base.OnChanges();
        _next = 0;
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        var world = World;
        if (world == null || world.Time.TotalTime < _next)
            return;
        _next = world.Time.TotalTime + LookEvery;
        LookAgain();
    }

    private void LookAgain()
    {
        var provider = Lightmap.Target;
        var url = (provider as IUrlAssetProvider)?.SourceUrl;
        if (provider == null || provider.IsDestroyed || url == null)
        {
            Become(Look.NoFile, null, null, null);
            return;
        }
        int side = System.Math.Clamp(Side.Value, 16, 1024);
        if ((url == _readingFor && side == _readingSide)
            || (url == _shownFor && side == _shownSide && State is Look.Shown or Look.Failed))
            return;
        if (LightmapPicture.Reader is not { } reader)
        {
            Become(Look.Unreadable, url, null, null);
            return;
        }
        if (LightmapPicture.Cached(url, side) is { } known)
        {
            Become(Look.Shown, url, known, null, side);
            return;
        }
        var asset = provider.IsAssetAvailable ? provider.Asset : null;
        if (asset == null && !LoadUnused.Value)
        {
            Become(Look.Unused, url, null, null);
            return;
        }
        if (AssetReferenceCount > 0)
            Read(url, asset, side, reader);
    }

    private void Read(Uri url, LightmapAsset? asset, int side, Func<byte[], int, LightmapPicture?> reader)
    {
        var world = World;
        var manager = Engine.Current?.AssetManager;
        if (world == null || (asset == null && manager == null))
            return;
        _readingFor = url;
        _readingSide = side;
        State = Look.Reading;
        int serial = ++_serial;
        _ = Task.Run(async () =>
        {
            LightmapPicture? picture = null;
            string? failure = null;
            try
            {
                var bytes = asset != null
                    ? await asset.ReadBytesAsync().ConfigureAwait(false)
                    : await manager!.RequestGather(url).ConfigureAwait(false);
                picture = bytes is { Length: > 0 and <= LightmapAsset.MaxBytes } ? reader(bytes, side) : null;
            }
            catch (Exception e)
            {
                failure = e.Message;
            }
            if (picture != null)
                LightmapPicture.Keep(url, side, picture);
            world.RunSynchronously(() =>
            {
                if (IsDestroyed || serial != _serial)
                    return;
                _readingFor = null;
                if ((Lightmap.Target as IUrlAssetProvider)?.SourceUrl != url || System.Math.Clamp(Side.Value, 16, 1024) != side)
                {
                    _next = 0;
                    return;
                }
                Become(picture != null ? Look.Shown : Look.Failed, url, picture, failure, side);
            });
        });
    }

    private void Become(Look look, Uri? url, LightmapPicture? picture, string? failure, int side = 0)
    {
        bool changed = !ReferenceEquals(Picture, picture);
        // whatever was being read is stale now
        _serial++;
        _readingFor = null;
        State = look;
        _shownFor = url;
        _shownSide = side;
        Picture = picture;
        Failure = failure;
        if (changed)
            MarkChangeDirty();
    }

    protected override void OnAssetCreated(TextureAsset asset) { }

    protected override void UpdateAsset(TextureAsset asset)
    {
        asset.SetSampling(TextureFilter.Linear, TextureWrapMode.Clamp, TextureWrapMode.Clamp);
        if (Picture is { } picture)
            asset.SetImageData(picture.Pixels, picture.Width, picture.Height, false);
        else
            asset.SetImageData(new byte[4], 1, 1, false);
    }

    protected override void OnAssetCleared() { }
}
