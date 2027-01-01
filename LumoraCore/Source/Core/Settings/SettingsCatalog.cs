// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Core;

public readonly struct SettingRange
{
    public readonly float Min;
    public readonly float Max;

    // UI increment, 0 = not shown as a slider
    public readonly float Step;

    // off-or-range, FPS cap 0 is uncapped and 1 is absurd so anything above off snaps up to this. zero = no off state
    public readonly float Floor;

    // highest a typed value may go, past the end of the slider. at or under Max = the slider end is the limit - xlinka
    public float Most { get; init; }

    public float Top => Most > Max ? Most : Max;

    public SettingRange(float min, float max, float step = 0f)
    {
        Min = min;
        Max = max;
        Step = step;
        Floor = 0f;
    }

    public SettingRange(float min, float max, float step, float floor)
    {
        Min = min;
        Max = max;
        Step = step;
        Floor = floor;
    }

    public float Clamp(float value) => System.Math.Clamp(value, Min, Top);

    public int ClampInt(int value) => System.Math.Clamp(value, (int)Min, (int)Max);

    // off, or inside [Floor, Max]. one shared rule so engine and slider cant drift, hand written copies ended up with
    // the engine at a 480 fps cap vs a 240 slider and 240 vs 120 for the background cap, ffs -xlinka
    public float ClampOptional(float value)
        => value <= Min ? Min : System.Math.Clamp(value, Floor, Max);

    public int ClampOptionalInt(int value)
        => value <= (int)Min ? (int)Min : System.Math.Clamp(value, (int)Floor, (int)Max);
}

public readonly struct SettingChoice<T> where T : struct, Enum
{
    private readonly T[] _options;
    public readonly T Default;

    public SettingChoice(T fallback, params T[] options)
    {
        Default = fallback;
        _options = options;
    }

    public IReadOnlyList<T> Options => _options;

    public int IndexOf(T value) => Array.IndexOf(_options, value);

    public T Clamp(T value) => IndexOf(value) >= 0 ? value : Default;

    public T At(int index) => index >= 0 && index < _options.Length ? _options[index] : Default;
}

public static class SettingsCatalog
{
    public static readonly SettingChoice<EngineSettings.ScreenCorner> NoticeCorner = new(EngineSettings.ScreenCorner.BottomRight,
        EngineSettings.ScreenCorner.BottomRight, EngineSettings.ScreenCorner.BottomLeft,
        EngineSettings.ScreenCorner.TopRight, EngineSettings.ScreenCorner.TopLeft);

    public static readonly SettingRange MouseSensitivity = new(0.05f, 10f, 0.01f);
    public static readonly SettingRange MouseSmoothing = new(0f, 0.95f, 0.01f);
    public static readonly SettingRange StickLookSpeed = new(0.25f, 3f, 0.05f);
    public static readonly SettingRange LaserSmoothing = new(0f, 1f, 0.05f);
    public static readonly SettingRange TrackerSmoothing = new(0f, 1f, 0.05f);
    public static readonly SettingRange HapticsStrength = new(0f, 1f, 0.05f);
    // share of a full squeeze, never 0 or an open hand would hold forever -xlinka
    public static readonly SettingRange GripPressure = new(0.05f, 0.95f, 0.05f);
    // hand and laser calibration offsets, metres and degrees. machine-local: tied to this headset and
    // its controllers, like tracker smoothing, so they stay off the account -lillypk
    public static readonly SettingRange HandOffsetPosition = new(-0.1f, 0.1f, 0.005f);
    public static readonly SettingRange HandOffsetRotation = new(-90f, 90f, 1f);
    public static readonly SettingRange LaserOffsetPosition = new(-0.1f, 0.1f, 0.005f);
    public static readonly SettingRange LaserOffsetRotation = new(-90f, 90f, 1f);
    public static readonly SettingRange NoclipSpeed = new(1f, 100f, 0.5f) { Most = 1000f };
    public static readonly SettingRange UserHeight = new(0.5f, 2.5f, 0.01f);
    // 1 keeps the arm its own length, a body built from rigid pieces comes apart at the elbow and wrist when it grows
    // - xlinka
    public static readonly SettingRange ArmReach = new(1f, 1.5f, 0.02f);
    // degrees the arms hang out from the body, 0 hangs them straight down. a wide or round body needs some or the
    // arms sink into it - xlinka
    public static readonly SettingRange HandSpacing = new(0f, 60f, 1f);
    // 0 until measured, then headset height over the floor while seated. measured, never a slider
    public static readonly SettingRange SeatedHeadHeight = new(0f, 2.5f);
    // a typed level goes to 200% for a quiet headset, the limiter on the output keeps the sum from clipping - xlinka
    public static readonly SettingRange MasterVolume = new(0f, 1f, 0.05f) { Most = 2f };
    public static readonly SettingRange SoundEffectVolume = new(0f, 1f, 0.05f) { Most = 2f };
    public static readonly SettingRange MultimediaVolume = new(0f, 1f, 0.05f) { Most = 2f };
    public static readonly SettingRange VoiceVolume = new(0f, 1f, 0.05f) { Most = 2f };
    public static readonly SettingRange VoiceDirectionality = new(0.5f, 2f, 0.05f);
    public static readonly SettingRange VoiceFalloff = new(0.5f, 3f, 0.05f);
    public static readonly SettingRange VoiceHearingRange = new(5f, 100f, 1f);
    public static readonly SettingRange UIVolume = new(0f, 1f, 0.05f) { Most = 2f };

