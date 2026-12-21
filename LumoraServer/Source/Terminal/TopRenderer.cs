// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Lumora.Server.Stats;

namespace Lumora.Server.Terminal;

// one full screen of the live view as rows of text, no terminal in here. bold markers are the only styling - xlinka
public static class TopRenderer
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static List<string> Render(ServerStats stats, int focusWorld, TopPanel panel, int width, int height, DateTime now)
    {
        width = System.Math.Max(60, width);
        height = System.Math.Max(12, height);
        var rows = new List<string>(height);

        var header = new StringBuilder();
        header.Append(" Lumora Server  ").Append(Ansi.Strong(Ansi.OneLine(stats.ServerName))).Append("  ").Append(stats.Version)
            .Append("  up ").Append(Uptime(stats.Uptime));
        if (stats.KeyLabel.Length > 0)
            header.Append("  key ").Append(stats.KeyLabel);
        if (!string.IsNullOrEmpty(stats.RelayNode))
            header.Append("  relay ").Append(stats.RelayNode).Append(stats.RelayMs >= 0 ? $" {stats.RelayMs} ms" : string.Empty);
        rows.Add(header.ToString());

        double ramPercent = stats.RamTotalBytes > 0 ? 100.0 * stats.RamUsedBytes / stats.RamTotalBytes : 0;
        rows.Add(string.Format(Invariant, " CPU [{0}] {1,3:0}%   RAM {2:0.00} / {3:0.0} GB [{4}] {5,2:0}%   GC {6:0} ms/min   frame {7:0.0} ms @ {8}",
            Bar(stats.CpuPercent, 15), stats.CpuPercent, Gb(stats.RamUsedBytes), Gb(stats.RamTotalBytes), Bar(ramPercent, 12), ramPercent,
            stats.GcMsPerMinute, stats.FrameMs, stats.TickRate));

        rows.Add(Rule(" -- Worlds ", width));
        rows.Add("  #  name          access   users  frame   components  slots   in / out kB/s   saved");
        WorldStats? focused = null;
        foreach (var world in stats.Worlds)
        {
            if (world.Number == focusWorld)
                focused = world;
            string users = $"{world.Users}/{world.MaxUsers}";
            string name = Fit(Ansi.OneLine(world.Name), 13);
            rows.Add(string.Format(Invariant, "  {0,-2} {1} {2,-8} {3,5}  {4,-6} {5,11:N0}  {6,6:N0}  {7,6:N0} / {8,-6:N0} {9}",
                world.Number, Ansi.Strong(name), Fit(world.State == "running" ? world.Access : world.State, 8), users,
                world.State == "running" ? Ms(world.FrameMs) : "-", world.Components, world.Slots,
                world.InBytesPerSecond / 1024.0, world.OutBytesPerSecond / 1024.0, Ago(world.SavedAt, now)));
        }
        if (stats.Worlds.Count == 0)
            rows.Add("  (no worlds)");
        focused ??= stats.Worlds.Count > 0 ? stats.Worlds[0] : null;

        string focusName = focused != null ? Ansi.Strong(Ansi.OneLine(focused.Name)) : "-";
        int footer = 1;
        int left = height - rows.Count - footer;

        if (panel == TopPanel.Components)
            AddComponents(rows, focused, focusName, width, left);
        else if (panel == TopPanel.Network)
            AddNetwork(rows, stats, focused, focusName, width, left);
        else if (panel == TopPanel.Users)
            AddUsers(rows, focused, focusName, width, left, now);
        else
        {
            int split = System.Math.Min(54, width / 2);
            int pairRows = System.Math.Min(3, System.Math.Max(0, left - 3));
            rows.Add(Rule($" -- Heaviest components ({focusName}) ", split - 2, Visible) + "  " + Rule(" -- Network ", width - split, Visible));
            var net = NetworkLines(stats, focused);
            for (int i = 0; i < pairRows; i++)
            {
                string component = focused != null && i < focused.Heaviest.Count ? ComponentLine(focused.Heaviest[i]) : string.Empty;
                rows.Add(Pad(component, split) + (i < net.Count ? net[i] : string.Empty));
            }
            AddUsers(rows, focused, focusName, width, height - rows.Count - footer, now);
        }

        while (rows.Count < height - footer)
            rows.Add(string.Empty);
        if (rows.Count > height - footer)
            rows.RemoveRange(height - footer, rows.Count - (height - footer));
        string keys = " [1-9] world  [c] components  [n] network  [u] users  [q] back to prompt";
        string clock = now.ToString("HH:mm:ss", Invariant);
        rows.Add(Pad(keys, System.Math.Max(keys.Length + 1, width - clock.Length - 1)) + clock);

        for (int i = 0; i < rows.Count; i++)
            rows[i] = Clip(rows[i], width);
        return rows;
    }

    private static void AddComponents(List<string> rows, WorldStats? world, string name, int width, int room)
    {
        rows.Add(Rule($" -- Heaviest components ({name}) ", width, Visible));
        int count = world?.Heaviest.Count ?? 0;
        for (int i = 0; i < System.Math.Min(count, room - 1); i++)
            rows.Add(ComponentLine(world!.Heaviest[i]));
        if (count == 0)
            rows.Add("  (nothing timed yet)");
    }

    private static void AddNetwork(List<string> rows, ServerStats stats, WorldStats? world, string name, int width, int room)
    {
        rows.Add(Rule($" -- Network ({name}) ", width, Visible));
        foreach (var line in NetworkLines(stats, world))
            rows.Add(line);
        if (world != null)
        {
            rows.Add(string.Format(Invariant, "  session {0}  port {1}  {2}{3}", world.SessionId.Length > 0 ? world.SessionId : "-",
                world.Port > 0 ? world.Port.ToString(Invariant) : "-", world.Listed ? "listed" : "not listed", world.Hidden ? ", hidden" : string.Empty));
            rows.Add(string.Format(Invariant, "  total in {0} / out {1}", Size(world.InBytes), Size(world.OutBytes)));
        }
    }

    private static void AddUsers(List<string> rows, WorldStats? world, string name, int width, int room, DateTime now)
    {
        if (room <= 0)
            return;
        rows.Add(Rule($" -- Users ({name}) ", width, Visible));
        int count = world?.People.Count ?? 0;
        if (count == 0 && room > 1)
            rows.Add("  (nobody here)");
        int nameWidth = 6;
        for (int i = 0; i < count; i++)
            nameWidth = System.Math.Max(nameWidth, System.Math.Min(20, world!.People[i].Name.Length));
        int available = room - 1;
        for (int i = 0; i < count; i++)
        {
            if (count > available && i >= available - 1)
            {
                if (available > 0)
                    rows.Add($"  ... {count - i} more");
                break;
            }
            var person = world!.People[i];
            rows.Add(string.Format(Invariant, "  {0} {1,-8} ping {2,3} ms  {3,-8} joined {4}{5}{6}",
                Pad(Fit(Ansi.OneLine(person.Name), nameWidth), nameWidth), Fit(person.Role, 8), person.PingMs, person.Relayed ? "relayed" : "direct",
                Since(person.JoinedAt, now), person.Present ? string.Empty : "  away", person.Silenced ? "  silenced" : string.Empty));
        }
    }

    private static List<string> NetworkLines(ServerStats stats, WorldStats? world)
    {
        var net = world?.Network ?? NetworkStats.None;
        double total = world == null ? 0 : world.InBytesPerSecond + world.OutBytesPerSecond;
        return new List<string>
        {
            string.Format(Invariant, "direct {0}  relayed {1}   loss {2:0.0}%", net.Direct, net.Relayed, net.LossPercent),
            string.Format(Invariant, "streams {0:N0}/s   world {1}/s", net.StreamsPerSecond, Size(total)),
            string.Format(Invariant, "downloads {0}  uploads {1}  cloud {2}", net.Downloads, net.Uploads, stats.CloudTransfers),
        };
    }

    private static string ComponentLine(ComponentCost cost)
        => string.Format(Invariant, "  {0} {1,5:0.0} ms {2,7:N0}", Pad(Fit(cost.Name, 19), 19), cost.Ms, cost.Count);

    public static string Bar(double percent, int width)
    {
        int filled = (int)System.Math.Round(System.Math.Clamp(percent, 0, 100) / 100.0 * width);
        return new string('#', filled) + new string('.', width - filled);
    }

    public static string Uptime(TimeSpan span)
    {
        if (span.TotalDays >= 1)
            return string.Format(Invariant, "{0}d {1:00}:{2:00}", (int)span.TotalDays, span.Hours, span.Minutes);
        return string.Format(Invariant, "{0:00}:{1:00}:{2:00}", span.Hours, span.Minutes, span.Seconds);
    }

    public static string Ago(DateTime? at, DateTime now)
    {
        if (at is not { } when)
            return "never";
        var span = now - when;
        if (span.TotalSeconds < 60)
            return "just now";
        if (span.TotalMinutes < 90)
            return $"{(int)span.TotalMinutes} min ago";
        return string.Format(Invariant, "{0:0.#} h ago", span.TotalHours);
    }

    public static string Since(DateTime at, DateTime now)
    {
        var span = now - at;
        if (span.TotalMinutes < 1)
            return $"{System.Math.Max(0, (int)span.TotalSeconds)} s";
        if (span.TotalMinutes < 90)
            return $"{(int)span.TotalMinutes} min";
        return $"{(int)span.TotalHours} h";
    }

    public static string Size(double bytes)
    {
        if (bytes >= 1 << 30)
            return (bytes / (1 << 30)).ToString("0.0", Invariant) + " GB";
        if (bytes >= 1 << 20)
            return (bytes / (1 << 20)).ToString("0.0", Invariant) + " MB";
        return (bytes / 1024.0).ToString("0", Invariant) + " kB";
    }

    private static string Ms(double ms) => ms.ToString("0.0", Invariant) + " ms";

    private static double Gb(long bytes) => bytes / (double)(1L << 30);

    private static string Rule(string title, int width) => Rule(title, width, Visible);

    private static string Rule(string title, int width, Func<string, int> visible)
    {
        int length = visible(title);
        return length >= width ? title : title + new string('-', width - length);
    }

    // width as it shows, the bold markers take no room - xlinka
    public static int Visible(string text)
    {
        int n = 0;
        foreach (char c in text)
        {
            if (c != Ansi.BoldOpen && c != Ansi.BoldClose)
                n++;
        }
        return n;
    }

    private static string Pad(string text, int width)
    {
        int length = Visible(text);
        return length >= width ? text : text + new string(' ', width - length);
    }

    private static string Fit(string text, int width)
        => text.Length <= width ? text.PadRight(width) : text.Substring(0, System.Math.Max(1, width - 1)) + "~";

    // cut to the screen by what shows, a cut inside bold closes the bold - xlinka
    public static string Clip(string text, int width)
    {
        if (Visible(text) <= width)
            return text;
        var built = new StringBuilder(width + 4);
        int shown = 0;
        bool open = false;
        foreach (char c in text)
        {
            if (c == Ansi.BoldOpen)
            {
                open = true;
                built.Append(c);
                continue;
            }
            if (c == Ansi.BoldClose)
            {
                open = false;
                built.Append(c);
                continue;
            }
            if (shown >= width)
                break;
            built.Append(c);
            shown++;
        }
        if (open)
            built.Append(Ansi.BoldClose);
        return built.ToString();
    }
}
