// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI.Listing;
using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI;

public sealed partial class SettingsScreen
{
    private ListingChoice? _graphicsPresetChoice;
    private int _graphicsPreset = int.MinValue;

    private const string GraphicsPath = "graphics";
    private const string DesktopViewPath = "graphics.desktop";
    private const string HeadsetViewPath = "graphics.vr";
    private const string DetailPath = "graphics.detail";
    private const string AvatarDetailPath = "graphics.avatars";

    // the desktop window and the headset eyes are different viewports. a setting only one of them reads goes on that
    // page, anything the world, the lights or every viewport reads goes on the two shared ones - xlinka
    private void BuildGraphics()
    {
        const string path = GraphicsPath;
        bool both = HasDesktopWindow && DrawsOwnScreen;
        Describe(path, "Settings.Page.Graphics.Blurb".AsLocale("How Lumora looks and how hard your graphics card works"));
        if (Engine.IsHandheld)
            AddPage(path, DesktopViewPath, "phone", "Settings.Page.PhoneView".AsLocale("Screen"),
                "Settings.Page.PhoneView.Blurb".AsLocale("Frame rate, field of view and how sharp the picture is"));
        else
            AddPage(path, DesktopViewPath, "desktop", "Settings.Page.DesktopView".AsLocale("Desktop"),
                "Settings.Page.DesktopView.Blurb".AsLocale("Your window while you play on the screen. The headset has its own page"),
                card: both ? "Settings.Page.DesktopView.Card".AsLocale("Window, frame rate, field of view, sharpness") : "Settings.Graphics.Section.Window".AsLocale("Window and frame rate"));
        AddPage(path, HeadsetViewPath, "vr-controller", "Settings.Page.HeadsetView".AsLocale("VR"),
            HasDesktopWindow ? "Settings.Page.HeadsetView.Blurb".AsLocale("Only what you see in the headset. The window on your screen has its own page")
                : "Settings.Page.HeadsetView.BlurbAlone".AsLocale("How sharp the picture in your headset is"),
            card: both ? "Settings.Page.HeadsetView.Card".AsLocale("Sharpness, light and shadows in your headset")
                : HasDesktopWindow ? "Settings.Graphics.Section.Light".AsLocale("Light and shadows") : default);
        AddPage(path, DetailPath, "eye", "Settings.Page.Detail".AsLocale("Detail & Shadows"),
            both ? "Settings.Page.Detail.Blurb".AsLocale("Textures, shadows and effects of a world, for your window and the headset")
                : "Settings.Page.Detail.BlurbAlone".AsLocale("Textures, shadows and effects of a world"),
            card: both ? "Settings.Page.Detail.Card".AsLocale("Textures, shadows and effects, for both") : default);
        AddPage(path, AvatarDetailPath, "avatar", "Settings.Page.AvatarDetail".AsLocale("Avatars"),
            both ? "Settings.Page.AvatarDetail.Blurb".AsLocale("How many other people draw in full and how far, for your window and the headset")
                : "Settings.Page.AvatarDetail.BlurbAlone".AsLocale("How many other people draw in full and how far"),
            card: "Settings.Page.AvatarDetail.Card".AsLocale("How many draw in full and how far"));

        Header(path, "Quality", "Settings.Graphics.Section.Quality".AsLocale("Quality"));
        BuildGraphicsPresets();
        _entries.Add(path, new ListingCustom("videomemory", KindVideoMemory, "Settings.Graphics.VideoMemory".AsLocale("Video Memory"))
        {
            DetailText = "Settings.Graphics.VideoMemory.Hint".AsLocale("What the worlds you have open keep on your graphics card right now"),
        });
        Cards(path, "Settings.Graphics.Section.Yourself".AsLocale("Set it up yourself"));
        if (both)
        {
            Header(path, "Trouble", "Settings.Graphics.Section.Trouble".AsLocale("When something looks wrong"));
            // only read at start-up. standalone builds always draw on the main thread
            Toggle(path, "renderthread", "Settings.Graphics.SeparateRenderThread".AsLocale("Separate Render Thread"),
                () => EngineSettings.SeparateRenderThread, v => EngineSettings.SeparateRenderThread = v,
                "Settings.Graphics.SeparateRenderThread.Hint".AsLocale("Draws on a thread of its own, so the game has more time for each frame. Turn it off if the picture misbehaves. While it is on fluids draw but don't move. Takes effect after a restart"));
        }

        BuildDesktopViewPage();
        BuildHeadsetViewPage();
        BuildDetailPage();
        BuildAvatarDetailPage();
    }

