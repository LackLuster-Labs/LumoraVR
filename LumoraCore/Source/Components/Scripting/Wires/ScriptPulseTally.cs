// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Localization;

namespace Lumora.Core.Components.Scripting;

// Owner-only counts, sent at most once per SendSeconds while changing. Lazily created and never saved.
[ComponentCategory("Hidden")]
public sealed class ScriptPulseTally : Component
{
    private const string TallySlotName = "ScriptPulseTally";
    public const double SendSeconds = 0.5;
    private const int MostNamed = 3;

    [NonPersistent]
    public readonly SyncList<ScriptPulseCount> Counts = new();

    private readonly Dictionary<ScriptGraphNode, double> _sentAt = new();

    private int RunsOf(ScriptGraphNode node)
    {
        for (int i = 0; i < Counts.Count; i++)
        {
            if (ReferenceEquals(Counts[i].Node.Target, node))
                return Counts[i].Runs.Value;
        }
        return 0;
    }

    private static ScriptPulseTally? Of(User user)
    {
        var root = user.Root?.Slot;
        if (root == null || root.IsDestroyed)
            return null;
        var tally = root.FindChild(TallySlotName, false)?.GetComponent<ScriptPulseTally>();
        return tally is { IsDestroyed: false } && tally.ReferenceID.GetUserByte() == user.AllocationID.Value ? tally : null;
    }

    private static ScriptPulseTally? Mine(World world)
    {
        var local = world.LocalUser;
        var root = local?.Root?.Slot;
        if (local == null || root == null || root.IsDestroyed)
            return null;
        if (Of(local) is { } existing)
            return existing;
        if (!world.IsLocalAllocationReady)
            return null;
        using (world.DataModelPermissions?.EnterActor(local))
        {
            var slot = world.AddLocalUserSlot(root, TallySlotName);
            slot.Persistent.Value = false;
            using (world.EnterLocalUserAllocation())
                return slot.AttachComponent<ScriptPulseTally>();
        }
    }

    // local count for node, sent once it changed and the last send is old enough
    // a count back at zero from a graph restart takes this machine off the card
    internal static void Note(World world, ScriptGraphNode node, int runs, double now, ref ScriptPulseTally? mine)
    {
        if (mine is { IsDestroyed: true })
            mine = null;
        if (runs <= 0 && mine == null)
            return;
        mine ??= Mine(world);
        if (mine == null || mine.RunsOf(node) == runs || (mine._sentAt.TryGetValue(node, out var at) && now - at < SendSeconds && runs > 0))
            return;
        mine._sentAt[node] = now;
        mine.Write(node, runs);
    }

    private void Write(ScriptGraphNode node, int runs)
    {
        using (World?.DataModelPermissions?.EnterActor(World.LocalUser))
        {
            for (int i = Counts.Count - 1; i >= 0; i--)
            {
                var count = Counts[i];
                var counted = count.Node.Target;
                if (counted == null || counted.IsDestroyed)
                {
                    if (counted != null)
                        _sentAt.Remove(counted);
                    Counts.RemoveAt(i);
                    continue;
                }
                if (!ReferenceEquals(counted, node))
                    continue;
                if (runs > 0)
                    count.Runs.Value = runs;
                else
                    Counts.RemoveAt(i);
                return;
            }
            if (runs <= 0)
                return;
            ScriptPulseCount added;
            using (World!.EnterLocalUserAllocation())
                added = Counts.Add();
            added.Node.Target = node;
            added.Runs.Value = runs;
        }
    }

    // Pulse card text: who it ran on and how often, the local count live and everyone else's as last sent
    internal static string Readout(World world, ScriptGraphNode node, int localRuns, List<User> users)
    {
        var counted = new List<(string Name, bool Host, int Runs)>();
        world.GetAllUsers(users);
        foreach (var user in users)
        {
            if (user == null || user.IsDestroyed)
                continue;
            int runs = ReferenceEquals(user, world.LocalUser) ? localRuns : Of(user)?.RunsOf(node) ?? 0;
            if (runs > 0)
                counted.Add((user.UserName.Value ?? string.Empty, user.IsHost, runs));
        }
        if (counted.Count == 0)
            return "Loom.Pulse.Never".AsLocale("ran 0 times").Resolve();
        if (counted.Count == 1)
            return "Loom.Pulse.RanOn".AsLocale("{0, plural, one {ran once} other {ran # times}} on {1}",
                counted[0].Runs, Named(counted[0])).Resolve();
        // same order on every machine, host first then by name
        counted.Sort((a, b) => a.Host != b.Host ? (a.Host ? -1 : 1) : string.CompareOrdinal(a.Name, b.Name));
        var parts = new List<string>(MostNamed + 1);
        for (int i = 0; i < counted.Count && i < MostNamed; i++)
            parts.Add($"{Named(counted[i])} {counted[i].Runs}");
        if (counted.Count > MostNamed)
            parts.Add("Loom.Pulse.More".AsLocale("{0} more", counted.Count - MostNamed).Resolve());
        return string.Join(", ", parts);
    }

    private static string Named((string Name, bool Host, int Runs) counted)
    {
        string name = counted.Name.Length == 0 ? "Loom.Pulse.Someone".AsLocale("someone").Resolve() : counted.Name;
        return counted.Host ? "Loom.Pulse.Host".AsLocale("{0} (host)", name).Resolve() : name;
    }
}
