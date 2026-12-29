using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI;

public sealed partial class SettingsScreen
{
    private const string AccessibilityPath = "accessibility";

    private const string AccessibilityVisionPath = AccessibilityPath + ".vision";
    private const string AccessibilityHearingPath = AccessibilityPath + ".hearing";
    private const string AccessibilityComfortPath = AccessibilityPath + ".comfort";
    private const string AccessibilityMotorPath = AccessibilityPath + ".motor";
    private const string AccessibilityNoticesPath = AccessibilityPath + ".notices";

    private void BuildAccessibility()
    {
        const string path = AccessibilityPath;

        Describe(path,
            "Settings.Page.Accessibility.Blurb"
                .AsLocale("Vision, hearing, controls and comfort"));

        AddPage(path, AccessibilityVisionPath, "eye", "Settings.Accessibility.Vision".AsLocale("Vision"),
            "Settings.Page.Accessibility.Vision.Blurb".AsLocale("Text size, flashing effects, cursor size and menus"));
        AddPage(path, AccessibilityHearingPath, "volume", "Settings.Accessibility.Hearing".AsLocale("Hearing"),
            "Settings.Page.Accessibility.Hearing.Blurb".AsLocale("Mono audio, stereo balance, sound arrows and volume"));
        AddPage(path, AccessibilityComfortPath, "walk", "Settings.Accessibility.Comfort".AsLocale("VR Comfort"),
            "Settings.Page.Accessibility.Comfort.Blurb".AsLocale("Seated mode, movement and turning"));
        AddPage(path, AccessibilityMotorPath, "vr-controller", "Settings.Accessibility.Motor".AsLocale("Motor & Controls"),
            "Settings.Page.Accessibility.Motor.Blurb".AsLocale("Hand preference, grabbing, haptics and laser smoothing"));
        AddPage(path, AccessibilityNoticesPath, "bell", "Settings.Interface.Section.Notifications".AsLocale("Notifications"),
            "Settings.Page.Accessibility.Notices.Blurb".AsLocale("Choose which alerts appear and which play sounds"));
        Cards(path);

        BuildAccessibilityVision();
        BuildAccessibilityHearing();
        BuildAccessibilityComfort();
        BuildAccessibilityMotor();
        AddNoticeControls(AccessibilityNoticesPath);
    }

    private void BuildAccessibilityVision()
    {
        const string path = AccessibilityVisionPath;
        Header(path, "Vision",
            "Settings.Accessibility.Vision".AsLocale("Vision"));
        Slider(path, "textscale", "Settings.Accessibility.TextScale".AsLocale("Text Size"),
            SettingsCatalog.TextScale, () => EngineSettings.TextScale,
            v => EngineSettings.TextScale = v, v => $"{v * 100f:0}%").DetailText =
                "Settings.Accessibility.TextScale.Hint".AsLocale("Adjust text across menus, chat, desktop notifications and player nameplates for your view.");
        Toggle(path, "reduceflashing", "Settings.Accessibility.ReduceFlashing".AsLocale("Reduce Flashing"),
            () => EngineSettings.ReduceFlashing, v => EngineSettings.ReduceFlashing = v,
            "Settings.Accessibility.ReduceFlashing.Hint".AsLocale("Smooths lights and disables bloom and world post-processing. Forward+ also softens sudden brightening in 3D videos and shaders. Some flashes may remain."));
        Toggle(path, "staticcustommaterials", "Settings.Accessibility.StaticCustomMaterials".AsLocale("Static Custom Materials"),
            () => EngineSettings.StaticCustomMaterials, v => EngineSettings.StaticCustomMaterials = v,
            "Settings.Accessibility.StaticCustomMaterials.Hint".AsLocale("While Reduce Flashing is on, show uploaded shaders as plain grey and hide extra shader passes. This also affects non-flashing materials."));
        Slider(path, "cursorscale", "Settings.Accessibility.CursorScale".AsLocale("Laser Cursor Size"),
            SettingsCatalog.CursorScale, () => EngineSettings.CursorScale,
            v => EngineSettings.CursorScale = v, v => $"{v * 100f:0}%");
        Toggle(path, "tooltips", "Settings.Interface.Tooltips".AsLocale("Show Tooltips"),
            () => EngineSettings.Tooltips, v => EngineSettings.Tooltips = v,
            "Settings.Interface.Tooltips.Hint".AsLocale("A small label with the name of what you point at"));

        AddPointerControls(path);
    }

    private void BuildAccessibilityHearing()
    {
        const string path = AccessibilityHearingPath;
        Header(path, "Hearing", "Settings.Accessibility.Hearing".AsLocale("Hearing"));
        Toggle(path, "monoaudio", "Settings.Accessibility.MonoAudio".AsLocale("Mono Audio"),
            () => EngineSettings.MonoAudio, v => EngineSettings.MonoAudio = v,
            "Settings.Accessibility.MonoAudio.Hint".AsLocale("Mix both channels into each ear on stereo devices"));
        Slider(path, "audiobalance", "Settings.Accessibility.AudioBalance".AsLocale("Stereo Balance"),
            SettingsCatalog.AudioBalance, () => EngineSettings.AudioBalance,
            v => EngineSettings.AudioBalance = v, v => $"{v * 100f:+0;-0;0}").DetailText =
            "Settings.Accessibility.AudioBalance.Hint".AsLocale("Negative values favour the left ear, positive values favour the right");
        Toggle(path, "voicesoundarrows", "Settings.Accessibility.VoiceSoundArrows".AsLocale("Voice Arrows"),
            () => EngineSettings.VoiceSoundArrows, v => EngineSettings.VoiceSoundArrows = v,
            "Settings.Accessibility.VoiceSoundArrows.Hint".AsLocale("Double arrows point to off-screen speakers"));
        Toggle(path, "worldsoundarrows", "Settings.Accessibility.WorldSoundArrows".AsLocale("World Sound Arrows"),
            () => EngineSettings.WorldSoundArrows, v => EngineSettings.WorldSoundArrows = v,
            "Settings.Accessibility.WorldSoundArrows.Hint".AsLocale("Single arrows point to off-screen effects and media"));
        AddVolumeControls(path);
    }

    private void BuildAccessibilityComfort()
    {
        const string path = AccessibilityComfortPath;
        Header(path, "Comfort",
            "Settings.Accessibility.Comfort"
                .AsLocale("VR Comfort"));

        Toggle(path, "seatedmode",
            "Settings.General.SeatedMode".AsLocale("Seated Mode"),
            () => EngineSettings.SeatedMode,
            v => Lumora.Core.Input.SeatedMode.SetEnabled(v),
            "Settings.General.SeatedMode.Hint"
                .AsLocale("Sit in VR, stand at full height"));

        AddMovementControls(path);
        AddTurning(path);
    }

    private void BuildAccessibilityMotor()
    {
        const string path = AccessibilityMotorPath;
        Header(path, "Motor",
            "Settings.Accessibility.Motor".AsLocale("Motor & Controls"));
        AddHandControls(path);
        AddHaptics(path);
        AddLaser(path);
    }
}
