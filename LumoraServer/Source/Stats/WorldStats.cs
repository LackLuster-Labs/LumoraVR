// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Server.Stats;

public sealed record WorldStats
{
    public int Number { get; init; }
    public string Name { get; init; } = string.Empty;
    public string State { get; init; } = string.Empty;
    public string Access { get; init; } = string.Empty;
    public string Mode { get; init; } = string.Empty;
    public int Users { get; init; }
    public int MaxUsers { get; init; }
    public double FrameMs { get; init; }
    public int Components { get; init; }
    public int Slots { get; init; }
    public double InBytesPerSecond { get; init; }
    public double OutBytesPerSecond { get; init; }
    public ulong InBytes { get; init; }
    public ulong OutBytes { get; init; }
    public DateTime? SavedAt { get; init; }
    public string SessionId { get; init; } = string.Empty;
    public int Port { get; init; }
    public bool Listed { get; init; }
    public bool Hidden { get; init; }
    public DateTime? RunningSince { get; init; }
    public IReadOnlyList<ComponentCost> Heaviest { get; init; } = Array.Empty<ComponentCost>();
    public IReadOnlyList<UserStats> People { get; init; } = Array.Empty<UserStats>();
    public NetworkStats Network { get; init; } = NetworkStats.None;
}
