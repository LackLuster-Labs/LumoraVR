// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core;

public static class GraphicsPresets
{
    public const int Custom = -1;
    public const int Count = 4;

    private readonly record struct Preset
    {
        public float? RenderScale { get; init; }
        public int AntiAliasing { get; init; }
        public int MaxTextureSize { get; init; }
        public float Bloom { get; init; }
        public float AmbientOcclusion { get; init; }
        public int EffectQuality { get; init; }
        public bool IndirectLighting { get; init; }
        public bool ScreenSpaceReflections { get; init; }
        public bool Reflections { get; init; }
        public int ShadowQuality { get; init; }
        public float ShadowDistance { get; init; }
        public int ShadowedLights { get; init; }
        public int HeadsetShadowedLights { get; init; }
        public int MovingShadowRate { get; init; }
        public float LodBias { get; init; }
        public float MeshLodThreshold { get; init; }
    }

    private static readonly Preset[] Desktop =
    {
        new() { AntiAliasing = 0, MaxTextureSize = 1024, ShadowDistance = 0.5f,
            MovingShadowRate = 5, LodBias = 0.5f, MeshLodThreshold = 4f },
        new() { AntiAliasing = 2, MaxTextureSize = 2048, Bloom = 0.25f, AmbientOcclusion = 1f,
            ShadowQuality = 1, ShadowDistance = 0.75f, ShadowedLights = 2, HeadsetShadowedLights = 1,
            MovingShadowRate = 10, LodBias = 0.75f, MeshLodThreshold = 2f },
        new() { AntiAliasing = 2, Bloom = 0.5f, AmbientOcclusion = 1f, EffectQuality = 1,
            IndirectLighting = true, Reflections = true, ShadowQuality = 2, ShadowDistance = 1f,
            ShadowedLights = 4, HeadsetShadowedLights = 2, MovingShadowRate = 15,
            LodBias = 1f, MeshLodThreshold = 1f },
        new() { AntiAliasing = 4, Bloom = 0.5f, AmbientOcclusion = 1f, EffectQuality = 2,
            IndirectLighting = true, ScreenSpaceReflections = true, Reflections = true,
            ShadowQuality = 3, ShadowDistance = 1.5f, ShadowedLights = 8, HeadsetShadowedLights = 4,
            MovingShadowRate = 0, LodBias = 1.5f, MeshLodThreshold = 0.5f },
    };

    public static string[] Labels => new[]
    {
        "Settings.Graphics.Preset.Low".AsLocale("Low").Resolve(),
        "Settings.Graphics.Preset.Medium".AsLocale("Medium").Resolve(),
        "Settings.Graphics.Preset.High".AsLocale("High").Resolve(),
        "Settings.Graphics.Preset.Ultra".AsLocale("Ultra").Resolve(),
    };

    public static int Current
    {
        get
        {
            for (int i = 0; i < Count; i++)
                if (Matches(ForDevice(i)))
                    return i;
            return Custom;
        }
    }

    public static void Apply(int index)
    {
        if ((uint)index >= Count)
            return;
        EngineSettings.Load();
        var preset = ForDevice(index);
        EngineSettings.ApplyBatch(() =>
        {
            if (preset.RenderScale is { } scale)
                EngineSettings.RenderScale = scale;
            // multisampling before the driver fallback, then the chosen effects - xlinka
            EngineSettings.AntiAliasing = preset.AntiAliasing;
            EngineSettings.HeadsetAntiAliasing = preset.AntiAliasing;
            EngineSettings.MaxTextureSize = preset.MaxTextureSize;
            EngineSettings.Bloom = preset.Bloom;
            EngineSettings.AmbientOcclusion = EngineSettings.AmbientOcclusionVR = preset.AmbientOcclusion;
            EngineSettings.AmbientOcclusionQuality = EngineSettings.AmbientOcclusionQualityVR = preset.EffectQuality;
            EngineSettings.ScreenSpaceIndirectLighting = EngineSettings.ScreenSpaceIndirectLightingVR = preset.IndirectLighting;
            EngineSettings.IndirectLightingQuality = EngineSettings.IndirectLightingQualityVR = preset.EffectQuality;
            EngineSettings.ScreenSpaceReflections = preset.ScreenSpaceReflections;
            EngineSettings.ReflectionsEnabled = preset.Reflections;
            EngineSettings.ShadowQuality = preset.ShadowQuality;
            EngineSettings.ShadowDistanceScale = preset.ShadowDistance;
            EngineSettings.ShadowedLights = preset.ShadowedLights;
            EngineSettings.ShadowedLightsVR = preset.HeadsetShadowedLights;
            EngineSettings.MovingShadowRate = preset.MovingShadowRate;
            EngineSettings.LodBias = preset.LodBias;
            EngineSettings.MeshLodThreshold = preset.MeshLodThreshold;
        });
        EngineSettings.Commit();
    }

