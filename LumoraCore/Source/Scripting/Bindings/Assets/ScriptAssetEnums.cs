// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Assets;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// register asset-only enums with lowercased type initials and preserve existing registrations - xlinka
internal static class ScriptAssetEnums
{
    public static void Register()
    {
        Add(typeof(TextureFormatKind));
        Add(typeof(AssetLoadState));
    }

    private static void Add(Type type)
    {
        try
        {
            ScriptTypes.RegisterEnum(char.ToLowerInvariant(type.Name[0]) + type.Name[1..], type);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
        }
    }
}
