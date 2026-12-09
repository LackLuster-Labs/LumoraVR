// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components;

internal static class LightBakingLocale
{
    public static readonly LocaleText Title = "LightBaking.Title".AsLocale("Light Baking");
    public static readonly LocaleText Setup = "LightBaking.Setup".AsLocale("1. Choose what to bake");
    public static readonly LocaleText Review = "LightBaking.Review".AsLocale("2. Review and bake");
    public static readonly LocaleText Scope = "LightBaking.Scope".AsLocale("Room or world root");
    public static readonly LocaleText Existing = "LightBaking.Existing".AsLocale("Existing bake");
    public static readonly LocaleText Quality = "LightBaking.Quality".AsLocale("Quality");
    public static readonly LocaleText TexelSize = "LightBaking.TexelSize".AsLocale("Metres per texel");
    public static readonly LocaleText Bounces = "LightBaking.Bounces".AsLocale("Light bounces");
    public static readonly LocaleText Directional = "LightBaking.Directional".AsLocale("Support normal maps");
    public static readonly LocaleText Interior = "LightBaking.Interior".AsLocale("Interior");
    public static readonly LocaleText SkyFromWorld = "LightBaking.SkyFromWorld".AsLocale("Light from the world's sky");
    public static readonly LocaleText LightMode = "LightBaking.LightMode".AsLocale("This light's bake mode");
    public static readonly LocaleText DynamicShadows = "LightBaking.DynamicShadows".AsLocale("Keep live shadows for this light");
    public static readonly LocaleText Draft = "LightBaking.Draft".AsLocale("Quick preview");
    public static readonly LocaleText Balanced = "LightBaking.Balanced".AsLocale("Balanced");
    public static readonly LocaleText Detailed = "LightBaking.Detailed".AsLocale("Detailed");
    public static readonly LocaleText Next = "LightBaking.Next".AsLocale("Review bake");
    public static readonly LocaleText Back = "LightBaking.Back".AsLocale("Back to settings");
    public static readonly LocaleText Bake = "LightBaking.Bake".AsLocale("Bake lighting");
    public static readonly LocaleText Settings = "LightBaking.Settings".AsLocale("Baking wizard…");
    public static readonly LocaleText Cancel = "LightBaking.Cancel".AsLocale("Cancel bake");
    public static readonly LocaleText Clear = "LightBaking.Clear".AsLocale("Clear baked lighting");
    public static readonly LocaleText Inspect = "LightBaking.Inspect".AsLocale("Inspect bake settings");
    public static readonly LocaleText ScopeHelp = "LightBaking.ScopeHelp".AsLocale("Drop a room or world reference into the root field.");
    public static readonly LocaleText StaticHelp = "LightBaking.StaticHelp".AsLocale("Geometry included in this bake must stay still.");
    public static readonly LocaleText Exclusions = "LightBaking.Exclusions".AsLocale("Avatars, physics objects and editor panels are excluded.");
    public static readonly LocaleText SaveHelp = "LightBaking.SaveHelp".AsLocale("Save the world after baking to keep the result.");
    public static readonly LocaleText PauseHelp = "LightBaking.PauseHelp".AsLocale("Bake in desktop mode. The view can pause while baking.");
    public static readonly LocaleText Ready = "LightBaking.Ready".AsLocale("Ready to bake");
    public static readonly LocaleText HostOnly = "LightBaking.HostOnly".AsLocale("The session host must run the bake.");
    public static readonly LocaleText EditingOff = "LightBaking.EditingOff".AsLocale("World editing is disabled in this session.");
    public static readonly LocaleText BadScope = "LightBaking.BadScope".AsLocale("Choose an editable room or world root in this world.");
    public static readonly LocaleText LightOutside = "LightBaking.LightOutside".AsLocale("Choose a root that contains this light.");
    public static readonly LocaleText LightExcluded = "LightBaking.LightExcluded".AsLocale("This light is disabled, protected, moving, or assigned to another bake.");
    public static readonly LocaleText NoMeshes = "LightBaking.NoMeshes".AsLocale("No static meshes are available under this root.");
    public static readonly LocaleText WrongBake = "LightBaking.WrongBake".AsLocale("The existing bake belongs to a different root.");
    public static readonly LocaleText Realtime = "LightBaking.Realtime".AsLocale("This light is set to Realtime. Choose Static or Indirect to bake it.");
    public static readonly LocaleText NewBake = "LightBaking.NewBake".AsLocale("A new bake will be created when you start.");
    public static readonly LocaleText NoSetup = "LightBaking.NoSetup".AsLocale("Not set up; Bake lighting opens the wizard.");
    public static LocaleText Meshes(int count) => "LightBaking.Meshes".AsLocale("{0} static mesh renderer(s)", count);
    public static LocaleText Lights(int count) => "LightBaking.Lights".AsLocale("{0} light(s) contributing to the bake", count);
    public static LocaleText LeftOut(int count) => "LightBaking.LeftOut".AsLocale("{0} renderer(s) excluded or assigned to another bake", count);
    public static LocaleText ProbeLit(int count) => "LightBaking.ProbeLit".AsLocale("{0} renderer(s) kept out of the bake by their own settings, lit by its probes", count);
    public static LocaleText ScopeName(string name) => "LightBaking.ScopeName".AsLocale("Bake root: {0}", name);
    public static LocaleText ForLight(string name) => "LightBaking.ForLight".AsLocale("Light: {0}", name);
    public static LocaleText Refused(string message) => "LightBaking.Refused".AsLocale("Could not start the bake: {0}", message);
}
