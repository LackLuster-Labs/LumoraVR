// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Localization;

namespace Lumora.Source.Godot.Input.Drivers;

// both hands still on no profile 7 s into focus means the controllers never bound and the player stands there with
// dead hands and no way to say so. logged at 5 s, told three times a minute apart, then left be. a hand tracked any
// other way or either controller binding ends it, 10 s is too late - xlinka
public sealed class ControllerBindWatch
{
    public const double LogAfter = 5.0;
    public const double FirstAfter = 7.0;
    public const double Again = 60.0;
    public const int MostTimes = 3;
    public const float NoticeSeconds = 20f;

    private static readonly LocaleText TitleText = "Controllers.NotConnecting.Title".AsLocale("Your controllers aren't connecting");
    private static readonly LocaleText SteamVrLayers = "Controllers.NotConnecting.SteamVR".AsLocale(
        "SteamVR lists them under Settings, OpenXR, API Layers.");
    private static readonly LocaleText YourRuntime = "Controllers.NotConnecting.Runtime".AsLocale("your VR software");

    private static LocaleText BodyText(string runtime) => "Controllers.NotConnecting.Text".AsLocale(
        "Check they're on, then restart {0}. If they still don't work, another OpenXR add-on or overlay may be in the way, turn those off and try again.",
        runtime);
    private static LocaleText LayersFound(string layers) => "Controllers.NotConnecting.Layers".AsLocale("Add-ons on this PC: {0}.", layers);
    private static LocaleText LogsAt(string folder) => "Controllers.NotConnecting.Logs".AsLocale("The log has the details: {0}", folder);

    private double _unbound;
    private double _sinceShown;

    public int Shown { get; private set; }

    // focused seconds both hands have gone unbound
    public double UnboundFor => _unbound;

    public void Reset()
    {
        _unbound = 0.0;
        _sinceShown = 0.0;
        Shown = 0;
    }

    // true on the step a notice is due. focus time only counts, taking the headset off pauses it
    public bool Step(double dt, bool vrActive, bool focused, string? left, string? right, bool handsTracked)
    {
        if (!vrActive || handsTracked || TrackerLiveness.ProfileBound(left) || TrackerLiveness.ProfileBound(right))
        {
            Reset();
            return false;
        }
        if (!focused || dt <= 0.0)
            return false;

        _unbound += dt;
        _sinceShown += dt;
        if (Shown >= MostTimes || _unbound < FirstAfter || (Shown > 0 && _sinceShown < Again))
            return false;

        Shown++;
        _sinceShown = 0.0;
        return true;
    }

    public static string Title() => TitleText.Resolve();

    public static string Body(string? runtimeName, IReadOnlyList<string>? layersOn, string? logFolder)
    {
        bool steamVr = runtimeName?.Contains("SteamVR", System.StringComparison.OrdinalIgnoreCase) == true;
        string runtime = steamVr ? "SteamVR" : string.IsNullOrWhiteSpace(runtimeName) ? YourRuntime.Resolve() : runtimeName!;
        string text = BodyText(runtime).Resolve();
        if (steamVr)
            text += " " + SteamVrLayers.Resolve();
        if (layersOn is { Count: > 0 })
            text += " " + LayersFound(string.Join(", ", layersOn)).Resolve();
        if (!string.IsNullOrWhiteSpace(logFolder))
            text += " " + LogsAt(logFolder!).Resolve();
        return text;
    }
}
