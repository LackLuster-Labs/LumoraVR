// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading.Tasks;
using Lumora.Core.Math;

namespace Lumora.Core.Assets;

// the first read starts decoding and returns null until pixels arrive - xlinka
internal sealed class VolumeSheetReader
{
    // bigger sheets are cut on the pool, off the frame they land in
    private const int InlineTexels = 65536;

    private TextureAsset? _texture;
    private int _version = int.MinValue;
    private int _columns, _rows, _slices;
    private VolumeTexels? _texels;
    private Task<VolumeTexels?>? _cutting;

    // too big a volume for the cut asked
    public bool Refused { get; private set; }

    public VolumeTexels? Read(TextureAsset? texture, int columns, int rows, int slices)
    {
        if (texture == null)
        {
            Forget();
            return null;
        }
        if (!ReferenceEquals(texture, _texture) || texture.Version != _version || columns != _columns || rows != _rows
            || slices != _slices)
        {
            Forget();
            _texture = texture;
            _version = texture.Version;
            _columns = columns;
            _rows = rows;
            _slices = slices;
        }

        if (_texels != null || Refused)
            return _texels;
        if (_cutting != null)
        {
            if (!_cutting.IsCompleted)
                return null;
            _texels = _cutting.Status == TaskStatus.RanToCompletion ? _cutting.Result : null;
            Refused = _texels == null;
            _cutting = null;
            return _texels;
        }

        var pixels = texture.TryGetPixels();
        if (pixels == null)
            return null;
        if ((long)pixels.Width * pixels.Height <= InlineTexels)
        {
            _texels = Cut(pixels, columns, rows, slices);
            Refused = _texels == null;
            return _texels;
        }
        _cutting = Task.Run(() => Cut(pixels, columns, rows, slices));
        return null;
    }

    public void Forget()
    {
        _texture = null;
        _version = int.MinValue;
        _texels = null;
        _cutting = null;
        Refused = false;
    }

    // null for a picture with no base level or a cut past the volume caps
    public static VolumeTexels? Cut(TexturePixels pixels, int columns, int rows, int slices)
    {
        if (pixels.Levels.Length == 0 || pixels.Levels[0] is not { } level || pixels.Width < 1 || pixels.Height < 1)
            return null;
        try
        {
            return VolumeTexels.FromSheet(level, pixels.Width, pixels.Height, pixels.IsHalf, columns, rows, slices);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}
