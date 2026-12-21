// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Server.Stats;

// built on the main thread once a second and swapped whole, the console thread reads it and nothing else - xlinka
public sealed record ServerStats
{
    public DateTime Time { get; init; }
    public TimeSpan Uptime { get; init; }
    public string ServerName { get; init; } = string.Empty;
    public string Version { get; init; } = string.Empty;
    public string KeyLabel { get; init; } = string.Empty;
    public string? RelayNode { get; init; }
    public int RelayMs { get; init; } = -1;
    public double CpuPercent { get; init; }
    public long RamUsedBytes { get; init; }
    public long RamTotalBytes { get; init; }
    public long GcHeapBytes { get; init; }
    public double GcMsPerMinute { get; init; }
    public double FrameMs { get; init; }
    public int TickRate { get; init; }
    public double TicksPerSecond { get; init; }
    public long LogSuppressed { get; init; }
    public int CloudTransfers { get; init; }
    public long PixelPoolBytes { get; init; }
    public long ContentCacheBytes { get; init; }
    public IReadOnlyList<WorldStats> Worlds { get; init; } = Array.Empty<WorldStats>();

    public static readonly ServerStats Empty = new();
}
