// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading.Tasks;
using Lumora.Core.Assets;
using Lumora.Core.Math;
using Lumora.Simulation.Particles.Modules;

namespace Lumora.Core.Components;

// Decoded once per asset version; first access returns null while decoding. Channels are stored values normalized to 0-1.
internal sealed class ParticleImageReader
{
    // bigger pictures convert on the pool, off the frame they land in
    private const int InlineTexels = 65536;

    // a picture past this is refused, 16 bytes a texel held for as long as the module lives
    public const int MaxTexels = 4096 * 4096;

    private TextureAsset? _texture;
    private int _version = int.MinValue;
    private ParticleImage? _image;
    private Task<ParticleImage?>? _converting;

    public ParticleImage? Image => _image;

    // true when the picture is too big to read
    public bool Refused { get; private set; }

    public ParticleImage? Read(TextureAsset? texture)
    {
        if (texture == null)
        {
            _texture = null;
            _image = null;
            _converting = null;
            Refused = false;
            return null;
        }

        if (!ReferenceEquals(texture, _texture) || texture.Version != _version)
        {
            _texture = texture;
            _version = texture.Version;
            _image = null;
            _converting = null;
            Refused = false;
        }

        if (_image != null || Refused)
            return _image;

        if (_converting != null)
        {
            if (!_converting.IsCompleted)
                return null;
            _image = _converting.Status == TaskStatus.RanToCompletion ? _converting.Result : null;
            _converting = null;
            return _image;
        }

        var pixels = texture.TryGetPixels();
        if (pixels == null)
            return null;
        long texels = (long)pixels.Width * pixels.Height;
        if (texels <= 0 || texels > MaxTexels)
        {
            Refused = texels > MaxTexels;
            return null;
        }
        if (texels <= InlineTexels)
        {
            _image = Convert(pixels);
            return _image;
        }
        _converting = Task.Run(() => Convert(pixels));
        return null;
    }

    public static ParticleImage? Convert(TexturePixels pixels)
    {
        if (pixels.Levels.Length == 0 || pixels.Levels[0] is not { } bytes)
            return null;
        int width = pixels.Width;
        int height = pixels.Height;
        bool half = pixels.IsHalf;
        int texels = width * height;
        if (width < 1 || height < 1 || bytes.LongLength < (long)texels * (half ? 8 : 4))
            return null;

        var data = new colorHDR[texels];
        if (half)
        {
            for (int i = 0; i < texels; i++)
            {
                int at = i * 8;
                data[i] = new colorHDR((float)BitConverter.ToHalf(bytes, at), (float)BitConverter.ToHalf(bytes, at + 2),
                    (float)BitConverter.ToHalf(bytes, at + 4), (float)BitConverter.ToHalf(bytes, at + 6));
            }
        }
        else
        {
            const float Inverse = 1f / 255f;
            for (int i = 0; i < texels; i++)
            {
                int at = i * 4;
                data[i] = new colorHDR(bytes[at] * Inverse, bytes[at + 1] * Inverse, bytes[at + 2] * Inverse, bytes[at + 3] * Inverse);
            }
        }
        return new ParticleImage(width, height, data);
    }
}
