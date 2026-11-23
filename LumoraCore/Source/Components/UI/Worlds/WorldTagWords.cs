// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI.Worlds;

internal static class WorldTagWords
{
    public static string Label(string tag) => tag switch
    {
        "social" => "Worlds.Tag.Social".AsLocale("Social").Resolve(),
        "game" => "Worlds.Tag.Game".AsLocale("Game").Resolve(),
        "hangout" => "Worlds.Tag.Hangout".AsLocale("Hangout").Resolve(),
        "art" => "Worlds.Tag.Art".AsLocale("Art").Resolve(),
        "music" => "Worlds.Tag.Music".AsLocale("Music").Resolve(),
        "education" => "Worlds.Tag.Education".AsLocale("Education").Resolve(),
        "exploration" => "Worlds.Tag.Exploration".AsLocale("Exploration").Resolve(),
        "showcase" => "Worlds.Tag.Showcase".AsLocale("Showcase").Resolve(),
        "avatars" => "Worlds.Tag.Avatars".AsLocale("Avatars").Resolve(),
        "tools" => "Worlds.Tag.Tools".AsLocale("Tools").Resolve(),
        "roleplay" => "Worlds.Tag.Roleplay".AsLocale("Roleplay").Resolve(),
        "events" => "Worlds.Tag.Events".AsLocale("Events").Resolve(),
        _ => tag,
    };
}
