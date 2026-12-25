// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components;

// Shared inspector rows must bind LocaleText for per-peer translation.
public static class RenderingLocale
{
    public static readonly LocaleText Yes = "Inspector.Lighting.Yes".AsLocale("yes");
    public static readonly LocaleText AverageLight = "Inspector.Lighting.AverageLight".AsLocale("Average light");
    public static LocaleText Linear(string r, string g, string b) => "Inspector.Lighting.Linear".AsLocale("{0} {1} {2} (linear)", r, g, b);

    public static readonly LocaleText AmbientActive = "Inspector.AmbientLight.Active".AsLocale("Active");
    public static readonly LocaleText AmbientOutranked = "Inspector.AmbientLight.Outranked".AsLocale("no, another ambient light outranks it");

    public static readonly LocaleText PostOutranked = "Inspector.PostProcessing.Outranked".AsLocale("no, another PostProcessing outranks it");
    public static readonly LocaleText PostOffInSettings = "Inspector.PostProcessing.OffInSettings".AsLocale("not for you, World Post Processing is off in your graphics settings");
    public static readonly LocaleText PostDraws = "Inspector.PostProcessing.Draws".AsLocale("Draws");
    public static readonly LocaleText PostNoMaterial = "Inspector.PostProcessing.NoMaterial".AsLocale("no, it has no material");
    public static readonly LocaleText ItemNothingPerItem = "Inspector.ItemPostProcessing.NothingPerItem".AsLocale("no, nothing on this slot works on an item");
    public static readonly LocaleText ItemPeoplesOff = "Inspector.ItemPostProcessing.PeoplesOff".AsLocale("no, this world has people's own effects turned off");
    public static readonly LocaleText ItemNotPerItem = "Inspector.ItemPostProcessing.NotPerItem".AsLocale("Not per item");

    public static readonly LocaleText SkyActive = "Inspector.Skybox.Active".AsLocale("Active sky");
    public static readonly LocaleText SkyOutranked = "Inspector.Skybox.Outranked".AsLocale("no, another Skybox outranks it");
    public static readonly LocaleText SkyMaterial = "Inspector.Skybox.Material".AsLocale("Material");
    public static readonly LocaleText SkyNoMaterial = "Inspector.Skybox.Material.None".AsLocale("none, the cubemap shows");
    public static readonly LocaleText SkyNotSkyMaterial = "Inspector.Skybox.Material.NotSky".AsLocale("not a sky material, the cubemap shows");
    public static readonly LocaleText SkyCubemap = "Inspector.Skybox.Cubemap".AsLocale("Cubemap");
    public static readonly LocaleText SkyNoCubemap = "Inspector.Skybox.Cubemap.None".AsLocale("none assigned");
    public static LocaleText SkyFaces(int size) => "Inspector.Skybox.Cubemap.Faces".AsLocale("{0} px faces", size);
    public static readonly LocaleText SkyNotLoaded = "Inspector.Skybox.Cubemap.NotLoaded".AsLocale("not loaded");
    public static readonly LocaleText SkyAmbient = "Inspector.Skybox.Ambient".AsLocale("Ambient");
    public static readonly LocaleText SkyFromSky = "Inspector.Skybox.FromSky".AsLocale("from sky");
    public static readonly LocaleText SkyFlatColor = "Inspector.Skybox.Ambient.Flat".AsLocale("flat color");
    public static readonly LocaleText SkyReflections = "Inspector.Skybox.Reflections".AsLocale("Reflections");
    public static readonly LocaleText SkyProbesOnly = "Inspector.Skybox.Reflections.Probes".AsLocale("probes and lights only");