    private void BuildDesktopViewPage()
    {
        const string path = DesktopViewPath;
        if (HasDesktopWindow || DrawsOwnScreen)
            Header(path, "Display", HasDesktopWindow ? "Settings.Graphics.Section.Window".AsLocale("Window and frame rate")
                : "Settings.Graphics.Section.Display".AsLocale("Display"));
        if (HasDesktopWindow)
        {
            Toggle(path, "vsync", "Settings.Graphics.VSync".AsLocale("VSync"), () => EngineSettings.VSync, v => EngineSettings.VSync = v,
                "Settings.Graphics.VSync.Hint".AsLocale("Frames wait for your screen, so the picture doesn't tear"));
            Toggle(path, "fullscreen", "Settings.Graphics.Fullscreen".AsLocale("Fullscreen"), () => EngineSettings.Fullscreen, v => EngineSettings.Fullscreen = v);
            _entries.Add(path, new ListingDropdown("resolution", "Settings.Graphics.Resolution".AsLocale("Resolution"))
            {
                Options = ResolutionOptionLabels(),
                Read = () => ResolutionIndex(EngineSettings.ResolutionHeight),
                Write = index =>
                {
                    var options = EngineSettings.ResolutionHeightOptions;
                    if (index >= 0 && index < options.Length)
                        EngineSettings.ResolutionHeight = options[index];
                },
                DetailText = "Settings.Graphics.Resolution.Hint".AsLocale("How big the window is. In fullscreen, how sharp the world draws"),
            });
        }
        if (DrawsOwnScreen)
        {
            Slider(path, "fps", "Settings.Graphics.FpsLimit".AsLocale("FPS Limit"), SettingsCatalog.MaxFps,
                () => EngineSettings.MaxFps, v => EngineSettings.MaxFps = (int)v,
                v => v <= 0f ? OffLabel.Resolve() : $"{(int)v}");
        }
        if (HasDesktopWindow)
        {
            // caps the loop while unfocused or minimized, vsync stops throttling there
            Slider(path, "bgfps", "Settings.Graphics.BackgroundFps".AsLocale("Background FPS"), SettingsCatalog.BackgroundFps,
                () => EngineSettings.BackgroundFps, v => EngineSettings.BackgroundFps = (int)v,
                v => v <= 0f ? OffLabel.Resolve() : $"{(int)v}").DetailText =
                "Settings.Graphics.BackgroundFps.Hint".AsLocale("The limit while another window is in front");
        }

        if (DrawsOwnScreen)
        {
            Header(path, "View", "Settings.Graphics.Section.View".AsLocale("View"));
            // vertical degrees, what the camera takes
            Slider(path, "fov", "Settings.Graphics.FieldOfView".AsLocale("Field of View"), SettingsCatalog.FieldOfView,
                () => EngineSettings.FieldOfView, v => EngineSettings.FieldOfView = v, v => $"{v:0}°");
            if (HasDesktopWindow)
                Opens(path, "viewzoomset", "Settings.Graphics.ViewZoomSet".AsLocale("Zoom View"),
                    "Settings.Graphics.ViewZoomSet.Hint".AsLocale("What the Zoom View key does, how far it goes and where it stops"),
                    () => $"{EngineSettings.ViewZoom:0.##}x", BuildZoomRows);
        }

        if (DrawsOwnScreen || HasDesktopWindow)
            Header(path, "Sharpness", "Settings.Graphics.Section.Sharpness".AsLocale("Sharpness"));
        if (DrawsOwnScreen)
        {
            RenderScaleRow(path);
            Toggle(path, "dynres", "Settings.Graphics.DynamicResolution".AsLocale("Dynamic Resolution"),
                () => EngineSettings.DynamicResolution, v => EngineSettings.DynamicResolution = v,
                "Settings.Graphics.DynamicResolution.Hint".AsLocale("Draws less sharp by itself while frames are slow, never sharper than Render Scale"));
        }
        if (HasDesktopWindow)
        {
            // desktop only, does nothing at 100% scale or above. not in a headset, see EngineSettings.Upscaler
            _entries.Add(path, new ListingChoice("upscaler", "Settings.Graphics.Upscaler".AsLocale("Upscaler"))
            {
                Options = new[] { EngineSettings.DescribeUpscaler(0), EngineSettings.DescribeUpscaler(1), EngineSettings.DescribeUpscaler(2) },
                Read = () => EngineSettings.Upscaler,
                Write = index => EngineSettings.Upscaler = index,
                DetailText = "Settings.Graphics.Upscaler.Hint".AsLocale("Wins some sharpness back while the world draws below 100%"),
            });
        }
        if (DrawsOwnScreen)
            AntiAliasingRow(path, "aa", "Settings.Graphics.AntiAliasing".AsLocale("Anti-Aliasing"),
                () => EngineSettings.AntiAliasing, value => EngineSettings.AntiAliasing = value);

        if (HasDesktopWindow)
        {
            Header(path, "Light", "Settings.Graphics.Section.Light".AsLocale("Light and shadows"));
            AmbientOcclusionRows(path, "ao", "aoquality",
                () => EngineSettings.AmbientOcclusion, v => EngineSettings.AmbientOcclusion = v,
                () => EngineSettings.AmbientOcclusionQuality, index => EngineSettings.AmbientOcclusionQuality = index);
            IndirectLightingRows(path, "ssil", "ssilquality",
                () => EngineSettings.ScreenSpaceIndirectLighting, v => EngineSettings.ScreenSpaceIndirectLighting = v,
                () => EngineSettings.IndirectLightingQuality, index => EngineSettings.IndirectLightingQuality = index);
            if (DrawsOwnScreen)
                ShadowedLightsRow(path, "shadowedlights", () => EngineSettings.ShadowedLights, v => EngineSettings.ShadowedLights = v);
        }
    }

