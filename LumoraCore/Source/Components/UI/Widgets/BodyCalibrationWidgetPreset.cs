// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

[ComponentCategory("Hidden")]
public sealed class BodyCalibrationWidgetPreset : ToggleWidgetPreset
{
    public const float CardHeight = 54f;

    private World? _pending;
    private World? _lastWorld;
    private string? _failure;

    protected override string Title => "Widget.BodyCalibration.Title".AsLocale("Full-body calibration").Resolve();
    protected override string? Icon => "avatar";
    protected override color IconTint => ActionColour.Of(ActionColour.Calibrate);
    protected override bool StateLine => true;
    protected override int StateRevision => StateText(Value).GetHashCode(StringComparison.Ordinal);

    protected override bool Value
    {
        get => FocusedWorld is { IsUserspace: false } world && TrackerCalibration.FindActive(world) != null;
        set
        {
            var world = FocusedWorld;
            if (world == null || world.IsUserspace || _pending != null)
                return;
            _pending = world;
            _lastWorld = world;
            _failure = null;
            var uiWorld = World;
            world.RunSynchronously(() =>
            {
                bool started = false;
                string? failure = null;
                try
                {
                    if (IsDestroyed || world.IsDisposed || FocusedWorld != world)
                        return;
                    if (!value)
                        TrackerCalibration.FindActive(world)?.Cancel();
                    else if (!TrackerCalibration.TryBeginForLocalUser(world, out var reason))
                        failure = reason;
                    else
                        started = true;
                }
                catch (Exception ex)
                {
                    Logging.Logger.Warn($"Tracker calibration failed: {ex.GetType().Name}");
                    failure = "Settings.Tracking.Calibration.Failed".AsLocale("Calibration could not start. Try again.").Resolve();
                }
                finally
                {
                    uiWorld?.RunSynchronously(() =>
                    {
                        if (IsDestroyed || _pending != world)
                            return;
                        _pending = null;
                        _failure = failure;
                        if (started && FocusedWorld == world)
                            UserspaceDashboard.LocalInstance?.Close();
                    });
                }
            });
        }
    }

    protected override void Poll()
    {
        if (FocusedWorld != _lastWorld || _pending is { IsDisposed: true })
        {
            _pending = null;
            _failure = null;
            _lastWorld = FocusedWorld;
        }
        base.Poll();
    }

    protected override string StateText(bool on)
    {
        if (on)
            return "Widget.BodyCalibration.Cancel".AsLocale("Calibrating; click to cancel").Resolve();
        if (_pending != null)
            return "Widget.BodyCalibration.Starting".AsLocale("Starting calibration...").Resolve();
        if (FocusedWorld is not { IsUserspace: false })
            return WidgetLocale.NoWorld.Resolve();
        if (!TrackerCalibration.TrackersReady(out var reason))
            return reason;
        return _failure ?? "Widget.BodyCalibration.Start".AsLocale("T-pose, line up, pull both triggers").Resolve();
    }
}