    public static readonly LocaleText ProbeRow = "Inspector.ReflectionProbe.Probes".AsLocale("Probes");
    public static readonly LocaleText ProbeOn = "Inspector.ReflectionProbe.Probes.On".AsLocale("on");
    public static readonly LocaleText ProbeOffInSettings = "Inspector.ReflectionProbe.Probes.Off".AsLocale("off in settings, this probe is not rendering");
    public static readonly LocaleText ProbeFaceSize = "Inspector.ReflectionProbe.FaceSize".AsLocale("Face size");
    public static readonly LocaleText ProbeFaceSizeFixed = "Inspector.ReflectionProbe.FaceSize.Fixed".AsLocale("fixed by the renderer's reflection atlas");
    public static readonly LocaleText ProbeCost = "Inspector.ReflectionProbe.Cost".AsLocale("Cost");
    public static readonly LocaleText ProbeCostAlways = "Inspector.ReflectionProbe.Cost.Always".AsLocale("six scene renders per frame");
    public static LocaleText ProbeCostCubemap(int requested) => "Inspector.ReflectionProbe.Cost.Cubemap".AsLocale("one small box drawn per bake, {0} requested", requested);
    public static LocaleText ProbeCostBake(int requested) => "Inspector.ReflectionProbe.Cost.Bake".AsLocale("six scene renders per bake, {0} requested", requested);
    public static readonly LocaleText ProbeCubemap = "Inspector.ReflectionProbe.Cubemap".AsLocale("Cubemap");
    public static readonly LocaleText ProbeNoCubemap = "Inspector.ReflectionProbe.Cubemap.None".AsLocale("none set, the scene is captured once");
    public static LocaleText ProbeFaces(int size) => "Inspector.ReflectionProbe.Cubemap.Faces".AsLocale("{0} px faces", size);
    public static LocaleText ProbeFacesHdr(int size) => "Inspector.ReflectionProbe.Cubemap.FacesHdr".AsLocale("{0} px faces, HDR", size);
    public static readonly LocaleText ProbeCubemapLoading = "Inspector.ReflectionProbe.Cubemap.Loading".AsLocale("loading, the scene is captured once until then");
    public static readonly LocaleText ProbeRebake = "Inspector.ReflectionProbe.Rebake".AsLocale("Rebake now");
    public static readonly LocaleText ProbeLiveOn = "Inspector.ReflectionProbe.Live.On".AsLocale("Live scene capture: on");
    public static readonly LocaleText ProbeLiveOff = "Inspector.ReflectionProbe.Live.Off".AsLocale("Live scene capture: off");
    public static readonly LocaleText ProbeShowBall = "Inspector.ReflectionProbe.Ball.Show".AsLocale("Show chrome ball");
    public static readonly LocaleText ProbeHideBall = "Inspector.ReflectionProbe.Ball.Hide".AsLocale("Hide chrome ball");

    public static readonly LocaleText HarmonicsRow = "ProbeHarmonics.Source.Row".AsLocale("Read from");
    public static readonly LocaleText HarmonicsNone = "ProbeHarmonics.Source.None".AsLocale("nothing read yet");
    public static readonly LocaleText HarmonicsCubemap = "ProbeHarmonics.Source.Cubemap".AsLocale("the probe's cubemap");
    public static readonly LocaleText HarmonicsSky = "ProbeHarmonics.Source.Sky".AsLocale("the sky");
    public static readonly LocaleText HarmonicsSkyOnly = "ProbeHarmonics.Source.SkyOnly".AsLocale("the sky, which is all the probe captures");

    public static readonly LocaleText LodLevels = "LodGroup.Levels.Row".AsLocale("Levels");
    public static readonly LocaleText LodNoLevels = "LodGroup.Levels.None".AsLocale("none, this group does nothing");
    public static readonly LocaleText LodDistanceScale = "LodGroup.DistanceScale.Row".AsLocale("Distance scale");
    public static LocaleText LodDistanceScaleValue(string scale, string bias) => "LodGroup.DistanceScale.Value".AsLocale("{0}x (bias {1})", scale, bias);
    public static LocaleText LodLevel(int index) => "LodGroup.Level.Row".AsLocale("Level {0}", index);
    public static LocaleText LodBand(string begin, string end, int renderers) => "LodGroup.Level.Band".AsLocale(
        "{0} m to {1} m, {2, plural, one {# renderer} other {# renderers}}", begin, end, renderers);
    public static LocaleText LodBandEndless(string begin, int renderers) => "LodGroup.Level.BandEndless".AsLocale(
        "{0} m to infinity, {1, plural, one {# renderer} other {# renderers}}", begin, renderers);
    public static LocaleText LodBandShare(string begin, string end, string share, int renderers) => "LodGroup.Level.BandShare".AsLocale(
        "{0} m to {1} m (down to {2} of the view), {3, plural, one {# renderer} other {# renderers}}", begin, end, share, renderers);
    public static LocaleText LodBandShareEndless(string begin, string share, int renderers) => "LodGroup.Level.BandShareEndless".AsLocale(
        "{0} m to infinity (down to {1} of the view), {2, plural, one {# renderer} other {# renderers}}", begin, share, renderers);
    public static readonly LocaleText LodViewer = "LodGroup.Viewer.Row".AsLocale("Local viewer");
    public static readonly LocaleText LodNoViewer = "LodGroup.Viewer.None".AsLocale("no local viewer");
    public static LocaleText LodCulled(string distance) => "LodGroup.Viewer.Culled".AsLocale("culled at {0} m", distance);
    public static LocaleText LodAtLevel(int level, string distance) => "LodGroup.Viewer.Level".AsLocale("level {0} at {1} m", level, distance);

