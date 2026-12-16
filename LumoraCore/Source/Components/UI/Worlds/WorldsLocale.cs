// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI.Worlds;

internal static class WorldsLocale
{
    public static readonly LocaleText Join = "Worlds.Published.Join".AsLocale("Join");
    public static readonly LocaleText Full = "Worlds.Published.Full".AsLocale("Full");

    public static readonly LocaleText Mature = "Worlds.Published.Badge.Mature".AsLocale("18+");
    private static readonly LocaleText DeviceStandalone = "Worlds.Device.Standalone.Short".AsLocale("Standalone");
    private static readonly LocaleText DevicePc = "Worlds.Device.Pc.Short".AsLocale("PC only");

    public static string DeviceWord(string? platform) => platform switch
    {
        "standalone" => DeviceStandalone.Resolve(),
        "pc" => DevicePc.Resolve(),
        _ => string.Empty,
    };

    public static readonly LocaleText Internet = "Worlds.Source.Internet".AsLocale("Internet");
    public static readonly LocaleText Local = "Worlds.Source.Local".AsLocale("Local");

    public static LocaleText SessionUsers(int active, int max)
        => "Worlds.Session.Users".AsLocale("{0}/{1} users", active, max);

    public static readonly LocaleText CreateTitle = "Worlds.Create.Title".AsLocale("New World");
    public static readonly LocaleText CreateTemplate = "Worlds.Create.Template".AsLocale("Start from");
    public static readonly LocaleText CreateMode = "Worlds.HostAs.Mode".AsLocale("Mode");
    public static readonly LocaleText CreateAccess = "Worlds.HostAs.Access".AsLocale("Who can join");
    public static readonly LocaleText CreateHost = "Worlds.Create.Host".AsLocale("Create & Host");
    public static readonly LocaleText NoManager = "Worlds.Create.NoManager".AsLocale("No world manager available.");
    public static readonly LocaleText HostFailed = "Worlds.Create.Failed".AsLocale("Failed to host world.");

    public static LocaleText Hosting(string name) => "Worlds.Create.Hosting".AsLocale("Hosting '{0}'…", name);

    public static LocaleText Hosted(string name, in LocaleText mode)
        => "Worlds.Create.Hosted".AsLocale("Now hosting '{0}' ({1}).", name, mode);

    public static readonly LocaleText ModeBuilder = "Worlds.Mode.Builder".AsLocale("Builder");
    public static readonly LocaleText ModeSocial = "Worlds.Mode.Social".AsLocale("Social");
    public static readonly LocaleText ModeEvent = "Worlds.Mode.Event".AsLocale("Event");

    public static LocaleText Mode(WorldMode mode) => mode switch
    {
        WorldMode.Builder => ModeBuilder,
        WorldMode.Social => ModeSocial,
        WorldMode.Event => ModeEvent,
        _ => LocaleText.Plain(mode.ToString()),
    };

    private static readonly LocaleText HintBuilder = "Worlds.Mode.Hint.Builder".AsLocale("Full editing");
    private static readonly LocaleText HintSocial = "Worlds.Mode.Hint.Social".AsLocale("No editing");
    private static readonly LocaleText HintEvent = "Worlds.Mode.Hint.Event".AsLocale("View only");

    public static LocaleText ModeHint(WorldMode mode) => mode switch
    {
        WorldMode.Builder => HintBuilder,
        WorldMode.Social => HintSocial,
        WorldMode.Event => HintEvent,
        _ => LocaleText.Empty,
    };

    public static readonly LocaleText TemplateHome = "Worlds.Template.LocalHome".AsLocale("Home Space");
    public static readonly LocaleText TemplateGrid = "Worlds.Template.Grid".AsLocale("Grid Space");
    public static readonly LocaleText TemplateScratch = "Worlds.Template.Scratch".AsLocale("Scratch Space");
    public static readonly LocaleText TemplateShaders = "Worlds.Template.Shaders".AsLocale("Shader Gallery");

    // template ids are data, a template without a line shows its id
    public static LocaleText Template(string template) => template switch
    {
        "LocalHome" => TemplateHome,
        "Grid" => TemplateGrid,
        "Scratch" => TemplateScratch,
        "Shaders" => TemplateShaders,
        _ => LocaleText.Plain(template),
    };
}
