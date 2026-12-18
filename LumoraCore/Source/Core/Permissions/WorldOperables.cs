// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Lumora.Core.Components;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Audio;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Components.Media;
using Lumora.Core.Components.Scripting;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core;

// what a world hands people to work, read on the host for StrictWorldWrites. a value a guest sends into world content
// stands when it is a controls own value, a players transport, a per person value, a world variable or selector, or
// something a control, a press receiver, a player or a graph binding of the worlds own points at. only refs the host
// wired count, a ref a guest rewrote opens nothing -xlinka
internal static class WorldOperables
{
    // a lookup that misses rebuilds at most this often, sooner when something came or went since so a control or graph
    // just made counts within a second. a miss from an honest game is rare, it is mostly a write the world never handed
    // out, and a rebuild of a 40k component world is 20 to 90 ms so a modified game spamming misses cant buy more -xlinka
    private const double RebuildSeconds = 5.0;
    private const double ChangedRebuildSeconds = 1.0;

    private sealed class Index
    {
        public readonly HashSet<ulong> Ids = new();
        public double BuiltAt = double.NegativeInfinity;
        public long BuiltChanges = -1;
    }

    private static readonly ConditionalWeakTable<World, Index> Indexes = new();

    // every machine keeps its own, a guests game judges its own graphs writes by the same list before sending them
    public static bool Covers(IWorldElement element)
    {
        var world = element.World;
        if (world == null || world.IsDisposed)
            return false;
        var index = Indexes.GetValue(world, static _ => new Index());
        lock (index)
        {
            if (Found(index, element))
                return true;
            double now = world.Time.TotalTime;
            long changes = world.ReferenceController?.ElementChanges ?? 0;
            double age = now - index.BuiltAt;
            if (age < ChangedRebuildSeconds || (age < RebuildSeconds && changes == index.BuiltChanges))
                return false;
            Build(world, index);
            index.BuiltAt = now;
            index.BuiltChanges = changes;
            return Found(index, element);
        }
    }

    // a member, the list or object holding it, then its component or slot. a slot handed out opens its own fields,
    // never the components on it
    private static bool Found(Index index, IWorldElement element)
    {
        IWorldElement? at = element;
        for (int depth = 0; at != null && depth < 8; depth++)
        {
            if (index.Ids.Contains(at.ReferenceID.RawValue))
                return true;
            if (at is Component or Slot)
                return false;
            at = (at as SyncElement)?.Parent ?? (at as Worker)?.Parent;
        }
        return false;
    }

    private static void Build(World world, Index index)
    {
        index.Ids.Clear();
        var root = world.RootSlot;
        if (root == null)
            return;
        foreach (var slot in root.GetDescendants(includeSelf: false))
        {
            if (slot.IsLocalElement)
                continue;
            foreach (var component in slot.Components)
            {
                if (component.IsDestroyed || !component.ReferenceID.IsAuthorityID)
                    continue;
                OwnValues(component, index.Ids);
                if (IsOperator(component))
                    PointedAt(component, index.Ids);
            }
        }
    }

    private static bool IsOperator(Component component)
        => component is Helio.UI.PointerElement or IPressReceiver or Helio.UI.IButtonPressReceiver or ScriptGraphNode
            or VideoPlayer or AudioPlayer;