    private void BuildZoomRows(string path)
    {
        _entries.Add(path, new ListingChoice("viewzoomkey", "Settings.Graphics.ViewZoomKey".AsLocale("Zoom Key"))
        {
            Options = new[]
            {
                "Settings.Graphics.ViewZoomKey.Hold".AsLocale("Hold").Resolve(),
                "Settings.Graphics.ViewZoomKey.Toggle".AsLocale("Toggle").Resolve(),
            },
            Read = () => EngineSettings.ViewZoomToggles ? 1 : 0,
            Write = index => EngineSettings.ViewZoomToggles = index == 1,
            DetailText = "Settings.Graphics.ViewZoomKey.Hint".AsLocale("Hold zooms while the key is down, Toggle until you press it again"),
        });
        Slider(path, "viewzoom", "Settings.Graphics.ViewZoom".AsLocale("Zoom"), SettingsCatalog.ViewZoom,
            () => EngineSettings.ViewZoom, v => EngineSettings.ViewZoom = v, v => $"{v:0.##}x").DetailText =
            "Settings.Graphics.ViewZoom.Hint".AsLocale("Where every press starts, under 1x you see wider instead. Scrolling changes it until the zoom ends");
        Toggle(path, "viewzoomkeeps", "Settings.Graphics.ViewZoomKeeps".AsLocale("Keep Scrolled Zoom"),
            () => EngineSettings.ViewZoomKeeps, v => EngineSettings.ViewZoomKeeps = v,
            "Settings.Graphics.ViewZoomKeeps.Hint".AsLocale("Where you scroll to becomes your Zoom and the next press starts there"));
        Slider(path, "viewzoommin", "Settings.Graphics.ViewZoomMin".AsLocale("Least Zoom"), SettingsCatalog.ViewZoom,
            () => EngineSettings.ViewZoomMin, v => EngineSettings.ViewZoomMin = v, v => $"{v:0.##}x").DetailText =
            "Settings.Graphics.ViewZoomMin.Hint".AsLocale("Scrolling out stops here, under 1x is wider than your normal view");
        Slider(path, "viewzoommax", "Settings.Graphics.ViewZoomMax".AsLocale("Most Zoom"), SettingsCatalog.ViewZoom,
            () => EngineSettings.ViewZoomMax, v => EngineSettings.ViewZoomMax = v, v => $"{v:0.##}x").DetailText =
            "Settings.Graphics.ViewZoomMax.Hint".AsLocale("Scrolling in stops here");
    }

