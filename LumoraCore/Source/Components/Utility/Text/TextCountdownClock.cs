// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text;
using Lumora.Core.Networking.Sync;
using Lumora.Script;

namespace Lumora.Core.Components.Utility;

[ComponentCategory("Utility/Text")]
[DefaultUpdateOrder(-100)]
public class TextCountdownClock : Component
{
    public readonly SyncTimeAnchor Deadline = new();

    // what Restart counts down from, seconds
    [Quantity(typeof(TimeKind))]
    public readonly Sync<double> Duration;

    public readonly Sync<bool> AllowNegative;

    public readonly Sync<bool> ShowTenths;

    public readonly FieldDrive<string> Text;

    private string? _formatted;
    private long _lastTick = long.MinValue;

    public TextCountdownClock()
    {
        Duration = new Sync<double>(this, 60d);
        AllowNegative = new Sync<bool>(this, false);
        ShowTenths = new Sync<bool>(this, false);
        Text = new FieldDrive<string>(this) { LocalValueOnly = true };
    }

    // seconds left. full duration while the deadline is unset, so a never-started countdown reads ready, not finished
    public double Remaining
    {
        get
        {
            if (!Deadline.IsSet)
                return Duration.Value;
            double left = -Deadline.Elapsed;
            return AllowNegative.Value || left > 0d ? left : 0d;
        }
    }

    public bool IsFinished => Deadline.IsSet && Deadline.Elapsed >= 0d;

    [SyncMethod]
    public void Restart()
    {
        // anchor replicates, one peer sets it and all count from it
        // otherwise two peers restarting at once write different instants
        if (World?.IsAuthority == true)
            Deadline.SetIn(Duration.Value);
    }

    [SyncMethod]
    public void Stop()
    {
        if (World?.IsAuthority == true)
            Deadline.Clear();
    }

    public override void OnUpdate(float delta)
    {
        if (!Text.IsLinkValid)
            return;

        double remaining = Remaining;
        // rebuild only when the DISPLAYED value moves, 10 strings a second at tenths, 1 at whole seconds
        double resolution = ShowTenths.Value ? 10d : 1d;
        long tick = (long)System.Math.Floor(remaining * resolution);
        if (tick != _lastTick)
        {
            _lastTick = tick;
            _formatted = Render(remaining);
        }

        Text.SetValue(_formatted!);
    }

    private string Render(double remaining)
    {
        bool negative = remaining < 0d;
        double magnitude = negative ? -remaining : remaining;

        int hours = (int)(magnitude / 3600d);
        int minutes = (int)(magnitude / 60d) % 60;
        int seconds = (int)magnitude % 60;
        string sign = negative ? "-" : string.Empty;

        string body = hours > 0
            ? $"{sign}{hours}:{minutes:00}:{seconds:00}"
            : $"{sign}{minutes}:{seconds:00}";

        if (!ShowTenths.Value)
            return body;

        int tenths = (int)(magnitude * 10d) % 10;
        return $"{body}.{tenths}";
    }
}
