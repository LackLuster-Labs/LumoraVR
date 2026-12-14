// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components;

// Authority-built wizard rows must bind LocaleText for per-peer translation.
public static class WizardLocale
{
    public static readonly LocaleText Actions = "Wizard.Section.Actions".AsLocale("Actions");
    public static LocaleText Selected(string name) => "Wizard.Section.Selected".AsLocale("Selected: {0}", name);
    public static LocaleText Audit(int count) => "Wizard.Section.Audit".AsLocale("Audit ({0})", count);
    public static readonly LocaleText RunAudit = "Wizard.RunAudit".AsLocale("Run audit");
    public static readonly LocaleText HidingNothing = "Wizard.HidingNothing".AsLocale("Hiding nothing");
    public static readonly LocaleText IncludeDisabled = "Wizard.IncludeDisabled".AsLocale("Include disabled");
    public static readonly LocaleText JumpHere = "Wizard.JumpHere".AsLocale("Jump here");

    public static readonly LocaleText ProbeTitle = "ReflectionProbeWizard.Title".AsLocale("Reflection Probes");
    public static readonly LocaleText ProbeWorld = "ReflectionProbeWizard.Section.World".AsLocale("World lighting");
    public static readonly LocaleText ProbeSection = "ReflectionProbeWizard.Section.Probes".AsLocale("Probes");
    public static readonly LocaleText ReflectionsOn = "ReflectionProbeWizard.Info.ReflectionsOn".AsLocale("Reflections: on");
    public static readonly LocaleText ReflectionsOff = "ReflectionProbeWizard.Info.ReflectionsOff".AsLocale(
        "Reflections: OFF in settings - no probe renders");
    public static readonly LocaleText SkyNone = "ReflectionProbeWizard.Info.SkyNone".AsLocale("Sky: none (no sky reflection)");
    public static LocaleText SkyReflects(string sky) => "ReflectionProbeWizard.Info.SkyReflects".AsLocale("Sky: {0} (reflects)", sky);
    public static LocaleText SkyNoReflection(string sky) => "ReflectionProbeWizard.Info.SkyNoReflection".AsLocale(
        "Sky: {0} (no sky reflection)", sky);
    public static LocaleText ProbesFound(int count) => "ReflectionProbeWizard.Info.Found".AsLocale("Probes found: {0}", count);
    public static LocaleText AlwaysUpdate(int count) => "ReflectionProbeWizard.Info.Always".AsLocale(
        "Always-update: {0, plural, =0 {0} other {# (6 renders each, every frame)}}", count);
    public static readonly LocaleText BakeAll = "ReflectionProbeWizard.Action.BakeAll".AsLocale("Bake all probes");
    public static readonly LocaleText ShowVolumes = "ReflectionProbeWizard.Action.ShowVolumes".AsLocale("Show all volumes");
    public static readonly LocaleText HideVolumes = "ReflectionProbeWizard.Action.HideVolumes".AsLocale("Hide all volumes");
    public static readonly LocaleText ClearTest = "ReflectionProbeWizard.Action.ClearTest".AsLocale("Remove test spheres");
    public static readonly LocaleText NoProbes = "ReflectionProbeWizard.List.None".AsLocale("No reflection probes under this root.");
    public static readonly LocaleText Unlimited = "ReflectionProbeWizard.Reach.Unlimited".AsLocale("unlimited");

    // reach is the Unlimited line or a distance, the two flags are "yes" or "no"
    public static LocaleText ProbeRow(string name, string size, string mode, LocaleText reach, bool interior, bool disabled)
        => "ReflectionProbeWizard.Probe".AsLocale(
            "{0}   {1}   {2}   reach {3}{4, select, yes {   interior} other {}}{5, select, yes {   DISABLED} other {}}",
            name, size, mode, reach, interior ? "yes" : "no", disabled ? "yes" : "no");

    public static LocaleText CaptureAt(string at) => "ReflectionProbeWizard.Info.CaptureAt".AsLocale("Capture at: {0}", at);
    public static LocaleText Box(string size) => "ReflectionProbeWizard.Info.Box".AsLocale("Box: {0}", size);
    public static LocaleText Blend(float metres) => "ReflectionProbeWizard.Info.Blend".AsLocale("Blend: {0:0.##}m", metres);
    public static LocaleText Ambient(string mode) => "ReflectionProbeWizard.Info.Ambient".AsLocale("Ambient: {0}", mode);
    public static readonly LocaleText Bake = "ReflectionProbeWizard.Action.Bake".AsLocale("Bake this probe");
    public static readonly LocaleText Gizmo = "ReflectionProbeWizard.Action.Gizmo".AsLocale("Toggle its gizmo");
    public static readonly LocaleText TestSphere = "ReflectionProbeWizard.Action.Test".AsLocale("Drop chrome test sphere");
    public static readonly LocaleText Refit = "ReflectionProbeWizard.Action.Refit".AsLocale("Refit box to parent bounds");
    public static readonly LocaleText Interior = "ReflectionProbeWizard.Action.Interior".AsLocale("Toggle Interior");
    public static readonly LocaleText Once = "ReflectionProbeWizard.Action.Once".AsLocale("Set update mode Once");
    public static readonly LocaleText Live = "ReflectionProbeWizard.Action.Live".AsLocale("Live scene capture");