    // world volume while whispering, and what a whisperer hears the rest of the room at. 5% steps like every other gain
    public static readonly SettingRange WhisperAttenuationVolume = new(0f, 1f, 0.05f);

    // starting bitrate for an in-world stream, kbit/s. floor is the lowest the codec takes seriously, ceiling is well
    // past transparent for stereo
    // so it's a bandwidth lever, not a quality one
    public static readonly SettingRange DefaultStreamBitrateKbps = new(2f, 500f, 1f);

    // gate threshold is peak amplitude not decibels, thats what the filter measures. times are seconds -xlinka
    public static readonly SettingRange NoiseGateThreshold = new(0f, 0.2f, 0.002f);
    public static readonly SettingRange NoiseGateAttack = new(0f, 0.2f, 0.002f);
    public static readonly SettingRange NoiseGateHold = new(0f, 0.2f, 0.002f);
    public static readonly SettingRange NoiseGateRelease = new(0f, 0.2f, 0.002f);
    public static readonly SettingRange NormalizationThreshold = new(0.01f, 0.2f, 0.002f);
    // leveller target as voiced speech RMS dBFS, mic gain ahead of it in dB. gain spans the same -12..+24 as the leveller
    public static readonly SettingRange VoiceTargetLevel = new(-30f, -12f, 0.5f);
    public static readonly SettingRange MicrophoneGain = new(-12f, 24f, 0.5f);
    public static readonly SettingRange RenderScale = new(0.5f, 2f, 0.05f);
    public static readonly SettingRange FieldOfView = new(10f, 120f, 1f);
    // screen view zoom as a magnification, the zoom itself and the wheel's least and most all share it. under 1 widens
    // the view past the field of view for wide shots - xlinka
    public static readonly SettingRange ViewZoom = new(0.25f, 16f, 0.05f);
    public static readonly SettingRange Upscaler = new(0f, 2f);
    public static readonly SettingRange LodBias = new(0.25f, 4f, 0.05f);
    public static readonly SettingRange ShadowDistanceScale = new(0.25f, 4f, 0.05f);
    // metres. 0 = never. nonzero is at least the floor so an avatar never vanishes at arms length
    public static readonly SettingRange AvatarShadowDistance = new(0f, 60f, 1f, 3f);
    public static readonly SettingRange AvatarDrawDistance = new(0f, 300f, 5f, 10f);
    public static readonly SettingRange AvatarStandInDistance = new(0f, 150f, 5f, 10f);
    public static readonly SettingRange AvatarFullDetailCount = new(0f, 64f, 1f, 2f);
    public static readonly SettingRange AvatarsDrawn = new(0f, 64f, 1f, 2f);
    public static readonly SettingRange AvatarMemoryLimit = new(0f, 4000f, 100f, 100f);
    public static readonly SettingRange AvatarFullMemory = new(0f, 32000f, 500f, 500f);
    // point and spot lights casting shadows at once, desktop and headset. 16 is already past the renderers cap of 64
    // shadow passes a frame, about ten point lights
    public static readonly SettingRange ShadowedLights = new(0f, 16f, 1f);
    // shadow updates per second for moving things, 0 = every frame, else at least 5
    public static readonly SettingRange MovingShadowRate = new(0f, 60f, 5f, 5f);
    public static readonly SettingRange Bloom = new(0f, 2f, 0.05f);
    // off at 0. the renderer uses a wider scale, the applier maps it
    public static readonly SettingRange AmbientOcclusion = new(0f, 1f, 0.05f);
    public static readonly SettingRange SnapTurnAngle = new(10f, 90f, 5f);
    public static readonly SettingRange PhotoTimerSeconds = new(2f, 30f, 1f);
    public static readonly SettingRange SmoothTurnSpeed = new(30f, 720f, 5f) { Most = 1440f };
    public static readonly SettingRange ReticleSize = new(2f, 48f, 1f);
    // off at 0, otherwise floored. Max is what the ENGINE accepts and what the slider must offer
    public static readonly SettingRange MaxFps = new(0f, 480f, 10f, 30f);
    public static readonly SettingRange BackgroundFps = new(0f, 240f, 10f, 5f);
    public static readonly SettingRange MeshLodThreshold = new(0f, 8f, 0.5f, 0.5f);

    public static readonly SettingRange ReticleThickness = new(1f, 8f, 0.5f);

    public static readonly SettingRange HotbarSpacing = new(0f, 24f, 1f);
    public const float DefaultHotbarSpacing = 6f;

    // seconds of hover before a tooltip shows
    public static readonly SettingRange TooltipDelay = new(0.2f, 2f, 0.1f);

