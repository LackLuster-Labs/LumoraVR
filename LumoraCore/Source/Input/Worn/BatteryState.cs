// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Input.Worn;

public struct BatteryState
{
    // 0..1, -1 = not reported
    public float Level;
    public bool Charging;
    public BatteryStep Step;

    // for display only, levels from this source arent comparable enough to warn with
    public bool ShowOnly;

    public static BatteryState Unknown => new() { Level = -1f };

    public readonly bool HasLevel => Level >= 0f && float.IsFinite(Level);
    public readonly bool Known => HasLevel || Step != BatteryStep.Unknown;

    // whole percent, -1 = unknown, used for everything shown and compared
    public readonly int Percent => HasLevel ? (int)System.MathF.Round(System.Math.Clamp(Level, 0f, 1f) * 100f) : -1;

    public readonly bool LooksLike(in BatteryState other)
        => Percent == other.Percent && Charging == other.Charging && Step == other.Step;

    public static BatteryState Of(float level, bool charging = false, bool showOnly = false)
        => new() { Level = level >= 0f && float.IsFinite(level) ? System.Math.Min(level, 1f) : -1f, Charging = charging, ShowOnly = showOnly };

    public static BatteryState Of(BatteryStep step, bool charging = false) => new() { Level = -1f, Step = step, Charging = charging };
}
