// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Godot;
using Lumora.Core.Components;

namespace Lumora.Godot.Hooks;

// one viewer's colour table, the eye of a world or one camera. its texture is made once and written in place each
// time its grade moves, it keeps showing the last baked grade while the next one bakes - xlinka
internal sealed class PostLutSlot
{
    private ImageTexture3D? _texture;
    private readonly PostLook _shown = new();
    private bool _holds;

    // null when the look has no grade after the curve
    public Texture3D? For(PostLook look)
    {
        if (!look.HasGrading)
            return null;
        if (_holds && _shown.SameGrading(look))
            return _texture;
        var bytes = PostLutCache.TryGet(look);
        if (bytes != null && Upload(bytes))
        {
            _shown.CopyGrading(look);
            _holds = true;
        }
        return _holds ? _texture : null;
    }

    private bool Upload(byte[] bytes)
    {
        int size = PostLutBaker.Size;
        int slice = size * size * 4;
        var images = new global::Godot.Collections.Array<Image>();
        for (int z = 0; z < size; z++)
        {
            var part = new byte[slice];
            System.Array.Copy(bytes, z * slice, part, 0, slice);
            images.Add(Image.CreateFromData(size, size, false, Image.Format.Rgba8, part));
        }
        if (_texture != null && GodotObject.IsInstanceValid(_texture))
        {
            _texture.Update(images);
            return true;
        }
        var texture = new ImageTexture3D();
        if (texture.Create(Image.Format.Rgba8, size, size, size, false, images) != Error.Ok)
        {
            texture.Dispose();
            return false;
        }
        _texture = texture;
        return true;
    }
}