    public static readonly LocaleText AuditReflectionsOff = "ReflectionProbeWizard.Audit.ReflectionsOff".AsLocale(
        "Reflections are OFF in settings. No probe renders at all until that is back on.");
    public static readonly LocaleText AuditNoProbes = "ReflectionProbeWizard.Audit.None".AsLocale("No probes under this root.");
    public static LocaleText AuditZeroAxis(string name) => "ReflectionProbeWizard.Audit.ZeroAxis".AsLocale(
        "{0}: box has a zero or near-zero axis, so it influences nothing.", name);
    public static LocaleText AuditOwnSlot(string name) => "ReflectionProbeWizard.Audit.OwnSlot".AsLocale(
        "{0}: a renderer sits on the PROBE'S OWN SLOT. Its capture is shot from inside that geometry. Move it to a child on the temp layer.", name);
    public static LocaleText AuditAlways(string name) => "ReflectionProbeWizard.Audit.Always".AsLocale(
        "{0}: update mode Always re-renders the scene six times every frame.", name);
    public static LocaleText AuditReach(string name, float reach, float half) => "ReflectionProbeWizard.Audit.Reach".AsLocale(
        "{0}: MaxDistance {1:0.#}m is shorter than the box half-extent {2:0.#}m, so the far part of its own volume gets nothing.",
        name, reach, half);
    public static LocaleText AuditSeam(string name) => "ReflectionProbeWizard.Audit.Seam".AsLocale(
        "{0}: blend distance 0 with other probes present gives a hard seam at its edge.", name);
    public static LocaleText AuditUnlit(string name) => "ReflectionProbeWizard.Audit.Unlit".AsLocale(
        "{0}: interior with ambient Disabled leaves the inside unlit by anything.", name);
    public static LocaleText AuditOverlap(string name, string other, float apart) => "ReflectionProbeWizard.Audit.Overlap".AsLocale(
        "{0} and {1} are {2:0.##}m apart. Overlapping probes fight and the winner is not yours to choose.", name, other, apart);
    public static readonly LocaleText AuditProbesClean = "ReflectionProbeWizard.Audit.Clean".AsLocale("No problems found.");

    public static readonly LocaleText LightingTitle = "LightingWizard.Title".AsLocale("Lighting");
    public static readonly LocaleText Global = "LightingWizard.Section.Global".AsLocale("Global");
    public static readonly LocaleText Cost = "LightingWizard.Section.Cost".AsLocale("Cost");
    public static readonly LocaleText LightsSection = "LightingWizard.Section.Lights".AsLocale("Lights");

    public static LocaleText ShadowQualityName(int quality) => quality switch
    {
        0 => "LightingWizard.Quality.Hard".AsLocale("Hard"),
        2 => "LightingWizard.Quality.SoftMedium".AsLocale("Soft Medium"),
        3 => "LightingWizard.Quality.SoftHigh".AsLocale("Soft High"),
        _ => "LightingWizard.Quality.SoftLow".AsLocale("Soft Low"),
    };

