// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Audio;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// sizes are canvas units on the 1180x720 dashboard canvas, not screen pixels -xlinka
public static class DashTheme
{
    // tokens are sRGB, decoded to linear ONCE here, UI mesh passes vertex colors untouched, swapchain applies sRGB
    // a raw token shows about two bloody stops brighter -xlinka
    private static color S(float r, float g, float b, float a = 1f) => new color(r, g, b, a).ToLinear();

    // mesh materials linearise tint themselves, linear theme colours must go to sRGB first or turn near black, lovely -xlinka
    public static colorHDR MeshTint(in color linear)
        => new colorHDR(ToSrgb(linear.r), ToSrgb(linear.g), ToSrgb(linear.b), linear.a);

    private static float ToSrgb(float c)
    {
        if (c <= 0f) return 0f;
        if (c >= 1f) return 1f;
        return c <= 0.0031308f ? c * 12.92f : 1.055f * MathF.Pow(c, 1f / 2.4f) - 0.055f;
    }

    // ground, Backdrop = dash body, Panel = screen background, Surface = card or row on a panel, Field = sunken well
    // for inputs, image slots
    public static readonly color Backdrop = S(0.075f, 0.071f, 0.110f, 0.97f);
    public static readonly color Panel = S(0.110f, 0.104f, 0.157f, 1f);
    public static readonly color Surface = S(0.153f, 0.145f, 0.216f, 1f);
    // canvas root over a glass bezel, mostly panel colour. the blend is linear so a few percent of bright sky lifts
    // the dark ground a lot
    // at 0.42 a daylit panel goes grey and the text washes out. the rest reads as faint frost
    public static readonly color GlassBackdrop = new color(Panel.r, Panel.g, Panel.b, 0.88f);
    public static readonly color SurfaceHover = S(0.196f, 0.186f, 0.275f, 1f);
    public static readonly color SurfacePressed = S(0.235f, 0.224f, 0.325f, 1f);
    public static readonly color Field = S(0.086f, 0.082f, 0.125f, 1f);

    public static readonly color Veil = new color(Backdrop.r, Backdrop.g, Backdrop.b, 0.15f);
    // only for what hangs over the world on its own, the chat box. windows use solid Panel, through glass the page behind
    // reads as ghosts between the lines and its an absolute pain to read - xlinka
    public static readonly color GlassWindow = new color(Panel.r, Panel.g, Panel.b, 0.84f);
    public static readonly color GlassChrome = new color(Panel.r, Panel.g, Panel.b, 0.74f);
    public static readonly color GlassCard = new color(Surface.r, Surface.g, Surface.b, 0.66f);
    public static readonly color GlassCardHover = new color(SurfaceHover.r, SurfaceHover.g, SurfaceHover.b, 0.78f);
    public static readonly color GlassCardPressed = new color(SurfacePressed.r, SurfacePressed.g, SurfacePressed.b, 0.86f);
    // modal scrim only darkens, a coloured fill can brighten the darkest surfaces
    public static readonly color ModalScrim = new color(0f, 0f, 0f, 0.62f);

    // S() only fixes color channels, the blend runs in linear so 7% white over near-black lands at sRGB 0.32
    // 3% lands at about 0.21 -xlinka
    public static readonly color Outline = S(1f, 1f, 1f, 0.03f);
    public static readonly color OutlineStrong = S(1f, 1f, 1f, 0.06f);
    public static readonly color Divider = S(1f, 1f, 1f, 0.025f);

    public static readonly color Text = S(0.949f, 0.945f, 0.973f, 1f);
    public static readonly color TextDim = S(0.663f, 0.651f, 0.761f, 1f);
    public static readonly color TextMuted = S(0.451f, 0.439f, 0.561f, 1f);
    // label colour over light fills like Positive, Warning, bright thumbnail scrim
    public static readonly color TextOnLight = S(0.075f, 0.071f, 0.110f, 1f);

    // accent = primary action and selected state only
    public static readonly color Accent = S(0.545f, 0.486f, 0.965f, 1f);
    public static readonly color AccentHover = S(0.616f, 0.565f, 0.980f, 1f);
    public static readonly color AccentPressed = S(0.470f, 0.416f, 0.900f, 1f);
    public static readonly color AccentSoft = S(0.545f, 0.486f, 0.965f, 0.18f);
    public static readonly color OnAccent = color.White;

    public static readonly color Positive = S(0.239f, 0.839f, 0.549f, 1f);
    public static readonly color PositiveHover = S(0.325f, 0.878f, 0.612f, 1f);
    public static readonly color Warning = S(0.961f, 0.710f, 0.290f, 1f);
    public static readonly color Negative = S(0.941f, 0.333f, 0.420f, 1f);

    public static readonly color MeterTrack = S(0.055f, 0.176f, 0.125f, 1f);
    public static readonly color MeterPeak = S(0.596f, 0.961f, 0.749f, 1f);

