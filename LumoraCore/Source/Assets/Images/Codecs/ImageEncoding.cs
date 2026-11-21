// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Assets;

public enum ImageEncoding
{
    Webp,
    Png,
    Jpg,
}

public static class ImageEncodings
{
    public static string Extension(this ImageEncoding encoding) => encoding switch
    {
        ImageEncoding.Png => ".png",
        ImageEncoding.Jpg => ".jpg",
        _ => ".webp",
    };
}
