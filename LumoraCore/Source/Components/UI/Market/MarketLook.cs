// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Globalization;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

internal static class MarketLook
{
    public static color Hue => ActionColour.Of(ActionColour.Market);

    // coins are a value and not an action, so a gold apart from the twelve
    public static readonly color Coin = ActionColour.Shade(0.86f, 0.15f, 88f);

    public static readonly string[] Kinds =
    {
        MarketKinds.Avatar, MarketKinds.Accessory, MarketKinds.Object, MarketKinds.Shader,
        MarketKinds.Material, MarketKinds.Tool, MarketKinds.Script, MarketKinds.Audio,
    };

    public static string IconOf(string? kind) => kind switch
    {
        MarketKinds.Accessory => "accessory",
        MarketKinds.Object => "package",
        MarketKinds.Shader => "laser",
        MarketKinds.Material => "material",
        MarketKinds.Tool => "wrench",
        MarketKinds.Script => "prompt",
        MarketKinds.Audio => "volume",
        _ => "avatar",
    };

    public static LocaleText Many(string? kind) => kind switch
    {
        MarketKinds.Accessory => MarketLocale.Accessories,
        MarketKinds.Object => MarketLocale.Objects,
        MarketKinds.Shader => MarketLocale.Shaders,
        MarketKinds.Material => MarketLocale.Materials,
        MarketKinds.Tool => MarketLocale.Tools,
        MarketKinds.Script => MarketLocale.Scripts,
        MarketKinds.Audio => MarketLocale.Audio,
        _ => MarketLocale.Avatars,
    };

    public static LocaleText One(string? kind) => kind switch
    {
        MarketKinds.Accessory => MarketLocale.Accessory,
        MarketKinds.Object => MarketLocale.Object,
        MarketKinds.Shader => MarketLocale.Shader,
        MarketKinds.Material => MarketLocale.Material,
        MarketKinds.Tool => MarketLocale.Tool,
        MarketKinds.Script => MarketLocale.Script,
        MarketKinds.Audio => MarketLocale.AudioOne,
        _ => MarketLocale.Avatar,
    };

    public static LocaleText LineOf(string? kind) => kind switch
    {
        MarketKinds.Accessory => MarketLocale.AccessoriesLine,
        MarketKinds.Object => MarketLocale.ObjectsLine,
        MarketKinds.Shader => MarketLocale.ShadersLine,
        MarketKinds.Material => MarketLocale.MaterialsLine,
        MarketKinds.Tool => MarketLocale.ToolsLine,
        MarketKinds.Script => MarketLocale.ScriptsLine,
        MarketKinds.Audio => MarketLocale.AudioLine,
        _ => MarketLocale.AvatarsLine,
    };

    public static LocaleText EmptyOf(string? kind) => kind switch
    {
        MarketKinds.Accessory => MarketLocale.EmptyAccessories,
        MarketKinds.Object => MarketLocale.EmptyObjects,
        MarketKinds.Shader => MarketLocale.EmptyShaders,
        MarketKinds.Material => MarketLocale.EmptyMaterials,
        MarketKinds.Tool => MarketLocale.EmptyTools,
        MarketKinds.Script => MarketLocale.EmptyScripts,
        MarketKinds.Audio => MarketLocale.EmptyAudio,
        _ => MarketLocale.EmptyAvatars,
    };

    public static LocaleText LockLine(MarketCard card) => !card.Locked ? MarketLocale.OpenLock
        : card.Kind != MarketKinds.Avatar ? MarketLocale.LockedThing
        : card.PartsAllowed ? MarketLocale.LockedParts : MarketLocale.LockedWear;

    public static string Handle(string handle) => "@" + handle;

    public static string Amount(long amount) => amount.ToString("N0", PlayerCulture.Current);

    // 1.2k past a thousand, cards are narrow
    public static string Short(long count) => count < 1000 ? count.ToString(PlayerCulture.Current)
        : count < 1_000_000 ? (count / 1000.0).ToString(count < 10_000 ? "0.#" : "0", PlayerCulture.Current) + "k"
        : (count / 1_000_000.0).ToString("0.#", PlayerCulture.Current) + "M";

    public static string Size(long bytes) => bytes < 1024 * 1024
        ? (bytes / 1024.0).ToString("0", PlayerCulture.Current) + " KB"
        : (bytes / (1024.0 * 1024.0)).ToString("0.0", PlayerCulture.Current) + " MB";
}