    // the values a control, a player or a per person value is there to have changed by whoever uses it
    private static void OwnValues(Component component, HashSet<ulong> ids)
    {
        switch (component)
        {
            case Helio.UI.Slider slider: Add(ids, slider.Value); break;
            case Helio.UI.Pad2D pad: Add(ids, pad.Value); break;
            case Helio.UI.CircularSlider dial: Add(ids, dial.Value); break;
            case Helio.UI.Checkbox box: Add(ids, box.IsChecked); break;
            case Helio.UI.Radio radio: Add(ids, radio.IsChecked); break;
            case Helio.UI.Dropdown list: Add(ids, list.Selected); Add(ids, list.Value); Add(ids, list.Ticked); break;
            case Helio.UI.ScrollRect scroll: Add(ids, scroll.Scroll); break;
            case Helio.UI.TextInput text when !text.ReadOnly.Value: Add(ids, text.Text); break;
            case AudioClipPlayer clip: Add(ids, clip.Playback); Add(ids, clip.Loop); break;
            // what the worlds graphs keep under a name for every machine
            case ScriptObjectState state: Add(ids, state.Synced); Add(ids, state.References); break;
            // the number typed into the field it reads
            case Components.Utility.TextInputFloatParser parser: Add(ids, parser.ParsedValue); break;
            default:
                // the worlds named variables and selectors are how its graphs and controls hand state about, a
                // selector writing back into its list runs on whoever changed it
                if (component.GetType() is { IsGenericType: true } open
                    && (open.GetGenericTypeDefinition() == typeof(Components.Variables.ValueVariable<>)
                        || open.GetGenericTypeDefinition() == typeof(Components.Variables.ReferenceVariable<>)
                        || open.GetGenericTypeDefinition() == typeof(Components.Utility.ValueSelector<>)))
                {
                    for (int i = 0; i < component.SyncMemberCount; i++)
                    {
                        string name = component.GetSyncMemberName(i);
                        if (name is "Value" or "Reference" or "Index" or "Values")
                            Add(ids, component.GetSyncMember(i) as IWorldElement);
                    }
                    break;
                }
                // per person rows, each machine writes its own person's
                if (component.GetType() is { IsGenericType: true } tally && tally.GetGenericTypeDefinition() == typeof(Components.Assets.AssetLoadTally<>))
                {
                    for (int i = 0; i < component.SyncMemberCount; i++)
                    {
                        if (component.GetSyncMemberName(i) == "Rows")
                            Add(ids, component.GetSyncMember(i) as IWorldElement);
                    }
                    break;
                }
                if (component.GetType() is not { IsGenericType: true } type || type.GetGenericTypeDefinition() != typeof(Components.Utility.PerUserValue<>))
                    break;
                for (int i = 0; i < component.SyncMemberCount; i++)
                {
                    if (component.GetSyncMemberName(i) == nameof(Components.Utility.PerUserValue<int>.Overrides))
                        Add(ids, component.GetSyncMember(i) as IWorldElement);
                }
                break;
        }
    }

    // what an operator of the worlds own points at, through refs the host wired
    private static void PointedAt(Component component, HashSet<ulong> ids)
    {
        if (component is ScriptGraphNode node)
        {
            foreach (var value in node.Values)
                Target(value.Reference, ids);
            return;
        }
        for (int i = 0; i < component.SyncMemberCount; i++)
        {
            switch (component.GetSyncMember(i))
            {
                case ISyncRef reference:
                    Target(reference, ids);
                    break;
                case ISyncList list:
                    foreach (var entry in list.Elements)
                    {
                        if (entry is ISyncRef inList)
                            Target(inList, ids);
                    }
                    break;
            }
        }
    }

    private static void Target(ISyncRef reference, HashSet<ulong> ids)
    {
        if (reference is ConflictingSyncElement { LastModifyingUser: { } writer } && !writer.IsHost)
            return;
        switch (reference.Target)
        {
            case null:
                return;
            // a player handed to a control opens its transport, not how the picture is made
            case VideoProvider video:
                Add(ids, video.Playback);
                Add(ids, video.URL);
                Add(ids, video.Stream);
                Add(ids, video.PreferredBackend);
                Add(ids, video.AudioTrack);
                return;
            case IWorldElement target when !target.ReferenceID.IsLocalID:
                ids.Add(target.ReferenceID.RawValue);
                return;
        }
    }

    private static void Add(HashSet<ulong> ids, IWorldElement? member)
    {
        if (member != null && !member.ReferenceID.IsNull)
            ids.Add(member.ReferenceID.RawValue);
    }
}
