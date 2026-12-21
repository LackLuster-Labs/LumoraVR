// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Server.Config;

// 0 turns a timer off - xlinka
public sealed record RestartPolicy(double WhenEmptyMinutes, double EveryHours, CrashPolicy OnCrash)
{
    public static readonly RestartPolicy Default = new(0, 0, CrashPolicy.Restart);
}
