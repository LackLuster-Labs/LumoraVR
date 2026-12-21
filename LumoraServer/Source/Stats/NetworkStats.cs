// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Server.Stats;

public sealed record NetworkStats(int Direct, int Relayed, float LossPercent, double StreamsPerSecond, double DeltasPerSecond,
    int Downloads, int Uploads)
{
    public static readonly NetworkStats None = new(0, 0, 0f, 0, 0, 0, 0);
}