    private void BuildHeadsetViewPage()
    {
        const string path = HeadsetViewPath;
        bool eyes = HasDesktopWindow && DrawsOwnScreen || GraphicsPolicy.IsAndroid && Engine.IsStandaloneHeadset;
        // on a standalone headset the render scale is the size of the eye buffers
        bool scale = GraphicsPolicy.IsAndroid && !DrawsOwnScreen;
        bool foveation = GraphicsPolicy.AllowsFoveation && DrawsOwnScreen;
        if (eyes || scale || foveation)
            Header(path, "Sharpness", "Settings.Graphics.Section.Sharpness".AsLocale("Sharpness"));
        if (scale)
            RenderScaleRow(path);
        if (eyes)
            AntiAliasingRow(path, "headsetaa", "Settings.Graphics.HeadsetAntiAliasing".AsLocale("Headset Anti-Aliasing"),
                () => EngineSettings.HeadsetAntiAliasing, value => EngineSettings.HeadsetAntiAliasing = value);
        if (foveation)
        {
            _entries.Add(path, new ListingChoice("foveation", "Settings.Graphics.FoveatedRendering".AsLocale("Foveated Rendering"))
            {
                Options = EngineSettings.FoveatedRenderingOptions,
                Read = () => EngineSettings.FoveatedRendering,
                Write = index => EngineSettings.FoveatedRendering = index,
                DetailText = "Settings.Graphics.FoveatedRendering.Hint".AsLocale("Draws the outer part of each eye coarser, which costs less. Only on graphics cards that support it"),
            });
        }
        if (HasDesktopWindow)
        {
            Header(path, "Light", "Settings.Graphics.Section.Light".AsLocale("Light and shadows"));
            AmbientOcclusionRows(path, "aovr", "aoqualityvr",
                () => EngineSettings.AmbientOcclusionVR, v => EngineSettings.AmbientOcclusionVR = v,
                () => EngineSettings.AmbientOcclusionQualityVR, index => EngineSettings.AmbientOcclusionQualityVR = index);
            IndirectLightingRows(path, "ssilvr", "ssilqualityvr",
                () => EngineSettings.ScreenSpaceIndirectLightingVR, v => EngineSettings.ScreenSpaceIndirectLightingVR = v,
                () => EngineSettings.IndirectLightingQualityVR, index => EngineSettings.IndirectLightingQualityVR = index);
            if (DrawsOwnScreen)
                ShadowedLightsRow(path, "shadowedlightsvr", () => EngineSettings.ShadowedLightsVR, v => EngineSettings.ShadowedLightsVR = v);
        }
    }

    // 5% steps so the viewport isn't reallocated per pixel of drag. with dynamic resolution on this is the CEILING
    private void RenderScaleRow(string path)
        => Slider(path, "renderscale", "Settings.Graphics.RenderScale".AsLocale("Render Scale"),
            SettingsCatalog.RenderScale.Min, GraphicsPolicy.MaxRenderScale, SettingsCatalog.RenderScale.Step,
            () => EngineSettings.RenderScale, v => EngineSettings.RenderScale = v, v => $"{v * 100f:0}%").DetailText =
            "Settings.Graphics.RenderScale.Hint".AsLocale("How sharp the world draws. Lower helps slow frames the most");

    private void AntiAliasingRow(string path, string key, LocaleText label, Func<int> read, Action<int> write)
    {
        var options = Array.FindAll(EngineSettings.AntiAliasingOptions, value => value <= GraphicsPolicy.MaxAntiAliasing);
        _entries.Add(path, new ListingChoice(key, label)
        {
            Options = Array.ConvertAll(options, EngineSettings.DescribeAntiAliasing),
            Read = () => Array.IndexOf(options, read()),
            Write = index =>
            {
                if (index >= 0 && index < options.Length)
                    write(options[index]);
            },
            DetailText = "Settings.Graphics.AntiAliasing.Hint".AsLocale("Smooths jagged edges"),
        });
    }

    private void EffectQualityRow(string path, string key, LocaleText label, Func<int> read, Action<int> write)
        => _entries.Add(path, new ListingChoice(key, label)
        {
            Options = EngineSettings.EffectQualityOptions,
            Read = read,
            Write = write,
            DetailText = "Settings.Graphics.EffectQuality.Hint".AsLocale("Lower costs less and looks a little noisier"),
        });

    private void AmbientOcclusionRows(string path, string key, string qualityKey, Func<float> read, Action<float> write, Func<int> quality, Action<int> setQuality)
    {
        Slider(path, key, "Settings.Graphics.AmbientOcclusion".AsLocale("Ambient Occlusion"), SettingsCatalog.AmbientOcclusion,
            read, write, v => v <= 0.001f ? OffLabel.Resolve() : $"{v * 100f:0}%").DetailText =
            "Settings.Graphics.AmbientOcclusion.Hint".AsLocale("Soft shade in corners and where things touch");
        EffectQualityRow(path, qualityKey, "Settings.Graphics.AmbientOcclusionQuality".AsLocale("Ambient Occlusion Quality"), quality, setQuality);
    }