    private static Preset ForDevice(int index)
    {
        var preset = Desktop[index];
        if (GraphicsPolicy.IsAndroid)
        {
            preset = preset with
            {
                RenderScale = index switch { 0 => 0.65f, 1 => 0.75f, 2 => 0.85f, _ => GraphicsPolicy.MaxRenderScale },
                AntiAliasing = index < 2 ? 0 : 2,
                MaxTextureSize = index switch { 0 => 512, 1 => 1024, _ => 2048 },
                LodBias = index switch { 0 => 0.5f, 1 => 0.65f, 2 => 0.8f, _ => 1f },
                MeshLodThreshold = index switch { 0 => 6f, 1 => 4f, 2 => 3f, _ => 2f },
                ShadowDistance = (index + 1) * 0.25f,
            };
        }
        int aa = GraphicsPolicy.LimitAntiAliasing(preset.AntiAliasing);
        bool effects = GraphicsPolicy.AllowsScreenEffects && !(EngineSettings.ScreenEffectsDriverFault && aa >= 2);
        return preset with
        {
            RenderScale = preset.RenderScale is { } scale ? GraphicsPolicy.LimitRenderScale(scale) : null,
            AntiAliasing = aa,
            MaxTextureSize = GraphicsPolicy.LimitTextureSize(preset.MaxTextureSize),
            Bloom = GraphicsPolicy.AllowsScreenEffects ? preset.Bloom : 0f,
            AmbientOcclusion = effects ? preset.AmbientOcclusion : 0f,
            IndirectLighting = effects && preset.IndirectLighting,
            ScreenSpaceReflections = GraphicsPolicy.AllowsScreenEffects && preset.ScreenSpaceReflections,
            Reflections = GraphicsPolicy.AllowsReflectionProbes && preset.Reflections,
            ShadowQuality = GraphicsPolicy.LimitShadowQuality(preset.ShadowQuality),
            ShadowDistance = GraphicsPolicy.LimitShadowDistanceScale(preset.ShadowDistance),
            ShadowedLights = GraphicsPolicy.LimitShadowedLights(preset.ShadowedLights),
            HeadsetShadowedLights = GraphicsPolicy.LimitShadowedLights(preset.HeadsetShadowedLights),
            LodBias = GraphicsPolicy.LimitLodBias(preset.LodBias),
            MeshLodThreshold = GraphicsPolicy.LimitMeshLodThreshold(preset.MeshLodThreshold),
        };
    }

    private static bool Matches(in Preset preset)
        => (!preset.RenderScale.HasValue || EngineSettings.RenderScale == preset.RenderScale.Value)
            && EngineSettings.AntiAliasing == preset.AntiAliasing
            && EngineSettings.HeadsetAntiAliasing == preset.AntiAliasing
            && EngineSettings.MaxTextureSize == preset.MaxTextureSize
            && EngineSettings.Bloom == preset.Bloom
            && EngineSettings.AmbientOcclusion == preset.AmbientOcclusion
            && EngineSettings.AmbientOcclusionVR == preset.AmbientOcclusion
            && EngineSettings.AmbientOcclusionQuality == preset.EffectQuality
            && EngineSettings.AmbientOcclusionQualityVR == preset.EffectQuality
            && EngineSettings.ScreenSpaceIndirectLighting == preset.IndirectLighting
            && EngineSettings.ScreenSpaceIndirectLightingVR == preset.IndirectLighting
            && EngineSettings.IndirectLightingQuality == preset.EffectQuality
            && EngineSettings.IndirectLightingQualityVR == preset.EffectQuality
            && EngineSettings.ScreenSpaceReflections == preset.ScreenSpaceReflections
            && EngineSettings.ReflectionsEnabled == preset.Reflections
            && EngineSettings.ShadowQuality == preset.ShadowQuality
            && EngineSettings.ShadowDistanceScale == preset.ShadowDistance
            && EngineSettings.ShadowedLights == preset.ShadowedLights
            && EngineSettings.ShadowedLightsVR == preset.HeadsetShadowedLights
            && EngineSettings.MovingShadowRate == preset.MovingShadowRate
            && EngineSettings.LodBias == preset.LodBias
            && EngineSettings.MeshLodThreshold == preset.MeshLodThreshold;
}
