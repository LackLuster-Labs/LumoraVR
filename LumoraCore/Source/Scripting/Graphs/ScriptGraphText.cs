// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Lumora.Core.Components;
using Lumora.Core.Components.Scripting;
using Lumora.Core.Components.UI;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Networking.Session;
using Lumora.Core.Networking.Sync;
using Lumora.Script;
using Lumora.Script.LoomSharp;
using LoomDiagnostic = Lumora.Script.LoomSharp.LoomDiagnostic;

namespace Lumora.Core.Scripting;

// store positions in the group's home space so carrying it leaves layout unchanged
// apply only changed fields, preserving node IDs and execution state - xlinka
public static class ScriptGraphText
{
    public static readonly LocaleText ApplyStep = LocaleText.Keyed("Loom.Undo.Text", "Apply Loom Text");

    private static readonly LocaleText MayNotChange = LocaleText.Keyed("Loom.Text.MayNotChange", "you may not change some of these nodes");
    private static readonly LocaleText MayNotAdd = LocaleText.Keyed("Loom.Text.MayNotAdd", "you may not add nodes there");
    private static readonly LocaleText MayNotRemove = LocaleText.Keyed("Loom.Text.MayNotRemove", "you may not delete some of these nodes");
    private static readonly LocaleText NoBuilding = LocaleText.Keyed("Loom.Tool.NoBuilding", "building is not allowed here");
    private static readonly LocaleText Unbound = LocaleText.Keyed("Loom.Text.Unbound", "ref {0} has nothing to point at here, bind it on its node");

    // new cards left of what they feed and right of what runs before them, gaps in metres at size one
    private const float GapX = ShaderGraphBuilder.ColumnGap;
    private const float GapY = ShaderGraphBuilder.RowGap;
    private const int MaxPathDepth = 4;

    public static NodeRegistry Registry => GraphLanguage.Script.Registry;