    public static readonly LocaleText ParticlesRow = "ParticleSystem.Inspector.Particles".AsLocale("Particles");
    public static readonly LocaleText EmittersRow = "ParticleSystem.Inspector.Emitters".AsLocale("Emitters");
    public static readonly LocaleText BuiltInDisc = "ParticleSystem.Inspector.BuiltInDisc".AsLocale("built-in disc");
    public static readonly LocaleText ModulesRow = "ParticleSystem.Inspector.Modules".AsLocale("Modules");
    public static LocaleText ModulesValue(int attached, int pipeline) => "ParticleSystem.Inspector.ModulesValue".AsLocale(
        "{0} attached, {1} in pipeline", attached, pipeline);
    public static readonly LocaleText StepRow = "ParticleSystem.Inspector.Step".AsLocale("Step");
    public static LocaleText StepFixed(string milliseconds) => "ParticleSystem.Inspector.StepFixed".AsLocale("fixed {0} ms", milliseconds);
    public static readonly LocaleText StepVariable = "ParticleSystem.Inspector.StepVariable".AsLocale("variable");
    public static readonly LocaleText ThreadingRow = "ParticleSystem.Inspector.Threading".AsLocale("Threading");
    public static readonly LocaleText ThreadingParallel = "ParticleSystem.Inspector.ThreadingParallel".AsLocale("parallel chunks");
    public static readonly LocaleText ThreadingInline = "ParticleSystem.Inspector.ThreadingInline".AsLocale("inline");
    public static readonly LocaleText RotationRow = "ParticleSystem.Inspector.Rotation".AsLocale("Rotation");
    public static readonly LocaleText RotationIntegrated = "ParticleSystem.Inspector.RotationIntegrated".AsLocale("integrated");
    public static readonly LocaleText RotationAtBirth = "ParticleSystem.Inspector.RotationAtBirth".AsLocale("set at birth");
    public static readonly LocaleText RotationOff = "ParticleSystem.Inspector.RotationOff".AsLocale("off");
    public static readonly LocaleText TrailsRow = "ParticleSystem.Inspector.Trails".AsLocale("Trails");
    public static readonly LocaleText RibbonsRow = "ParticleSystem.Inspector.Ribbons".AsLocale("Ribbons");
    public static LocaleText Strands(int live, int points) => "ParticleSystem.Inspector.Strands".AsLocale(
        "{0} live, {1, plural, one {# point} other {# points}}", live, points);
    public static readonly LocaleText FlipbookRow = "ParticleSystem.Inspector.Flipbook".AsLocale("Flipbook");
    public static LocaleText FlipbookValue(int columns, int rows, int frames) => "ParticleSystem.Inspector.FlipbookValue".AsLocale(
        "{0}x{1}, {2, plural, one {# frame} other {# frames}}", columns, rows, frames);
    public static readonly LocaleText LightCandidatesRow = "ParticleSystem.Inspector.LightCandidates".AsLocale("Light candidates");

    public static readonly LocaleText MirrorPower = "Mirror.Power".AsLocale("Mirror");
    public static readonly LocaleText MirrorResolution = "Mirror.Resolution".AsLocale("Resolution (longest side, per eye)");
    public static readonly LocaleText MirrorDistance = "Mirror.Distance".AsLocale("Distance");
    public static readonly LocaleText MirrorAspect = "Mirror.Aspect".AsLocale("Aspect ratio");
    public static readonly LocaleText MirrorReflection = "Mirror.Reflection".AsLocale("Reflection (Lite renders users only)");
    public static readonly LocaleText MirrorShadowsOn = "Mirror.Shadows.On".AsLocale("Shadows: On");
    public static readonly LocaleText MirrorShadowsOff = "Mirror.Shadows.Off".AsLocale("Shadows: Off");
    public static readonly LocaleText MirrorLightsOn = "Mirror.Lights.On".AsLocale("Lights: On");
    public static readonly LocaleText MirrorLightsOff = "Mirror.Lights.Off".AsLocale("Lights: Off");
    public static readonly LocaleText MirrorLiteOn = "Mirror.Lite.On".AsLocale("Lite: On");
    public static readonly LocaleText MirrorLiteOff = "Mirror.Lite.Off".AsLocale("Lite: Off");
    public static LocaleText MirrorRendering(int width, int height) => "Mirror.Rendering".AsLocale("Rendering {0} x {1}", width, height);
    public static LocaleText MirrorRenderingPerEye(int width, int height) => "Mirror.Rendering.PerEye".AsLocale("Rendering {0} x {1} per eye", width, height);
    public static readonly LocaleText MirrorPaused = "Mirror.Paused".AsLocale("Reflection paused");
}