    private void IndirectLightingRows(string path, string key, string qualityKey, Func<bool> read, Action<bool> write, Func<int> quality, Action<int> setQuality)
    {
        Toggle(path, key, "Settings.Graphics.IndirectLighting".AsLocale("Indirect Lighting"), read, write,
            "Settings.Graphics.IndirectLighting.Hint".AsLocale("Bright surfaces throw a little light on what is next to them"));
        EffectQualityRow(path, qualityKey, "Settings.Graphics.IndirectLightingQuality".AsLocale("Indirect Lighting Quality"), quality, setQuality);
    }

    // max shadow-casting point/spot lights, nearest and brightest first, the rest light without shadows
    // a world with no more than this many looks as built
    private void ShadowedLightsRow(string path, string key, Func<int> read, Action<int> write)
        => Slider(path, key, "Settings.Graphics.ShadowedLights".AsLocale("Shadowed Lights"), SettingsCatalog.ShadowedLights,
            () => read(), v => write((int)MathF.Round(v)),
            v => v <= 0f ? OffLabel.Resolve() : $"{(int)MathF.Round(v)}").DetailText =
            "Settings.Graphics.ShadowedLights.Hint".AsLocale("How many lamps cast shadows, nearest and brightest first");

    private void BuildDetailPage()
    {
        const string path = DetailPath;
        Header(path, "Detail", "Settings.Graphics.Section.Detail".AsLocale("Detail"));
        // index over the generated size buckets, not pixels, so a drag only lands on sizes with a variant
        // providers re-resolve live onto the new cap
        var textureOptions = Array.FindAll(EngineSettings.TextureSizeOptions,
            value => GraphicsPolicy.LimitTextureSize(value) == value);
        Slider(path, "texturesize", "Settings.Graphics.MaxTextureSize".AsLocale("Max Texture Size"), 0f, textureOptions.Length - 1, 1f,
            () => Array.IndexOf(textureOptions, EngineSettings.MaxTextureSize),
            v =>
            {
                int index = System.Math.Clamp((int)MathF.Round(v), 0, textureOptions.Length - 1);
                EngineSettings.MaxTextureSize = textureOptions[index];
            },
            v => EngineSettings.DescribeTextureSize(
                textureOptions[System.Math.Clamp((int)MathF.Round(v), 0, textureOptions.Length - 1)])).DetailText =
            "Settings.Graphics.MaxTextureSize.Hint".AsLocale("Smaller pictures on things need less video memory");
        // multiplier on every LOD switch distance, above 1 keeps detail further out
        Slider(path, "lodbias", "Settings.Graphics.LodBias".AsLocale("LOD Bias"),
            SettingsCatalog.LodBias.Min, GraphicsPolicy.MaxLodBias, SettingsCatalog.LodBias.Step,
            () => EngineSettings.LodBias, v => EngineSettings.LodBias = v, v => $"{v:0.00}x").DetailText =
            "Settings.Graphics.LodBias.Hint".AsLocale("How far away things keep their detail. Higher looks better and costs more");
        // screen-space error an imported mesh may show before it drops a LOD. only removes triangles, never objects
        Slider(path, "meshlod", "Settings.Graphics.MeshDetail".AsLocale("Mesh Detail"),
            GraphicsPolicy.MinMeshLodThreshold, SettingsCatalog.MeshLodThreshold.Max, SettingsCatalog.MeshLodThreshold.Step,
            () => EngineSettings.MeshLodThreshold, v => EngineSettings.MeshLodThreshold = v,
            EngineSettings.DescribeMeshLodThreshold).DetailText =
            "Settings.Graphics.MeshDetail.Hint".AsLocale("How many pixels off a simpler shape may be. More costs less, nothing disappears");

        Header(path, "Shadows", "Settings.Graphics.Section.Shadows".AsLocale("Shadows"));
        if (HasDesktopWindow)
        {
            // Hard draws point light shadows in two passes instead of six
            _entries.Add(path, new ListingChoice("shadowquality", "Settings.Graphics.ShadowQuality".AsLocale("Shadow Quality"))
            {
                Options = EngineSettings.ShadowQualityOptions,
                Read = () => EngineSettings.ShadowQuality,
                Write = index => EngineSettings.ShadowQuality = index,
                DetailText = "Settings.Graphics.ShadowQuality.Hint".AsLocale("How soft the edges of shadows are. Hard costs the least"),
            });
        }
        Slider(path, "shadowdistance", "Settings.Graphics.ShadowDistance".AsLocale("Shadow Distance"),
            SettingsCatalog.ShadowDistanceScale.Min, GraphicsPolicy.MaxShadowDistanceScale, SettingsCatalog.ShadowDistanceScale.Step,
            () => EngineSettings.ShadowDistanceScale, v => EngineSettings.ShadowDistanceScale = v, v => $"{v:0.00}x").DetailText =
            "Settings.Graphics.ShadowDistance.Hint".AsLocale("How far away shadows still show");
        if (HasDesktopWindow && DrawsOwnScreen)
        {
            // every frame keeps nearby lamps re-rendering, a few times a second lets them cache
            Slider(path, "movingshadows", "Settings.Graphics.MovingShadows".AsLocale("Moving Shadows"), SettingsCatalog.MovingShadowRate,
                () => EngineSettings.MovingShadowRate, v => EngineSettings.MovingShadowRate = (int)MathF.Round(v),
                v => v <= 0f
                    ? "Settings.Graphics.MovingShadows.EveryFrame".AsLocale("Every frame").Resolve()
                    : "Settings.Graphics.MovingShadows.Rate".AsLocale("{0} per second", (int)MathF.Round(v)).Resolve()).DetailText =
                "Settings.Graphics.MovingShadows.Hint".AsLocale("How often moving things get a new shadow from lamps. Less often costs less");
        }

        Header(path, "Effects", "Settings.Graphics.Section.Effects".AsLocale("Effects"));
        // no device check here, a world's grade and effects run on the standalone renderer too
        Toggle(path, "worldpost", "Settings.Graphics.WorldPostProcessing".AsLocale("World Post Processing"),
            () => EngineSettings.WorldPostProcessing, v => EngineSettings.WorldPostProcessing = v,
            "Settings.Graphics.WorldPostProcessing.Hint".AsLocale("Lets a world grade its own colours and lay effects over your view. Off, every world draws plain"));
        if (HasDesktopWindow)
        {
            Slider(path, "bloom", "Settings.Graphics.Bloom".AsLocale("Bloom"), SettingsCatalog.Bloom,
                () => EngineSettings.Bloom, v => EngineSettings.Bloom = v,
                v => v <= 0.001f ? OffLabel.Resolve() : $"{v:0.##}").DetailText =
                "Settings.Graphics.Bloom.Hint".AsLocale("The glow around bright things");
            // a ray march per pixel and only glossy floors and water show it, off by default
            Toggle(path, "ssr", "Settings.Graphics.ScreenSpaceReflections".AsLocale("Screen Space Reflections"),
                () => EngineSettings.ScreenSpaceReflections, v => EngineSettings.ScreenSpaceReflections = v,
                "Settings.Graphics.ScreenSpaceReflections.Hint".AsLocale("Shiny floors and water mirror what is on your screen. Costs a lot"));
        }
        // off stops every probe from rendering, not just the look of it
        var reflections = Toggle(path, "reflections", "Settings.Graphics.Reflections".AsLocale("Reflections"),
            () => EngineSettings.ReflectionsEnabled, v => EngineSettings.ReflectionsEnabled = v,
            "Settings.Graphics.Reflections.Hint".AsLocale("Shiny things mirror the room around them, in worlds that set it up"));
        reflections.Interactable = GraphicsPolicy.AllowsReflectionProbes;
        if (!reflections.Interactable)
            reflections.DetailText = "Settings.Graphics.AndroidReflectionsLocked".AsLocale("Always off on Android, every update would draw the scene six more times");
    }