    // main thread, reads the nodes once
    public static ScriptGraphTextSnapshot? Snapshot(ScriptNodeGroup? group)
    {
        // nodes made or gone this frame join or leave on the next regroup, so take it now
        group?.World?.ScriptsIfAny?.Groups.Flush();
        if (group is { IsDestroyed: true })
            group = group.Current;
        if (group == null || group.IsDestroyed || group.Members.Count == 0)
            return null;
        var build = ScriptGraphPacking.Build(group, withPositions: false, validate: false);
        var frame = FrameOf(group);
        var kept = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var node in build.Graph.Nodes)
        {
            if (!build.Nodes.TryGetValue(node.Id, out var live) || live.Slot is not { IsDestroyed: false } slot)
                continue;
            InFrame(slot, frame, out var position, out var rotation);
            node.Position = position;
            node.Rotation = rotation;
            // comments ride along as editor extras, the graph that runs is built without them
            if (string.IsNullOrEmpty(live.Note.Value))
                continue;
            kept[node.Id] = live.Note.Value;
            var notes = LoomNotes.Unpack(live.Note.Value);
            node.Note = notes.Note;
            node.EndNote = notes.EndNote;
            node.Name = notes.Name;
            build.Graph.Header ??= notes.Header;
            build.Graph.Footer ??= notes.Footer;
        }
        var paths = new string?[build.Bindings.Count];
        for (int i = 0; i < paths.Length; i++)
            paths[i] = PathOf(build.Bindings[i], frame);
        return new ScriptGraphTextSnapshot(group, build, frame, paths, kept);
    }

    // any thread, throws when the graph has no text form
    public static LoomPrintResult Print(ScriptGraphTextSnapshot snapshot) => Print(snapshot, 0);

    // width breaks long statements to fit a panel that many characters across, 0 never breaks
    public static LoomPrintResult Print(ScriptGraphTextSnapshot snapshot, int width)
        => LoomText.Print(snapshot.Graph, Registry, new LoomPrintOptions { RefPath = snapshot.PathOf, Width = width });

    // the home the group shares, world space when that home is one of its own nodes, the world root or squashed flat
    // a nodes own slot moves when the node does and every other layout line would move with it -xlinka
    private static Slot? FrameOf(ScriptNodeGroup group)
    {
        var home = group.Slot;
        if (home == null || home.IsDestroyed || home.IsRootSlot)
            return null;
        foreach (var node in group.Members)
        {
            if (ReferenceEquals(node.Slot, home))
                return null;
        }
        var scale = home.GlobalScale;
        if (MathF.Abs(scale.x) < 1e-5f || MathF.Abs(scale.y) < 1e-5f || MathF.Abs(scale.z) < 1e-5f)
            return null;
        return home;
    }

    // walked up parent by parent rather than through world space, going via the world picks up float noise from
    // wherever the object stands and every layout line twitches when someone carries it -xlinka
    private static void InFrame(Slot slot, Slot? frame, out float3 position, out floatQ rotation)
    {
        if (frame == null)
        {
            position = slot.GlobalPosition;
            rotation = slot.GlobalRotation;
            return;
        }
        position = slot.LocalPosition.Value;
        rotation = slot.LocalRotation.Value;
        for (var at = slot.Parent; !ReferenceEquals(at, frame); at = at.Parent)
        {
            // the frame isnt above it, a card in someones hand
            if (at == null || at.IsRootSlot)
            {
                position = frame.GlobalPointToLocal(slot.GlobalPosition);
                rotation = frame.GlobalRotationToLocal(slot.GlobalRotation);
                return;
            }
            position = at.LocalPointToParent(position);
            rotation = at.LocalRotation.Value * rotation;
        }
    }

    // the quiet form, a check that finds a no shouldnt log every field it asked about
    private static bool MayWrite(SyncElement member) => member.AllowsConfigWrite && !member.IsBlockedByDrive && member.IsWriteAllowedQuietly();

    // a hint on the ref line only, apply binds by name then by index
    private static string? PathOf(IWorldElement? element, Slot? frame)
    {
        string? field = null;
        for (int depth = 0; element is SyncElement member && depth < 8; depth++)
        {
            if (field == null && ((ISyncMember)member).Name is { Length: > 0 } name)
                field = name;
            element = member.Parent;
        }
        string? path = element switch
        {
            Slot slot => SlotPath(slot, frame),
            Component component => SlotPath(component.Slot, frame) + "." + component.GetType().Name,
            User user => user.UserName.Value,
            _ => null,
        };
        if (path != null && field != null)
            path += "." + field;
        return path;
    }

    private static string SlotPath(Slot? slot, Slot? frame)
    {
        var names = new List<string>();
        for (var at = slot; at != null && !at.IsRootSlot && !ReferenceEquals(at, frame) && names.Count <= MaxPathDepth; at = at.Parent)
            names.Add(string.IsNullOrEmpty(at.Name.Value) ? "?" : at.Name.Value);
        if (names.Count == 0)
            return slot?.Name.Value ?? string.Empty;
        names.Reverse();
        if (names.Count > MaxPathDepth)
            names[0] = "...";
        return string.Join("/", names);
    }

    // what applying would do, without touching anything. any thread, the snapshot is plain data
    public static ScriptGraphTextPreview Preview(ScriptGraphTextSnapshot snapshot, string text)
    {
        var parsed = LoomText.Parse(text ?? string.Empty, Registry);
        if (!parsed.Success)
            return new ScriptGraphTextPreview(parsed, null, Errors(parsed.Diagnostics), Array.Empty<string>());
        var plan = Plan.Make(snapshot, parsed);
        return new ScriptGraphTextPreview(parsed, plan.Counts(), parsed.Diagnostics, plan.Notes);
    }

    // the checks a group runs, on the parsed graph. any thread
    public static Task<GraphCheck> CheckAsync(ScriptGraph graph) => GraphLanguage.Script.CheckAsync(graph);

    private static List<LoomDiagnostic> Errors(IReadOnlyList<LoomDiagnostic> all)
    {
        var errors = new List<LoomDiagnostic>();
        foreach (var diagnostic in all)
        {
            if (diagnostic.IsError)
                errors.Add(diagnostic);
        }
        return errors;
    }

    // one undo step. refused anywhere = nothing written
    public static ScriptGraphTextResult Apply(ScriptNodeGroup? group, string text)
    {
        var world = group?.World;
        if (group == null || group.IsDestroyed || world == null || group.Members.Count == 0)
            return new ScriptGraphTextResult { Outcome = ScriptGraphTextOutcome.Gone };
        var parsed = LoomText.Parse(text ?? string.Empty, Registry);
        if (!parsed.Success)
            return new ScriptGraphTextResult { Outcome = ScriptGraphTextOutcome.Problems, Diagnostics = Errors(parsed.Diagnostics) };
        var snapshot = Snapshot(group)!;
        var plan = Plan.Make(snapshot, parsed);
        var counts = plan.Counts();
        if (plan.IsEmpty)
            return new ScriptGraphTextResult { Outcome = ScriptGraphTextOutcome.Unchanged, Diagnostics = parsed.Diagnostics, Notes = plan.Notes };
        var run = new Run(world, snapshot, plan, parsed.Graph!);
        if (run.Refusal() is { } refused)
            return refused;
        return run.Go() ?? new ScriptGraphTextResult
        {
            Outcome = ScriptGraphTextOutcome.Applied,
            Diagnostics = parsed.Diagnostics,
            Notes = plan.Notes,
            Added = counts.Added,
            Changed = counts.Changed,
            Removed = counts.Removed,
            Moved = counts.Moved,
            Nodes = run.Nodes(),
        };
    }

    internal static ScriptGraphTextResult RefusedOn(World world, Slot? on, LocaleText fallback)
    {
        if (SessionEditConsent.PersonOf(on, world.LocalUser) is { } person && !SessionEditConsent.Allows(person, world.LocalUser))
        {
            return new ScriptGraphTextResult
            {
                Outcome = ScriptGraphTextOutcome.Refused,
                Refusal = EditConsentLocale.ReadOnlyTip(SessionPermissionsPanel.DisplayName(person)).Resolve(),
                AskFirst = person,
            };
        }
        return new ScriptGraphTextResult { Outcome = ScriptGraphTextOutcome.Refused, Refusal = fallback.Resolve() };
    }

    private static bool SameBits(in float3 a, in float3 b)
        => BitConverter.SingleToInt32Bits(a.x) == BitConverter.SingleToInt32Bits(b.x)
           && BitConverter.SingleToInt32Bits(a.y) == BitConverter.SingleToInt32Bits(b.y)
           && BitConverter.SingleToInt32Bits(a.z) == BitConverter.SingleToInt32Bits(b.z);

    // a turn this close to none prints as none and reads back as identity
    private static bool Square(in floatQ rotation) => MathF.Abs(floatQ.Dot(rotation, floatQ.Identity)) > 1f - 1e-6f;

    private static bool SameTurn(in floatQ a, in floatQ b)
    {
        if (Square(a) || Square(b))
            return Square(a) && Square(b);
        return BitConverter.SingleToInt32Bits(a.x) == BitConverter.SingleToInt32Bits(b.x)
               && BitConverter.SingleToInt32Bits(a.y) == BitConverter.SingleToInt32Bits(b.y)
               && BitConverter.SingleToInt32Bits(a.z) == BitConverter.SingleToInt32Bits(b.z)
               && BitConverter.SingleToInt32Bits(a.w) == BitConverter.SingleToInt32Bits(b.w);
    }

    private readonly record struct End(string Node, string Port);

    private sealed class Edit
    {
        public readonly string Id;
        public readonly GraphNode Target;
        public bool Header;
        public bool Moves;
        public string? Note;
        // null clears the port
        public readonly Dictionary<string, GraphValue?> Values = new(StringComparer.Ordinal);
        public readonly Dictionary<string, End?> Inputs = new(StringComparer.Ordinal);
        public readonly Dictionary<string, End?> Exits = new(StringComparer.Ordinal);

        public Edit(string id, GraphNode target)
        {
            Id = id;
            Target = target;
        }

        public bool Changes => Header || Note != null || Values.Count > 0 || Inputs.Count > 0 || Exits.Count > 0;
    }

    // graph against graph only, no datamodel reads, so the preview can run it on a worker
    private sealed class Plan
    {
        public readonly List<Edit> Edits = new();
        public readonly List<GraphNode> Added = new();
        public readonly HashSet<string> Unplaced = new(StringComparer.Ordinal);
        public readonly List<string> Removed = new();
        public readonly List<string> Notes = new();
        public IWorldElement?[] Bound = Array.Empty<IWorldElement?>();
        // id -> the packed comments a made node starts with
        public readonly Dictionary<string, string> Packed = new(StringComparer.Ordinal);

        public bool IsEmpty => Edits.Count == 0 && Added.Count == 0 && Removed.Count == 0;

        public ScriptGraphTextCounts Counts()
        {
            int changed = 0, moved = 0;
            foreach (var edit in Edits)
            {
                if (edit.Changes)
                    changed++;
                else if (edit.Moves)
                    moved++;
            }
            return new ScriptGraphTextCounts(Added.Count, changed, Removed.Count, moved);
        }

        public static Plan Make(ScriptGraphTextSnapshot snapshot, LoomParseResult parsed)
        {
            var plan = new Plan();
            var live = snapshot.Graph;
            var target = parsed.Graph!;
            plan.Bound = Bind(snapshot, target, plan.Notes);

            var liveById = new Dictionary<string, GraphNode>(StringComparer.Ordinal);
            foreach (var node in live.Nodes)
                liveById[node.Id] = node;
            var liveInputs = Ends(live.Data, toward: true);
            var liveExits = Ends(live.Flow, toward: false);
            var inputs = Ends(target.Data, toward: true);
            var exits = Ends(target.Flow, toward: false);
            foreach (var line in parsed.Unplaced)
                plan.Unplaced.Add(line.Id);

            var packed = Packs(snapshot, target);
            var kept = new HashSet<string>(StringComparer.Ordinal);
            foreach (var wanted in target.Nodes)
            {
                if (!liveById.TryGetValue(wanted.Id, out var was) || !snapshot.Build.Nodes.ContainsKey(wanted.Id))
                {
                    plan.Added.Add(wanted);
                    if (packed.TryGetValue(wanted.Id, out var made) && made.Length > 0)
                        plan.Packed[wanted.Id] = made;
                    continue;
                }
                kept.Add(wanted.Id);
                var edit = new Edit(wanted.Id, wanted)
                {
                    Header = was.Type != wanted.Type || was.Version != wanted.Version
                             || (was.Signature ?? string.Empty) != (wanted.Signature ?? string.Empty),
                    Moves = !plan.Unplaced.Contains(wanted.Id)
                            && (!SameBits(was.Position, wanted.Position) || !SameTurn(was.Rotation, wanted.Rotation)),
                };
                foreach (var (port, value) in was.Values)
                {
                    if (!wanted.Values.TryGetValue(port, out var now))
                        edit.Values[port] = null;
                    else if (!SameValue(value, now, snapshot.Build.Bindings, plan.Bound))
                        edit.Values[port] = now;
                }
                foreach (var (port, value) in wanted.Values)
                {
                    if (!was.Values.ContainsKey(port))
                        edit.Values[port] = value;
                }
                if (packed.TryGetValue(wanted.Id, out var note) && note != snapshot.KeptOf(wanted.Id))
                    edit.Note = note;
                Compare(liveInputs, inputs, wanted.Id, edit.Inputs);
                Compare(liveExits, exits, wanted.Id, edit.Exits);
                if (edit.Changes || edit.Moves)
                    plan.Edits.Add(edit);
            }
            foreach (var node in live.Nodes)
            {
                if (!kept.Contains(node.Id) && snapshot.Build.Nodes.ContainsKey(node.Id))
                    plan.Removed.Add(node.Id);
            }
            return plan;
        }

        // what each node of the text keeps: its comments, the file's own on the first node, and the name the text
        // gives it when a print wouldnt give it that name by itself. a node the text doesnt name keeps the name it had
        // so a name only goes when the text calls the node something else -xlinka
        private static Dictionary<string, string> Packs(ScriptGraphTextSnapshot snapshot, ScriptGraph target)
        {
            var packs = new Dictionary<string, string>(StringComparer.Ordinal);
            Dictionary<string, string>? auto = null;
            foreach (var node in target.Nodes)
            {
                var was = LoomNotes.Unpack(snapshot.KeptOf(node.Id));
                string? name = was.Name;
                if (node.Name != null && node.Name != was.Name)
                {
                    auto ??= AutoNames(snapshot, target);
                    name = auto.TryGetValue(node.Id, out var plain) && plain == node.Name ? null : node.Name;
                }
                bool holder = ReferenceEquals(node, target.Nodes[0]);
                var kept = new LoomNotes.Kept(LoomNotes.Clean(node.Note), LoomNotes.CleanEnd(node.EndNote),
                    holder ? LoomNotes.Clean(target.Header) : null, holder ? LoomNotes.Clean(target.Footer) : null, name);
                packs[node.Id] = LoomNotes.Pack(kept);
            }
            return packs;
        }

        // the names a print of the text would make up with no names kept
        private static Dictionary<string, string> AutoNames(ScriptGraphTextSnapshot snapshot, ScriptGraph target)
        {
            var names = new Dictionary<string, string?>(StringComparer.Ordinal);
            foreach (var node in target.Nodes)
            {
                names[node.Id] = node.Name;
                node.Name = null;
            }
            try
            {
                return LoomText.Names(target, Registry, new LoomPrintOptions { RefPath = snapshot.PathOf });
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or InsufficientExecutionStackException)
            {
                return new Dictionary<string, string>(StringComparer.Ordinal);
            }
            finally
            {
                foreach (var node in target.Nodes)
                    node.Name = names[node.Id];
            }
        }

        // by name first so a deleted ref line shifts nothing, then by place so a renamed one keeps its object
        private static IWorldElement?[] Bind(ScriptGraphTextSnapshot snapshot, ScriptGraph target, List<string> notes)
        {
            var live = snapshot.Graph.Bindings;
            var bound = new IWorldElement?[target.Bindings.Count];
            var claimed = new bool[live.Count];
            var pending = new List<int>();
            for (int j = 0; j < bound.Length; j++)
            {
                var wanted = target.Bindings[j];
                int found = -1;
                for (int k = 0; k < live.Count && found < 0; k++)
                {
                    if (!claimed[k] && live[k].Name == wanted.Name && live[k].Type == wanted.Type)
                        found = k;
                }
                if (found < 0)
                {
                    pending.Add(j);
                    continue;
                }
                claimed[found] = true;
                bound[j] = snapshot.Build.Bindings[found];
            }
            foreach (int j in pending)
            {
                if (j < live.Count && !claimed[j] && live[j].Type == target.Bindings[j].Type)
                {
                    claimed[j] = true;
                    bound[j] = snapshot.Build.Bindings[j];
                }
                else
                    notes.Add(Unbound.WithArgs(target.Bindings[j].Name).Resolve());
            }
            return bound;
        }

        private static bool SameValue(GraphValue was, GraphValue now, IReadOnlyList<IWorldElement> liveBindings, IWorldElement?[] bound)
        {
            if (was.Kind == GraphValueKind.Binding || now.Kind == GraphValueKind.Binding)
            {
                return was.Kind == now.Kind && was.Binding < liveBindings.Count && now.Binding < bound.Length
                       && bound[now.Binding] is { } element && ReferenceEquals(liveBindings[was.Binding], element);
            }
            return was.ToJson() == now.ToJson();
        }

        // node -> its port -> the other end, the first wire per port like the cards keep it
        private static Dictionary<string, Dictionary<string, End>> Ends(List<GraphWire> wires, bool toward)
        {
            var ends = new Dictionary<string, Dictionary<string, End>>(StringComparer.Ordinal);
            foreach (var wire in wires)
            {
                string owner = toward ? wire.ToNode : wire.FromNode;
                string port = toward ? wire.ToPort : wire.FromPort;
                if (!ends.TryGetValue(owner, out var ports))
                    ends[owner] = ports = new Dictionary<string, End>(StringComparer.Ordinal);
                ports.TryAdd(port, toward ? new End(wire.FromNode, wire.FromPort) : new End(wire.ToNode, wire.ToPort));
            }
            return ends;
        }

        private static void Compare(Dictionary<string, Dictionary<string, End>> was, Dictionary<string, Dictionary<string, End>> now, string id,
            Dictionary<string, End?> into)
        {
            was.TryGetValue(id, out var before);
            now.TryGetValue(id, out var after);
            if (before != null)
            {
                foreach (var (port, end) in before)
                {
                    if (after == null || !after.TryGetValue(port, out var next))
                        into[port] = null;
                    else if (next != end)
                        into[port] = next;
                }
            }
            if (after != null)
            {
                foreach (var (port, end) in after)
                {
                    if (before == null || !before.ContainsKey(port))
                        into[port] = end;
                }
            }
        }
    }

    private readonly record struct Pose(Slot Parent, float3 Position, floatQ Rotation, float Scale, bool Packed);

    private readonly record struct Card(float X, float Y, float Width, float Height);

    // undo runs backwards: restore deleted nodes before restoring wires to them - xlinka
    private sealed class Run
    {
        private readonly World _world;
        private readonly ScriptGraphTextSnapshot _snapshot;
        private readonly Plan _plan;
        private readonly ScriptGraph _target;
        private readonly Dictionary<string, ScriptGraphNode> _nodes = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Pose> _poses = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Dictionary<string, End>> _inputs;
        private readonly Dictionary<string, Dictionary<string, End>> _exits;

        public Run(World world, ScriptGraphTextSnapshot snapshot, Plan plan, ScriptGraph target)
        {
            _world = world;
            _snapshot = snapshot;
            _plan = plan;
            _target = target;
            foreach (var (id, node) in snapshot.Build.Nodes)
                _nodes[id] = node;
            _inputs = EndsOf(target.Data, toward: true);
            _exits = EndsOf(target.Flow, toward: false);
        }

        private static Dictionary<string, Dictionary<string, End>> EndsOf(List<GraphWire> wires, bool toward)
        {
            var ends = new Dictionary<string, Dictionary<string, End>>(StringComparer.Ordinal);
            foreach (var wire in wires)
            {
                string owner = toward ? wire.ToNode : wire.FromNode;
                if (!ends.TryGetValue(owner, out var ports))
                    ends[owner] = ports = new Dictionary<string, End>(StringComparer.Ordinal);
                ports.TryAdd(toward ? wire.ToPort : wire.FromPort, toward ? new End(wire.FromNode, wire.FromPort) : new End(wire.ToNode, wire.ToPort));
            }
            return ends;
        }

        // every write tried first without writing, so a refusal leaves the graph exactly as it was. the same world
        // gates the node tool holds to before a card can be touched or a new one placed
        public ScriptGraphTextResult? Refusal()
        {
            var gate = _world.DataModelPermissions;
            var local = _world.LocalUser;
            if (!_world.AllowsWorldEditing || gate?.SocialLock == true || gate?.AllowsDomain(local, DataModelPermissionDomain.ToolUse) == false
                || (_plan.Added.Count > 0 && gate?.AllowsDomain(local, DataModelPermissionDomain.Spawn) == false))
                return new ScriptGraphTextResult { Outcome = ScriptGraphTextOutcome.Refused, Refusal = NoBuilding.Resolve() };
            foreach (var edit in _plan.Edits)
            {
                var node = _nodes[edit.Id];
                if (node.IsDestroyed)
                    return new ScriptGraphTextResult { Outcome = ScriptGraphTextOutcome.Gone };
                if (edit.Changes && !WriteEdit(node, edit, check: true))
                    return RefusedOn(_world, node.Slot, MayNotChange);
                if (edit.Moves && Movable(node) && (!MayWrite(node.Slot.LocalPosition)
                                                     || !MayWrite(node.Slot.LocalRotation)))
                    return RefusedOn(_world, node.Slot, MayNotChange);
            }
            foreach (var id in _plan.Removed)
            {
                if (!_nodes[id].Slot.MayDestroy())
                    return RefusedOn(_world, _nodes[id].Slot, MayNotRemove);
            }
            PlaceAdded();
            foreach (var graphNode in _plan.Added)
            {
                var parent = _poses[graphNode.Id].Parent;
                if (_world.DataModelPermissions?.AllowsPlacingUnder(null, parent) == false)
                    return RefusedOn(_world, parent, MayNotAdd);
            }
            return null;
        }

        // a held card stays where the hand has it
        private static bool Movable(ScriptGraphNode node) => node.Slot.GetComponent<Grabbable>() is not { IsGrabbed: true };

        public ScriptGraphTextResult? Go()
        {
            PlaceAdded();
            var records = new List<IUndoBatch>();
            var made = new List<Slot>();
            bool committed = false;
            try
            {
                foreach (var graphNode in _plan.Added)
                    made.Add(Make(graphNode).Slot);
                foreach (var graphNode in _plan.Added)
                    WriteAll(_nodes[graphNode.Id], graphNode);
                if (made.Count > 0 && SlotExistenceUndoBatch.Created(_world, made, ApplyStep) is { } created)
                    records.Add(created);

                foreach (var edit in _plan.Edits)
                {
                    var node = _nodes[edit.Id];
                    if (edit.Changes)
                    {
                        var before = ScriptNodeContentUndo.Capture(node);
                        WriteEdit(node, edit, check: false);
                        records.Add(new ScriptNodeContentUndo(node, before, ScriptNodeContentUndo.Capture(node), ApplyStep));
                    }
                    if (edit.Moves && Movable(node) && SlotTransformUndoBatch.Begin(node.Slot, ApplyStep) is { } move)
                    {
                        PutInFrame(node.Slot, edit.Target.Position, edit.Target.Rotation);
                        if (move.Commit() is { } moved)
                            records.Add(moved);
                    }
                }

                if (_plan.Removed.Count > 0)
                {
                    var going = new List<Slot>();
                    foreach (var id in _plan.Removed)
                        going.Add(_nodes[id].Slot);
                    if (ScriptGraphEditing.FindUndo(_world) != null)
                    {
                        if (SlotExistenceUndoBatch.Destroy(_world, going, ApplyStep) is { } removed)
                            records.Add(removed);
                    }
                    else
                    {
                        foreach (var slot in going)
                            slot.Destroy();
                    }
                }
                committed = true;
            }
            catch (UnauthorizedAccessException)
            {
                return RefusedOn(_world, made.Count > 0 ? made[0] : null, MayNotChange);
            }
            finally
            {
                if (!committed)
                {
                    for (int i = records.Count - 1; i >= 0; i--)
                    {
                        if (records[i] is not SlotExistenceUndoBatch)
                            records[i].Undo();
                    }
                    foreach (var slot in made)
                    {
                        if (!slot.IsDestroyed)
                            slot.Destroy();
                    }
                }
            }
            if (ScriptGraphEditing.FindUndo(_world) is { } undo && CompositeUndoBatch.Combine(ApplyStep, records) is { } step)
                undo.Record(step);
            return null;
        }

        public List<ScriptGraphNode> Nodes()
        {
            var nodes = new List<ScriptGraphNode>(_target.Nodes.Count);
            foreach (var node in _target.Nodes)
            {
                if (_nodes.TryGetValue(node.Id, out var live) && !live.IsDestroyed)
                    nodes.Add(live);
            }
            return nodes;
        }

        // straight into the local fields when the frame is the parent so the text reads back to the bit
        private void PutInFrame(Slot slot, in float3 position, in floatQ rotation)
        {
            if (_snapshot.Frame is { } frame && ReferenceEquals(slot.Parent, frame))
            {
                slot.LocalPosition.Value = position;
                slot.LocalRotation.Value = rotation;
                return;
            }
            slot.GlobalPosition = ToWorld(position);
            slot.GlobalRotation = ToWorld(rotation);
        }

        private float3 ToWorld(in float3 point) => _snapshot.Frame is { } frame ? frame.LocalPointToGlobal(point) : point;

        private floatQ ToWorld(in floatQ rotation)
            => (_snapshot.Frame is { } frame ? frame.LocalRotationToGlobal(rotation) : rotation).Normalized;

        private ScriptGraphNode Make(GraphNode graphNode)
        {
            var pose = _poses[graphNode.Id];
            var slot = pose.Parent.AddSlot(graphNode.Type);
            slot.GlobalPosition = pose.Position;
            slot.GlobalRotation = pose.Rotation;
            slot.GlobalScale = float3.One * pose.Scale;
            if (!_plan.Unplaced.Contains(graphNode.Id))
                PutInFrame(slot, graphNode.Position, graphNode.Rotation);
            var node = slot.AttachComponent<ScriptGraphNode>();
            node.Packed.Value = pose.Packed;
            node.NodeId.Value = graphNode.Id;
            node.NodeType.Value = graphNode.Type;
            node.Signature.Value = graphNode.Signature ?? string.Empty;
            node.Version.Value = graphNode.Version;
            slot.Name.Value = node.Title;
            ScriptGraphEditing.FitNodeBody(node);
            _nodes[graphNode.Id] = node;
            return node;
        }

        // a made node gets every value and wire the text gives it
        private void WriteAll(ScriptGraphNode node, GraphNode graphNode)
        {
            var edit = new Edit(graphNode.Id, graphNode);
            if (_plan.Packed.TryGetValue(graphNode.Id, out var packed))
                edit.Note = packed;
            foreach (var (port, value) in graphNode.Values)
                edit.Values[port] = value;
            if (_inputs.TryGetValue(graphNode.Id, out var inputs))
            {
                foreach (var (port, end) in inputs)
                    edit.Inputs[port] = end;
            }
            if (_exits.TryGetValue(graphNode.Id, out var exits))
            {
                foreach (var (port, end) in exits)
                    edit.Exits[port] = end;
            }
            WriteEdit(node, edit, check: false);
        }

        // check = only ask whether each write that would happen is allowed
        private bool WriteEdit(ScriptGraphNode node, Edit edit, bool check)
        {
            var want = edit.Target;
            string signature = want.Signature ?? string.Empty;
            if (edit.Header)
            {
                if (!Put(node.NodeType, want.Type, check) || !Put(node.Signature, signature, check) || !Put(node.Version, want.Version, check))
                    return false;
            }
            if (!WriteValues(node, edit, check) || !WriteWires(node.Inputs, edit.Inputs, check) || !WriteWires(node.Exits, edit.Exits, check))
                return false;
            if (edit.Note != null && !Put(node.Note, edit.Note, check))
                return false;
            if (!check && edit.Header)
            {
                if (node.Slot.Name.Value != node.Title)
                    node.Slot.Name.Value = node.Title;
                ScriptGraphEditing.FitNodeBody(node);
            }
            return true;
        }

        private static bool Put<T>(Sync<T> field, T value, bool check)
        {
            if (EqualityComparer<T>.Default.Equals(field.Value, value))
                return true;
            if (check)
                return MayWrite(field);
            field.Value = value;
            return true;
        }

        private static bool PutRef<T>(SyncRef<T> field, T? target, bool check) where T : class, IWorldElement
        {
            var id = target?.ReferenceID ?? RefID.Null;
            if (field.Value == id)
                return true;
            if (check)
                return MayWrite(field);
            field.Target = target!;
            return true;
        }

        // first entry per port holds it, any later one with the same port is blanked like a clear does, new ports are
        // appended. entries are never removed, a Builder may edit another persons node but not shrink its lists
        private bool WriteValues(ScriptGraphNode node, Edit edit, bool check)
        {
            if (edit.Values.Count == 0)
                return true;
            string? pointer = PointerPort(edit.Target);
            var done = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in node.Values)
            {
                string port = entry.Port.Value ?? string.Empty;
                if (!edit.Values.TryGetValue(port, out var value))
                    continue;
                bool holds = value != null && done.Add(port);
                Resolve(node, port, holds ? value : null, pointer, out string json, out IWorldElement? reference);
                if (!Put(entry.Json, json, check) || !PutRef(entry.Reference, reference, check))
                    return false;
            }
            foreach (var (port, value) in edit.Values)
            {
                if (value == null || done.Contains(port))
                    continue;
                if (check)
                {
                    if (!MayWrite(node.Values))
                        return false;
                    continue;
                }
                Resolve(node, port, value, pointer, out string json, out IWorldElement? reference);
                if (json.Length == 0 && reference == null)
                    continue;
                var entry = node.Values.Add();
                entry.Port.Value = port;
                entry.Json.Value = json;
                if (reference != null)
                    entry.Reference.Target = reference;
            }
            return true;
        }

        // the same reading of a stored value as unpacking a graph does
        private void Resolve(ScriptGraphNode node, string port, GraphValue? value, string? pointer, out string json, out IWorldElement? reference)
        {
            json = string.Empty;
            reference = null;
            if (value == null)
                return;
            if (value.Kind == GraphValueKind.Binding)
            {
                if (value.Binding < _plan.Bound.Length && _plan.Bound[value.Binding] is { IsDestroyed: false } bound)
                    reference = bound;
                else if (ScriptGraphValue.TellsLost(node, port))
                    json = GraphValue.Null.ToJson();
                return;
            }
            if (port == pointer && value.Kind == GraphValueKind.String && value.String is { } id && _nodes.TryGetValue(id, out var named))
            {
                reference = named;
                return;
            }
            json = value.ToJson();
        }

        private static string? PointerPort(GraphNode node)
        {
            if (!Registry.TryGetDefinition(node.Type, out var definition))
                return null;
            return definition.Kind == NodeKind.WriteVariable ? "var" : FunctionSignature.FollowsFunction(definition.Kind) ? "fn" : null;
        }

        private bool WriteWires(SyncList<ScriptGraphWire> list, Dictionary<string, End?> changes, bool check)
        {
            if (changes.Count == 0)
                return true;
            var done = new HashSet<string>(StringComparer.Ordinal);
            foreach (var wire in list)
            {
                string port = wire.Port.Value ?? string.Empty;
                if (!changes.TryGetValue(port, out var end))
                    continue;
                bool holds = end != null && done.Add(port);
                ScriptGraphNode? other = holds && _nodes.TryGetValue(end!.Value.Node, out var found) ? found : null;
                string otherPort = other != null ? end!.Value.Port : string.Empty;
                if (!PutRef(wire.Node, other, check) || !Put(wire.NodePort, otherPort, check))
                    return false;
            }
            foreach (var (port, end) in changes)
            {
                if (end == null || done.Contains(port))
                    continue;
                if (check)
                {
                    if (!MayWrite(list))
                        return false;
                    continue;
                }
                if (!_nodes.TryGetValue(end.Value.Node, out var other))
                    continue;
                var wire = list.Add();
                wire.Port.Value = port;
                wire.Node.Target = other;
                wire.NodePort.Value = end.Value.Port;
            }
            return true;
        }

        // place new nodes in the first node's card plane - xlinka
        private void PlaceAdded()
        {
            if (_poses.Count > 0 || _plan.Added.Count == 0)
                return;
            // nodes the text keeps, made ones arent in the map yet
            ScriptGraphNode? first = null;
            var kept = new List<string>();
            foreach (var node in _target.Nodes)
            {
                if (_nodes.TryGetValue(node.Id, out var live) && !live.IsDestroyed)
                {
                    first ??= live;
                    kept.Add(node.Id);
                }
            }
            first ??= FirstRemoved() ?? FirstLive();
            var origin = first.Slot.GlobalPosition;
            var turn = first.Slot.GlobalRotation.Normalized;
            float scale = first.Slot.GlobalScale.x;
            if (!(MathF.Abs(scale) > 1e-5f) || !float.IsFinite(scale))
                scale = 1f;
            var inverse = turn.Inverse;
            var home = MostCommonPlace() ?? first.Place ?? _world.RootSlot;

            var cards = new Dictionary<string, Card>(StringComparer.Ordinal);
            foreach (var id in kept)
            {
                if (!_nodes.TryGetValue(id, out var live) || live.Slot is not { IsDestroyed: false } slot)
                    continue;
                var at = inverse * (slot.GlobalPosition - origin) / scale;
                var layout = ScriptCardLayout.For(live, 0);
                cards[id] = new Card(at.x, at.y, layout.Width * ScriptEditorStyle.CardScale, layout.Height * ScriptEditorStyle.CardScale);
            }

            var waiting = new List<GraphNode>();
            foreach (var graphNode in _plan.Added)
            {
                if (_plan.Unplaced.Contains(graphNode.Id))
                {
                    waiting.Add(graphNode);
                    continue;
                }
                var position = ToWorld(graphNode.Position);
                var near = Nearest(position) ?? first;
                _poses[graphNode.Id] = new Pose(near.Place ?? home, position, ToWorld(graphNode.Rotation),
                    near.Slot.GlobalScale.x, near.Packed.Value);
                var at = inverse * (position - origin) / scale;
                var size = SizeOf(graphNode);
                cards[graphNode.Id] = new Card(at.x, at.y, size.x, size.y);
            }

            bool progress = true;
            while (waiting.Count > 0 && progress)
            {
                progress = false;
                for (int i = 0; i < waiting.Count; i++)
                {
                    var graphNode = waiting[i];
                    if (AnchorOf(graphNode.Id, cards, out var anchorId, out bool upstream) is not { } anchor)
                        continue;
                    var size = SizeOf(graphNode);
                    float x = upstream ? anchor.X - GapX - size.x : anchor.X + anchor.Width + GapX;
                    float y = Free(cards, x, anchor.Y, size);
                    cards[graphNode.Id] = new Card(x, y, size.x, size.y);
                    var source = _nodes.TryGetValue(anchorId, out var live) && !live.IsDestroyed ? live : first;
                    var parent = _poses.TryGetValue(anchorId, out var anchorPose) ? anchorPose.Parent : source.Place ?? home;
                    bool packed = _poses.TryGetValue(anchorId, out var packedPose) ? packedPose.Packed : source.Packed.Value;
                    _poses[graphNode.Id] = new Pose(parent, origin + turn * (new float3(x, y, 0f) * scale), turn, scale, packed);
                    waiting.RemoveAt(i--);
                    progress = true;
                }
            }

            float left = float.MaxValue, bottom = float.MaxValue;
            foreach (var card in cards.Values)
            {
                left = MathF.Min(left, card.X);
                bottom = MathF.Min(bottom, card.Y - card.Height);
            }
            if (left == float.MaxValue)
                left = bottom = 0f;
            float cursor = left;
            foreach (var graphNode in waiting)
            {
                var size = SizeOf(graphNode);
                float y = bottom - GapY * 2f;
                cards[graphNode.Id] = new Card(cursor, y, size.x, size.y);
                _poses[graphNode.Id] = new Pose(home, origin + turn * (new float3(cursor, y, 0f) * scale), turn, scale, first.Packed.Value);
                cursor += size.x + GapX;
            }
        }

        private bool Survives(string id) => !_plan.Removed.Contains(id);

        private ScriptGraphNode? FirstRemoved()
        {
            foreach (var id in _plan.Removed)
            {
                if (_nodes.TryGetValue(id, out var node) && !node.IsDestroyed)
                    return node;
            }
            return null;
        }

        private ScriptGraphNode FirstLive()
        {
            foreach (var node in _snapshot.Group.Members)
            {
                if (!node.IsDestroyed)
                    return node;
            }
            return _snapshot.Group.Members[0];
        }

        // where most of the surviving cards sit, the object the graph lives on
        private Slot? MostCommonPlace()
        {
            var counts = new Dictionary<Slot, int>();
            Slot? most = null;
            int best = 0;
            foreach (var (id, node) in _snapshot.Build.Nodes)
            {
                if (!Survives(id) || node.Place is not { IsDestroyed: false } place)
                    continue;
                int count = counts.GetValueOrDefault(place) + 1;
                counts[place] = count;
                if (count > best || (count == best && most != null && most.IsRootSlot && !place.IsRootSlot))
                {
                    best = count;
                    most = place;
                }
            }
            return most;
        }

        private ScriptGraphNode? Nearest(float3 point)
        {
            ScriptGraphNode? nearest = null;
            float distance = float.MaxValue;
            foreach (var (id, node) in _snapshot.Build.Nodes)
            {
                if (!Survives(id) || node.Slot is not { IsDestroyed: false } slot)
                    continue;
                float d = float3.DistanceSquared(slot.GlobalPosition, point);
                if (d < distance)
                {
                    distance = d;
                    nearest = node;
                }
            }
            return nearest;
        }

        // a placed card this node is wired to, upstream = this one feeds it or runs before it
        private Card? AnchorOf(string id, Dictionary<string, Card> cards, out string anchorId, out bool upstream)
        {
            foreach (var wire in _target.Data)
            {
                if (wire.FromNode == id && wire.ToNode != id && cards.TryGetValue(wire.ToNode, out var fed))
                {
                    anchorId = wire.ToNode;
                    upstream = true;
                    return fed;
                }
                if (wire.ToNode == id && wire.FromNode != id && cards.TryGetValue(wire.FromNode, out var feeds))
                {
                    anchorId = wire.FromNode;
                    upstream = false;
                    return feeds;
                }
            }
            foreach (var wire in _target.Flow)
            {
                if (wire.FromNode == id && wire.ToNode != id && cards.TryGetValue(wire.ToNode, out var next))
                {
                    anchorId = wire.ToNode;
                    upstream = true;
                    return next;
                }
                if (wire.ToNode == id && wire.FromNode != id && cards.TryGetValue(wire.FromNode, out var before))
                {
                    anchorId = wire.FromNode;
                    upstream = false;
                    return before;
                }
            }
            anchorId = string.Empty;
            upstream = false;
            return null;
        }

        // first top at or below y where the card overlaps nothing, cards hang down from their top
        private static float Free(Dictionary<string, Card> cards, float x, float y, float2 size)
        {
            for (int step = 0; step < 64; step++)
            {
                bool clear = true;
                foreach (var card in cards.Values)
                {
                    if (x < card.X + card.Width && x + size.x > card.X && y > card.Y - card.Height && y - size.y < card.Y)
                    {
                        clear = false;
                        y = card.Y - card.Height - GapY;
                        break;
                    }
                }
                if (clear)
                    return y;
            }
            return y;
        }

        private static float2 SizeOf(GraphNode node)
        {
            NodeOverload? overload = null;
            if (Registry.TryGetDefinition(node.Type, out var definition) && definition.Version == node.Version)
                Registry.TryResolveSaved(definition, node.Type, string.IsNullOrEmpty(node.Signature) ? null : node.Signature, out overload, out _);
            var layout = ScriptCardLayout.For(overload, false, 0);
            return new float2(layout.Width * ScriptEditorStyle.CardScale, layout.Height * ScriptEditorStyle.CardScale);
        }
    }
}