    // times the stock step of a wheel notch, stick push or touchpad swipe on any UI scroll -xlinka
    public static readonly SettingRange ScrollSpeed = new(0.25f, 16f, 0.05f) { Most = 64f };

    // headset dash placement limits in the users own metres, ahead of the eyes, height, size vs stock
    // moved by hand, never sliders. near enough to reach, far enough to read
    public static readonly SettingRange DashDistance = new(0.2f, 1.6f);
    public static readonly SettingRange DashHeight = new(-1f, 1f);
    public static readonly SettingRange DashSize = new(0.5f, 2f);
    // degrees up from level for a lean set by hand, past 80 the panel is edge on to the eyes - xlinka
    public static readonly SettingRange DashPitch = new(-60f, 80f);

    // the simple menu in a headset, moved by hand too but kept apart from the dash. metres are the users own, turn is
    // degrees to the side, positive left
    public static readonly SettingRange SmallMenuSize = new(0.6f, 1.5f, 0.05f);
    public static readonly SettingRange MenuDistance = new(0.3f, 1.6f);
    public static readonly SettingRange MenuHeight = new(-0.8f, 0.8f);
    public static readonly SettingRange MenuTurn = new(-80f, 80f);
    public static readonly SettingRange MenuSize = new(0.5f, 2f);

    // context menu size against the stock ring, screen and headset. 1 is the stock size, 0.75 a little under it, 2 is
    // as big as a full page can get and still fit a 16:9 window - xlinka
    public static readonly SettingRange ContextMenuSize = new(0.75f, 2f, 0.05f);
    // most slices on one ring before the page splits. past 16 each slice is too narrow to flick a stick at and the
    // words get too small since the ring stops growing at the window - xlinka
    public static readonly SettingRange ContextMenuItems = new(6f, 16f, 1f);

    // the dash on a screen against the size that screen opens it at, a phone's from its density. up runs into the
    // smallest canvas the dash still lays out on, a 16:9 window stops near 140%, a wide phone already sits there -xlinka
    public static readonly SettingRange UiSize = new(0.75f, 1.5f, 0.05f);

    public static readonly SettingRange VideoMaxHeight = new(360f, 2160f, 120f);

    // GB of disk for downloaded and received assets. floor still holds a busy world, ceiling is far past anything a session pulls
    public static readonly SettingRange AssetCacheGigabytes = new(1f, 200f, 1f);

    // 0 = any free port, else a first port with room above it for further hosted worlds
    public static readonly SettingRange HostingPort = new(0f, 65504f, 0f, 1024f);

    // Babble app listen port, under 1024 belongs to the system
    public static readonly SettingRange BabblePort = new(1024f, 65535f);
    public const int DefaultBabblePort = 8888;

    // Steam Link listen port while SteamVR's OSC port is Custom, its default 9000 is heard too
    public static readonly SettingRange SteamLinkPort = new(1024f, 65535f);
    public const int DefaultSteamLinkPort = 9015;

    public static readonly SettingRange VrcFaceTrackingPort = new(1024f, 65535f);
    public const int DefaultVrcFaceTrackingPort = 9000;
    public static readonly SettingRange PimaxEyePort = new(1024f, 65535f);
    public const int DefaultPimaxPlayPort = 9000;
    public const int DefaultDreamAirTrackingPort = 9400;

    public static readonly SettingRange SlimeVrPort = new(1024f, 65535f);
    public const int DefaultSlimeVrListenPort = 9000;
    public const int DefaultSlimeVrServerPort = 9001;
    public const string DefaultSlimeVrServerAddress = "127.0.0.1";

    // chat over OSC on this machine, in and reply. clear of the face tracker ports, 9000 included
    public static readonly SettingRange ChatOscPort = new(1024f, 65535f);
    public const int DefaultChatOscPort = 9030;
    public const int DefaultChatOscReplyPort = 9031;

    // 1 = as the tracker sends. floored above 0, at 0 an eye never arrives
    public static readonly SettingRange EyeSpeed = new(0.1f, 1f, 0.05f);
    public static readonly SettingRange BlinkSpeed = new(0.1f, 1f, 0.05f);

    // desktop page screen brightness, floored so the picture can't be dimmed away
    public static readonly SettingRange DesktopBrightness = new(0.2f, 1f, 0.05f);

    // starting join level for hosted worlds, the levels the Session screen offers an ordinary world. Private by default
    public static readonly SettingChoice<World.WorldAccessLevel> DefaultJoinLevel = new(World.WorldAccessLevel.Private,
        World.WorldAccessLevel.Private, World.WorldAccessLevel.LAN, World.WorldAccessLevel.Contacts,
        World.WorldAccessLevel.ContactsPlus, World.WorldAccessLevel.Anyone);

    public static readonly SettingChoice<World.WorldAccessLevel> GroupJoinLevel = new(World.WorldAccessLevel.GroupMembers,
        World.WorldAccessLevel.GroupMembers, World.WorldAccessLevel.GroupPublic);
}