    private void BuildAvatarDetailPage()
    {
        const string path = AvatarDetailPath;
        Header(path, "Amount", "Settings.Graphics.Section.AvatarAmount".AsLocale("How many and how far"));
        Slider(path, "avatarsdrawn", "Settings.Graphics.AvatarsDrawn".AsLocale("Avatars Drawn"), SettingsCatalog.AvatarsDrawn,
            () => EngineSettings.AvatarsDrawn, v => EngineSettings.AvatarsDrawn = (int)MathF.Round(v), EveryoneOr).DetailText =
            "Settings.Graphics.AvatarsDrawn.Hint".AsLocale("Nearest first, everyone past it keeps only their nameplate");
        Slider(path, "avatarfulldetail", "Settings.Graphics.AvatarFullDetailCount".AsLocale("Full Avatars Nearby"), SettingsCatalog.AvatarFullDetailCount,
            () => EngineSettings.AvatarFullDetailCount, v => EngineSettings.AvatarFullDetailCount = (int)MathF.Round(v), EveryoneOr).DetailText =
            "Settings.Graphics.AvatarFullDetailCount.Hint".AsLocale("Nearest first, everyone past it is simplified and turns into a picture");
        Slider(path, "avatarstandindistance", "Settings.Graphics.AvatarStandInDistance".AsLocale("Avatar Picture Distance"), SettingsCatalog.AvatarStandInDistance,
            () => EngineSettings.AvatarStandInDistance, v => EngineSettings.AvatarStandInDistance = v,
            v => v <= 0f ? "Settings.Value.Never".AsLocale("Never").Resolve() : $"{v:0} m").DetailText =
            "Settings.Graphics.AvatarStandInDistance.Hint".AsLocale("From here on an avatar is a picture of itself");
        Slider(path, "avatardrawdistance", "Settings.Graphics.AvatarDrawDistance".AsLocale("Avatar Draw Distance"), SettingsCatalog.AvatarDrawDistance,
            () => EngineSettings.AvatarDrawDistance, v => EngineSettings.AvatarDrawDistance = v, AlwaysOrMetres).DetailText =
            "Settings.Graphics.AvatarDrawDistance.Hint".AsLocale("From here on only the nameplate shows");
        Slider(path, "avatarshadowdistance", "Settings.Graphics.AvatarShadowDistance".AsLocale("Avatar Shadow Distance"), SettingsCatalog.AvatarShadowDistance,
            () => EngineSettings.AvatarShadowDistance, v => EngineSettings.AvatarShadowDistance = v, AlwaysOrMetres).DetailText =
            "Settings.Graphics.AvatarShadowDistance.Hint".AsLocale("From here on an avatar casts no shadow");
        Toggle(path, "reducedistantavatars", "Settings.Graphics.ReduceDistantAvatars".AsLocale("Ease Off Distant Avatars"),
            () => EngineSettings.ReduceDistantAvatars, v => EngineSettings.ReduceDistantAvatars = v,
            "Settings.Graphics.ReduceDistantAvatars.Hint".AsLocale("Avatars behind you or far away animate and swing less often"));

        Header(path, "Look", "Settings.Graphics.Section.AvatarLook".AsLocale("Shaders"));
        var shaders = _entries.Add(path, new ListingChoice("othersavatarshaders", "Settings.Graphics.OthersAvatarShaders".AsLocale("Other Avatars' Shaders"))
        {
            Options = EngineSettings.OthersAvatarShaderOptions,
            Read = () => EngineSettings.OthersAvatarShaders,
            Write = index => EngineSettings.OthersAvatarShaders = index,
            DetailText = "Settings.Graphics.OthersAvatarShaders.Hint".AsLocale("Simple draws other people's toon-shaded avatars with plain colours and textures, many times cheaper up close"),
        });
        // constrained devices never build the toon shader, every avatar gets the plain one there
        shaders.Interactable = !Engine.UseConstrainedResources;
        if (!shaders.Interactable)
            shaders.DetailText = "Settings.Graphics.OthersAvatarShaders.Locked".AsLocale("This device always draws avatars with plain colours and textures");

        Header(path, "Memory", "Settings.Graphics.Section.AvatarMemory".AsLocale("Memory"));
        // 0 = no limit, nothing steps in by itself when the machine runs short
        Slider(path, "avatarmemorylimit", "Settings.Graphics.AvatarMemoryLimit".AsLocale("Avatar Memory Limit"), SettingsCatalog.AvatarMemoryLimit,
            () => EngineSettings.AvatarMemoryLimit, v => EngineSettings.AvatarMemoryLimit = (int)MathF.Round(v), NoCapOrMegabytes).DetailText =
            "Settings.Graphics.AvatarMemoryLimit.Hint".AsLocale("The most a single avatar may need to draw in full");
        _entries.Add(path, new ListingChoice("overlimitavatars", "Settings.Graphics.OverLimitAvatars".AsLocale("Avatars Over the Limit"))
        {
            Options = EngineSettings.OverLimitAvatarOptions,
            Read = () => EngineSettings.OverLimitAvatars,
            Write = index => EngineSettings.OverLimitAvatars = index,
            DetailText = "Settings.Graphics.OverLimitAvatars.Hint".AsLocale("What an avatar does that needs more. Simplified draws it with plain colours and small pictures"),
        });
        Slider(path, "avatarfullmemory", "Settings.Graphics.AvatarFullMemory".AsLocale("Full Avatars Memory"), SettingsCatalog.AvatarFullMemory,
            () => EngineSettings.AvatarFullMemory, v => EngineSettings.AvatarFullMemory = (int)MathF.Round(v), NoCapOrMegabytes).DetailText =
            "Settings.Graphics.AvatarFullMemory.Hint".AsLocale("For all full avatars together, nearest first. The others are simplified");
        Slider(path, "avatarlightmemory", "Settings.Graphics.AvatarLightMemory".AsLocale("Simplified Avatars Memory"), SettingsCatalog.AvatarFullMemory,
            () => EngineSettings.AvatarLightMemory, v => EngineSettings.AvatarLightMemory = (int)MathF.Round(v), NoCapOrMegabytes).DetailText =
            "Settings.Graphics.AvatarLightMemory.Hint".AsLocale("For all simplified ones together. The farthest keep only their nameplate");
    }