public readonly record struct ScriptGraphTextCounts(int Added, int Changed, int Removed, int Moved)
{
    public bool Any => Added + Changed + Removed + Moved > 0;
}

// what the text panel works from, read once on the main thread so a worker can print and diff it
public sealed class ScriptGraphTextSnapshot
{
    private readonly string?[] _paths;
    private readonly Dictionary<string, string> _kept;

    public ScriptNodeGroup Group { get; }
    public ScriptGraphBuild Build { get; }
    public ScriptGraph Graph => Build.Graph;

    // the space layout positions are in, null for world space
    public Slot? Frame { get; }

    internal ScriptGraphTextSnapshot(ScriptNodeGroup group, ScriptGraphBuild build, Slot? frame, string?[] paths, Dictionary<string, string> kept)
    {
        Group = group;
        Build = build;
        Frame = frame;
        _paths = paths;
        _kept = kept;
    }

    public string? PathOf(int binding) => binding >= 0 && binding < _paths.Length ? _paths[binding] : null;

    public string KeptOf(string id) => _kept.TryGetValue(id, out var kept) ? kept : string.Empty;
}

public sealed class ScriptGraphTextPreview
{
    public LoomParseResult Parsed { get; }

    // null when the text doesnt read
    public ScriptGraphTextCounts? Counts { get; }
    public IReadOnlyList<LoomDiagnostic> Diagnostics { get; }

    // refs with nothing behind them and the like, applying goes ahead
    public IReadOnlyList<string> Notes { get; }

    internal ScriptGraphTextPreview(LoomParseResult parsed, ScriptGraphTextCounts? counts, IReadOnlyList<LoomDiagnostic> diagnostics,
        IReadOnlyList<string> notes)
    {
        Parsed = parsed;
        Counts = counts;
        Diagnostics = diagnostics;
        Notes = notes;
    }
}
