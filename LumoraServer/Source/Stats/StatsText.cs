// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Globalization;
using System.Text;
using Lumora.Server.Terminal;

namespace Lumora.Server.Stats;

// the plain text answers to status and worlds, read off the latest snapshot - xlinka
public static class StatsText
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static string Status(ServerStats stats, string key, bool stopping)
    {
        int running = 0, people = 0;
        foreach (var world in stats.Worlds)
        {
            if (world.State == "running")
                running++;
            people += world.Users;
        }
        var text = new StringBuilder();
        text.Append(Ansi.Strong(Ansi.OneLine(stats.ServerName))).Append("  ").Append(stats.Version).Append("  up ").Append(TopRenderer.Uptime(stats.Uptime));
        if (stopping)
            text.Append("  stopping");
        text.Append('\n').AppendFormat(Invariant, "worlds {0} running of {1}, {2} {3}", running, stats.Worlds.Count, people, people == 1 ? "person" : "people");
        text.Append('\n').AppendFormat(Invariant, "frame {0:0.0} ms, {1:0} ticks/s of {2}, cpu {3:0}%, ram {4}, gc {5:0} ms/min",
            stats.FrameMs, stats.TicksPerSecond, stats.TickRate, stats.CpuPercent, TopRenderer.Size(stats.RamUsedBytes), stats.GcMsPerMinute);
        text.Append('\n').Append("key: ").Append(key);
        if (stats.LogSuppressed > 0)
            text.Append('\n').AppendFormat(Invariant, "{0:N0} repeated or noisy log lines kept off the console so far", stats.LogSuppressed);
        return text.ToString();
    }

    public static string Worlds(ServerStats stats)
    {
        if (stats.Worlds.Count == 0)
            return "no worlds";
        var text = new StringBuilder();
        text.Append("  #  name                state      access    mode     users  port   session");
        foreach (var world in stats.Worlds)
        {
            text.Append('\n').AppendFormat(Invariant, "  {0,-2} {1} {2,-10} {3,-9} {4,-8} {5,5}  {6,-6} {7}",
                world.Number, Ansi.Strong(Pad(Ansi.OneLine(world.Name), 19)), world.State, world.Access, world.Mode,
                $"{world.Users}/{world.MaxUsers}", world.Port > 0 ? world.Port.ToString(Invariant) : "-",
                world.SessionId.Length > 0 ? world.SessionId + (world.Listed ? " (listed)" : string.Empty) : "-");
        }
        return text.ToString();
    }

    private static string Pad(string text, int width)
        => text.Length > width ? text.Substring(0, width - 1) + "~" : text.PadRight(width);
}