    private static string EveryoneOr(float v) => v <= 0f ? "Settings.Graphics.AvatarsDrawn.Everyone".AsLocale("Everyone").Resolve() : $"{v:0}";
    private static string AlwaysOrMetres(float v) => v <= 0f ? "Settings.Value.Always".AsLocale("Always").Resolve() : $"{v:0} m";
    private static string NoCapOrMegabytes(float v) => v <= 0f ? NoCapLabel.Resolve() : Megabytes(v);

    private static string[] ResolutionOptionLabels()
    {
        var options = EngineSettings.ResolutionHeightOptions;
        var labels = new string[options.Length];
        for (int i = 0; i < options.Length; i++)
            labels[i] = EngineSettings.DescribeResolutionHeight(options[i]);
        return labels;
    }

    private static int ResolutionIndex(int height)
    {
        var options = EngineSettings.ResolutionHeightOptions;
        for (int i = 0; i < options.Length; i++)
        {
            if (options[i] == height)
                return i;
        }
        return 0;
    }

    private void BuildGraphicsPresets()
    {
        _graphicsPresetChoice = _entries.Add(GraphicsPath, new ListingChoice("preset",
            "Settings.Graphics.Preset".AsLocale("Graphics quality"))
        {
            Options = GraphicsPresets.Labels,
            Read = () => GraphicsPresets.Current,
            Write = index =>
            {
                GraphicsPresets.Apply(index);
                RefreshGraphicsPreset();
                _entryView?.RefreshValues();
            },
            DetailText = "Settings.Graphics.Preset.Hint".AsLocale("Sets sharpness, detail, light and shadows in one press. Change one of them and this says Custom"),
        });
        _graphicsPreset = int.MinValue;
        RefreshGraphicsPreset();
        if (GraphicsPolicy.IsAndroid)
        {
            _entries.Add(GraphicsPath, new ListingLabel("androidlimits",
                "Settings.Graphics.AndroidLimits".AsLocale("Android graphics limits"))
            {
                Kind = KindProse,
                DetailText = Engine.IsHandheld
                    ? "Settings.Graphics.AndroidLimits.Hint".AsLocale("Screen effects, reflection probes and local-light shadows are off. Textures are capped at 2048, anti-aliasing at 2x and render scale at 100%. Presets stay within these limits")
                    : "Settings.Graphics.AndroidLimits.HeadsetHint".AsLocale("Screen effects, reflection probes and local-light shadows are off. Textures are capped at 2048 and anti-aliasing at 2x. Ultra uses 130% eye resolution for a sharper picture; higher resolution costs more GPU time."),
            });
        }
    }

    private void RefreshGraphicsPreset()
    {
        if (_graphicsPresetChoice == null)
            return;
        int current = GraphicsPresets.Current;
        if (_graphicsPreset == current)
            return;
        _graphicsPreset = current;
        _graphicsPresetChoice.LabelText = current == GraphicsPresets.Custom
            ? "Settings.Graphics.Preset.Custom".AsLocale("Graphics quality: Custom")
            : "Settings.Graphics.Preset".AsLocale("Graphics quality");
        _entries.Touch(_graphicsPresetChoice);
    }
}