    // home card icon tiles, one hue per kind so a column reads by colour before words
    public static readonly color IconBlue = S(0.290f, 0.520f, 0.985f, 1f);
    public static readonly color IconTeal = S(0.145f, 0.785f, 0.745f, 1f);
    public static readonly color IconPink = S(0.965f, 0.330f, 0.600f, 1f);
    public static readonly color NegativeHover = S(0.965f, 0.420f, 0.498f, 1f);

    public static readonly color PlatformWindows = S(0.33f, 0.55f, 0.98f, 1f);
    public static readonly color PlatformLinux = S(0.96f, 0.78f, 0.22f, 1f);
    public static readonly color PlatformAndroid = S(0.30f, 0.84f, 0.52f, 1f);

    public static readonly color ModeBuilder = S(0.298f, 0.620f, 0.980f, 1f);
    public static readonly color ModeSocial = S(0.298f, 0.800f, 0.549f, 1f);
    public static readonly color ModeEvent = S(0.800f, 0.451f, 0.950f, 1f);



    // The colors used for voice modes
    public static readonly color VoiceMute = S(0.9490f, 0.4274f, 0.4274f); // Red
    public static readonly color VoiceWhisper = S(0.6431f, 0.4275f, 0.9490f); // Purple
    public static readonly color VoiceNormal = S(0.4275f, 0.9490f, 0.4353f); // Green
    public static readonly color VoiceShout = S(0.9490f, 0.7922f, 0.4275f); // Yellow-Gold
    public static readonly color VoiceBroadcast = S(0.4275f, 0.8706f, 0.9490f); // Cyan-Teal

    // The icons used for voice modes
    public static readonly string VoiceMuteIcon = "mute";
    public static readonly string VoiceWhisperIcon = "whisper";
    public static readonly string VoiceNormalIcon = "mic";
    public static readonly string VoiceShoutIcon = "shout";
    public static readonly string VoiceBroadcastIcon = "broadcast";

    public static color GetVoiceModeColor(VoiceMode mode, color? fallback = null)
    {
        switch (mode)
        {
            case VoiceMode.Mute: return VoiceMute;
            case VoiceMode.Whisper: return VoiceWhisper;
            case VoiceMode.Normal: return VoiceNormal;
            case VoiceMode.Shout: return VoiceShout;
            case VoiceMode.Broadcast: return VoiceBroadcast;
            default: return fallback ?? color.White;
        }
    }

    public static string GetVoiceModeIcon(VoiceMode mode, string? fallback = null)
    {
        switch (mode)
        {
            case VoiceMode.Mute: return VoiceMuteIcon;
            case VoiceMode.Whisper: return VoiceWhisperIcon;
            case VoiceMode.Normal: return VoiceNormalIcon;
            case VoiceMode.Shout: return VoiceShoutIcon;
            case VoiceMode.Broadcast: return VoiceBroadcastIcon;
            default: return fallback ?? string.Empty;
        }
    }



    // glyph ink at rest, an action colour pulled toward the text colour so a dark blue or red glyph still reads on
    // glass. the colours themselves live in ActionColour
    public static color GlyphInk(in color hue) => color.Lerp(hue, Text, 0.22f);

    public const float RadiusPanel = 16f;
    public const float RadiusCard = 12f;
    public const float RadiusControl = 8f;
    public const float RadiusChip = 6f;
    public const float OutlineWidth = 1f;

    public const float FontDisplay = 26f;
    public const float FontTitle = 20f;
    public const float FontHeading = 17f;
    public const float FontBody = 15f;
    public const float FontSmall = 13f;
    public const float FontLabel = 12f;

    public const float Gap = 8f;
    public const float GapLarge = 16f;
    public const float Inset = 20f;
    public const float ControlHeight = 34f;
    public const float ChipHeight = 22f;

    // Lato for prose, Fira Code only where fixed width matters, debug, code, aligned numbers
    // both OFL, in Assets/Fonts
    public static readonly Uri FontRegular = new("res://Assets/Fonts/Lato/Lato-Regular.ttf");
    public static readonly Uri FontSemibold = new("res://Assets/Fonts/Lato/Lato-Semibold.ttf");
    public static readonly Uri FontBold = new("res://Assets/Fonts/Lato/Lato-Bold.ttf");
    public static readonly Uri FontMono = new("res://Assets/Fonts/FiraCode/FiraCode-SemiBold.ttf");

    public static color ModeTint(WorldMode mode) => mode switch
    {
        WorldMode.Social => ModeSocial,
        WorldMode.Event => ModeEvent,
        _ => ModeBuilder,
    };

    public static string ModeLabel(WorldMode mode) => mode switch
    {
        WorldMode.Social => Worlds.WorldsLocale.ModeSocial.Resolve(),
        WorldMode.Event => Worlds.WorldsLocale.ModeEvent.Resolve(),
        _ => Worlds.WorldsLocale.ModeBuilder.Resolve(),
    };
}