    public static LocaleText ShadowQuality(LocaleText quality) => "LightingWizard.Info.Quality".AsLocale("Shadow quality: {0}", quality);
    public static LocaleText ShadowDistance(float scale) => "LightingWizard.Info.Distance".AsLocale("Shadow distance: {0:0.##}x", scale);
    public static LocaleText ShadowedLights(int desktop, int headset) => "LightingWizard.Info.Shadowed".AsLocale(
        "Shadowed lights: {0} desktop, {1} headset", desktop, headset);
    public static readonly LocaleText CycleQuality = "LightingWizard.Action.Quality".AsLocale("Shadow quality: cycle");
    public static LocaleText LightCount(int lights, int free, int casting) => "LightingWizard.Info.Lights".AsLocale(
        "Lights: {0}  ({1} free, {2} casting)", lights, free, casting);
    public static LocaleText Passes(int passes) => "LightingWizard.Info.Passes".AsLocale("Shadow passes / frame: {0}", passes);
    public static LocaleText CastingNow(int granted, int candidates, int budget) => "LightingWizard.Info.Casting".AsLocale(
        "Casting now: {0} of {1} point/spot lights in reach (budget {2})", granted, candidates, budget);
    public static readonly LocaleText NearlyFree = "LightingWizard.Info.Free".AsLocale(
        "An unshadowed light is nearly free. The passes above are the cost.");
    public static readonly LocaleText AllOffButton = "LightingWizard.Button.AllOff".AsLocale("Shadows off, everything (A/B the cost)");
    public static readonly LocaleText AllOnButton = "LightingWizard.Action.AllOn".AsLocale("Shadows on, everything");
    public static readonly LocaleText FadeAllButton = "LightingWizard.Button.FadeAll".AsLocale("Fade distant shadows (8m) on all lamps");
    public static readonly LocaleText NoLights = "LightingWizard.List.None".AsLocale("No lights under this root.");

    // cost is "free", "cascades" or "passes" with the count beside it, the two flags are "yes" or "no"
    public static LocaleText LightRow(string name, string type, string cost, int count, float fade, bool disabled)
        => "LightingWizard.Light".AsLocale(
            "{0}   {1}   {2, select, free {free} cascades {{3, plural, one {# cascade} other {# cascades}}} other {{3, plural, one {# pass} other {# passes}}}}{4, select, yes {   fade {5:0.#}m} other {}}{6, select, yes {   DISABLED} other {}}",
            name, type, cost, count, fade > 0f ? "yes" : "no", fade, disabled ? "yes" : "no");

    public static LocaleText Shadows(string mode) => "LightingWizard.Info.Shadows".AsLocale("Shadows: {0}", mode);
    public static LocaleText Strength(float strength) => "LightingWizard.Info.Strength".AsLocale("Strength: {0:0.##}", strength);
    public static LocaleText Range(float range) => "LightingWizard.Info.Range".AsLocale("Range: {0:0.#}m", range);
    public static LocaleText Cascades(string splits, float distance) => "LightingWizard.Info.Cascades".AsLocale(
        "Cascades: {0} over {1:0.#}m", splits, distance);
    public static readonly LocaleText ToggleShadow = "LightingWizard.Action.Toggle".AsLocale("Toggle its shadow");
    public static readonly LocaleText CycleShadow = "LightingWizard.Button.Cycle".AsLocale("Cycle Hard / Soft / None");
    public static readonly LocaleText FadeShadow = "LightingWizard.Button.Fade".AsLocale("Fade its shadow at 8m");
    public static readonly LocaleText ToSpot = "LightingWizard.Button.ToSpot".AsLocale("Convert to spot (half the shadow cost)");
    public static readonly LocaleText HalveCascades = "LightingWizard.Button.Halve".AsLocale("Halve its cascade distance");

    public static LocaleText AuditSunFar(string name, float distance) => "LightingWizard.Audit.SunFar".AsLocale(
        "{0}: sun casts out to {1:0}m. Distance is the knob that matters - halving it halves the cost.", name, distance);
    public static LocaleText AuditFourShort(string name) => "LightingWizard.Audit.FourShort".AsLocale(
        "{0}: four cascades over a short distance. On a screen that is a quarter to two thirds more caster draws than two. Headsets draw four either way.", name);
    public static LocaleText AuditNoFade(string name) => "LightingWizard.Audit.NoFade".AsLocale(
        "{0}: point light casting with no shadow fade. Six cube faces re-rendered from any distance, forever.", name);
    public static LocaleText AuditShortPoint(string name) => "LightingWizard.Audit.ShortPoint".AsLocale(
        "{0}: a short-range point light paying six passes. A spot costs one.", name);
    public static LocaleText AuditDisabled(string name) => "LightingWizard.Audit.Disabled".AsLocale(
        "{0}: disabled but still configured to cast. Harmless now, a cost the moment it is enabled.", name);
    public static LocaleText AuditZeroStrength(string name) => "LightingWizard.Audit.ZeroStrength".AsLocale(
        "{0}: shadow strength is zero, so its shadow is invisible. It no longer renders one, but the setting reads as if it does.", name);
    public static LocaleText AuditSuns(int count) => "LightingWizard.Audit.Suns".AsLocale(
        "{0} directional lights. Each one is a full cascade set over the whole world.", count);
    public static readonly LocaleText AuditLightsClean = "LightingWizard.Audit.Clean".AsLocale("Nothing costly found.");
}
