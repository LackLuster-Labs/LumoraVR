// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Localization;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;
using Lumora.Core.Scripting;
using Lumora.Script;
using Lumora.Warden;

namespace Lumora.Core.Components.Scripting;

// Clearing blanks entries because Builders cannot remove another user entries. NodeId survives pack/unpack to preserve stored state.
[ComponentCategory("Hidden")]
public sealed class ScriptGraphNode : Component, IInspectorNamed, ILiveInspectorBody, IInspectorActionHandler
{
    [HideInInspector]
    public readonly Sync<string> NodeId = new();
    [HideInInspector]
    public readonly Sync<string> NodeType = new();
    [HideInInspector]
    public readonly Sync<string> Signature = new();
    [HideInInspector]
    public readonly Sync<int> Version = new();
    [HideInInspector]
    public readonly SyncList<ScriptGraphValue> Values = new();
    [HideInInspector]
    public readonly SyncList<ScriptGraphWire> Inputs = new();
    [HideInInspector]
    public readonly SyncList<ScriptGraphWire> Exits = new();

    // packed = node keeps running with no card and nothing to grab
    [HideInInspector]
    public readonly Sync<bool> Packed = new();

    // the text form's comments and the name it gave this node, see LoomNotes. never part of the graph that runs
    [HideInInspector]
    public readonly Sync<string> Note = new();

    public Lumora.Script.LoomSharp.LoomNotes.Kept Notes => Lumora.Script.LoomSharp.LoomNotes.Unpack(Note.Value);

    public string InspectorName => Title;

    // ports as rows, each inputs feed or value and each exits target. a typed value goes the same path as the cards field
    public void BuildInspectorBody(Helio.UI.UIBuilder ui)
    {
        ScriptGraphReadout.Watch(ui, this);
        if (Group is { } group)
        {
            LocaleText status = string.IsNullOrEmpty(group.Status) ? "Loom.Node.NotStarted".AsLocale("not started") : group.Status;
            InspectorStats.AddRow(ui, "Loom.Node.Group".AsLocale("Group"),
                "Loom.Node.GroupState".AsLocale("{0, plural, one {this node, {1}} other {# nodes, {1}}}", group.Members.Count, status));
            if (group.LastRefusal is { } refused)
                InspectorStats.AddRow(ui, "Loom.Node.LastRefused".AsLocale("Last refused"), refused);
            // join checks are host only, and only for the nodes it was shown
            if (group.CanCheckJoins && NodeType.Value == nameof(OnJoinRequest))
            {
                InspectorStats.AddRow(ui, "Loom.Node.JoinChecks".AsLocale("Join checks"), group.ChecksJoins
                    ? "Loom.Node.JoinChecksOn".AsLocale("on: these hear everyone who asks to join this session")
                    : "Loom.Node.JoinChecksOff".AsLocale("off: on, these can turn people away and pick their role until the session ends"));
                InspectorUI.RelayButton(ui, this, "joins", group.ChecksJoins
                    ? "Loom.Node.StopJoinChecks".AsLocale("Stop these checking joins")
                    : "Loom.Node.StartJoinChecks".AsLocale("Let these check joins"), 0f);
            }
        }
        if (Resolve(out var error) is not { } overload)
        {
            InspectorStats.AddRow(ui, "Loom.Node.Problem".AsLocale("Problem"),
                error is { } problem ? problem : "Loom.Node.Unknown".AsLocale("this build does not know this node"));
            return;
        }
        foreach (var input in overload.Inputs)
        {
            if (input.IsFixed)
                continue;
            if (FindInput(input.Name) is { Node.Target: { IsDestroyed: false } from } wire)
                InspectorStats.AddRow(ui, input.Name, $"{from.Title}: {wire.NodePort.Value}");
            else if (input.Type.IsHandle)
                InspectorStats.AddRow(ui, input.Name, FindValue(input.Name)?.Reference.Target is { } bound
                    ? ScriptReads.Named(bound) : "Loom.Node.Nothing".AsLocale("nothing"));
            else
                ScriptNodeCard.InspectorField(ui, this, input.Name, input.Type);
        }
        foreach (var exit in overload.FlowOutputs)
            InspectorStats.AddRow(ui, exit, FindExit(exit) is { Node.Target: { IsDestroyed: false } next }
                ? "Loom.Node.Runs".AsLocale("runs {0}", next.Title) : "Loom.Node.Nothing".AsLocale("nothing"));
    }

    public void HandleInspectorAction(string argument)
    {
        switch (argument)
        {
            case "joins":
                Group?.ToggleJoinChecks();
                break;
        }
    }

    // row state minus values so a field being typed in doesnt get rebuilt under the user
    public string InspectorState()
    {
        var state = new System.Text.StringBuilder(NodeType.Value).Append('|').Append(Signature.Value).Append('|').Append(Packed.Value);
        if (_group is { } group)
            state.Append('|').Append(group.Members.Count).Append('|').Append(group.Status).Append('|').Append(group.LastRefusal).Append('|').Append(group.ChecksJoins).Append('|').Append(group.CanCheckJoins);
        foreach (var wire in Inputs)
            state.Append('|').Append(wire.Port.Value).Append('=').Append(wire.Node.Target?.Title).Append('.').Append(wire.NodePort.Value);
        foreach (var wire in Exits)
            state.Append('|').Append(wire.Port.Value).Append('>').Append(wire.Node.Target?.Title);
        foreach (var value in Values)
        {
            if (!value.Reference.Value.IsNull)
                state.Append('|').Append(value.Port.Value).Append('@').Append(value.Reference.Value.RawValue);
        }
        return state.ToString();
    }

    // what a Display or Pulse shows from this machine's run, never synced or saved
    public string Shown { get; private set; } = string.Empty;

    private string? _resolvedType;
    private string? _resolvedSignature;
    private int _resolvedVersion;
    private NodeRegistry? _resolvedRegistry;
    private NodeOverload? _overload;
    private string? _resolveError;

    public int EditVersion { get; private set; }

    // made or changed by a flow, a drive or another machine. only read on the node makers machine since thats where
    // it was seen, so never synced or saved
    internal bool TouchedByOthers { get; private set; }

    private static bool InAFlow => PermissionEngine.CurrentActor is { IsWorldContent: true };

    private void NoteChange(IChangeable member)
    {
        // putting the card away changes nothing the node does
        if (!TouchedByOthers && !ReferenceEquals(member, Packed)
            && (InAFlow || member is SyncElement { IsLoading: true } or SyncElement { IsDriven: true }))
            TouchedByOthers = true;
    }

    private Action<IChangeable>? _entryChanged;
    private Action<IChangeable>? _joinChanged;
    private ScriptNodeGroup? _group;
    private bool _justCopied;
    private Grabbable? _grabHooked;
    internal bool CardHeld => _grabHooked is { IsDestroyed: false, IsGrabbed: true };
    private Slot? _watched;
    private int _hashedVersion = -1;
    private int _hash;
    private readonly List<SyncRef<IWorldElement>> _bound = new();

    public override void OnInit()
    {
        base.OnInit();
        Version.Value = 1;
        NodeId.Value = FreshId();
    }

    // one shared handler per kind, each list hands itself in and its node is its parent. six fresh closures for every
    // node came to ~1.1 MB on an arriving avatar's 2000 nodes -xlinka
    private static readonly SyncListElementsEvent<ScriptGraphValue> ValuesAdded =
        static (list, index, count) => ((ScriptGraphNode)list.Parent!).WatchValues(index, count);
    private static readonly SyncListElementsEvent<ScriptGraphWire> WiresAdded =
        static (list, index, count) => ((ScriptGraphNode)list.Parent!).WatchWires((SyncList<ScriptGraphWire>)list, index, count);
    private static readonly SyncListElementsEvent<ScriptGraphValue> ValuesRemoved =
        static (list, _, _) => ((ScriptGraphNode)list.Parent!).JoinsChanged();
    private static readonly SyncListElementsEvent<ScriptGraphWire> WiresRemoved =
        static (list, _, _) => ((ScriptGraphNode)list.Parent!).JoinsChanged();

    public override void OnAwake()
    {
        base.OnAwake();
        TouchedByOthers = InAFlow;
        Values.ElementsAdded += ValuesAdded;
        Inputs.ElementsAdded += WiresAdded;
        Exits.ElementsAdded += WiresAdded;
        Values.ElementsRemoved += ValuesRemoved;
        Inputs.ElementsRemoved += WiresRemoved;
        Exits.ElementsRemoved += WiresRemoved;
        WatchValues(0, Values.Count);
        WatchWires(Inputs, 0, Inputs.Count);
        WatchWires(Exits, 0, Exits.Count);
        Packed.Changed += _ =>
        {
            Drawer = null;
            _group?.NodesChanged();
        };
        _watched = Slot;
        if (_watched != null)
        {
            _watched.ParentChanged += OnMoved;
            _watched.OnComponentAdded += GrabCame;
        }
        World?.Scripts.Groups.Add(this);
    }

    private void OnMoved(Slot slot)
    {
        if (World?.ScriptsIfAny?.Groups is not { } groups)
            return;
        // moving to or from the undo pen or a material's graph changes the group, anywhere else it's the same group moved
        groups.MarkDirty(this);
        groups.MarkHomes();
    }

    public override void OnDestroy()
    {
        if (_watched != null)
        {
            _watched.ParentChanged -= OnMoved;
            _watched.OnComponentAdded -= GrabCame;
        }
        _watched = null;
        World?.ScriptsIfAny?.Groups.Remove(this);
        _group = null;
        base.OnDestroy();
    }

    private Action<IChangeable> EntryChanged => _entryChanged ??= member =>
    {
        Edited();
        NoteChange(member);
    };

    // the group counts its nodes' edits, so a poll of a closed graph rewalks only what points out of it
    private void Edited()
    {
        EditVersion++;
        _group?.NoteEdit();
    }

    // true when a value here points at something in the world, whose going changes the graph without an edit
    internal bool PointsOut => _bound.Count > 0;

    private Action<IChangeable> JoinChanged => _joinChanged ??= member =>
    {
        JoinsChanged();
        NoteChange(member);
    };

    private void JoinsChanged()
    {
        Edited();
        World?.ScriptsIfAny?.Groups.MarkDirty(this);
    }

    private void WatchValues(int index, int count)
    {
        JoinsChanged();
        for (int i = index; i < index + count && i < Values.Count; i++)
        {
            var value = Values[i];
            value.Port.Changed += EntryChanged;
            value.Json.Changed += EntryChanged;
            value.Reference.Changed += JoinChanged;
        }
    }

    private void WatchWires(SyncList<ScriptGraphWire> list, int index, int count)
    {
        JoinsChanged();
        for (int i = index; i < index + count && i < list.Count; i++)
        {
            var wire = list[i];
            wire.Port.Changed += EntryChanged;
            wire.Node.Changed += JoinChanged;
            wire.NodePort.Changed += EntryChanged;
        }
    }

    protected override void OnSyncMemberChanged(IChangeable member)
    {
        Edited();
        // a comment written from anywhere changes nothing the node does
        if (!ReferenceEquals(member, Note))
            NoteChange(member);
        base.OnSyncMemberChanged(member);
    }

    // a load writes fields without change notices and brings its list entries with it
    public override void Load(DataTreeNode node, LoadControl control)
    {
        base.Load(node, control);
        ScriptLifecycle.MarkLoaded(this);
        // the loading machine counts as the maker, whatever the load looked like on the way in
        TouchedByOthers = InAFlow;
        WatchValues(0, Values.Count);
        WatchWires(Inputs, 0, Inputs.Count);
        WatchWires(Exits, 0, Exits.Count);
    }

    public override void OnStart()
    {
        base.OnStart();
        HookGrab();
    }

    // unpacking adds a new Grabbable and often its another machine that does it, so hook it when it shows up and not where
    // its made
    private static readonly Action<Slot, Component> GrabCame = static (slot, component) =>
    {
        if (component is Grabbable)
            slot.GetComponent<ScriptGraphNode>()?.HookGrab();
    };

    // a local grab stores the start position, release needs it to record the move for undo
    internal void HookGrab()
    {
        if (Slot?.GetComponent<Grabbable>() is not { } grab || ReferenceEquals(_grabHooked, grab))
            return;
        _grabHooked = grab;
        grab.OnLocalGrabbed += _ =>
        {
            ScriptGraphEditing.LetScale(grab);
            ScriptGraphEditing.PickedUp(this, grab);
        };
        grab.OnLocalReleased += _ => ScriptGraphEditing.LetGo(this, grab);
    }

    internal void Show(string text)
    {
        Shown = text;
    }

    public override void OnDuplicate()
    {
        base.OnDuplicate();
        // shader node ids name uniforms so copies get fresh ones. script nodes keep theirs so copies match and share
        // one compile
        // a copy wired to its original gets told apart by RunId
        if (ShaderSpace != null)
            NodeId.Value = FreshId();
        _justCopied = true;
    }

    internal bool TakeJustCopied()
    {
        bool copied = _justCopied;
        _justCopied = false;
        return copied;
    }

    public string FreshId() => "n" + ReferenceID.RawValue.ToString("x");

    // id in the compiled group, a stand-in when another node there has the same id
    internal string RunId { get; set; } = string.Empty;

    // logical parent, a held node sits under the hand till released but still counts as where it was
    public Slot? Place => Slot?.GetComponent<Grabbable>() is { IsGrabbed: true, LastParentRef.Target: { } was } ? was : Slot?.Parent;

    // the material graph for a shader node, null for a script node
    public ScriptGraphSpace? ShaderSpace
    {
        get
        {
            if (Slot is not { } slot)
                return null;
            if (slot.Parent?.GetComponent<ScriptGraphSpace>() is { } space)
                return space.Kind.Value == GraphKind.Shader ? space : null;
            return slot.GetComponent<Grabbable>() is { IsGrabbed: true } grab
                && grab.LastParentRef.Target?.GetComponent<ScriptGraphSpace>() is { Kind.Value: GraphKind.Shader } held
                ? held : null;
        }
    }

    // nodes wired to this one, itself included, computed per machine
    public ScriptNodeGroup? Group
    {
        get
        {
            World?.ScriptsIfAny?.Groups.Flush();
            return _group;
        }
    }

    internal ScriptNodeGroup? CurrentGroup => _group;

    internal void AssignGroup(ScriptNodeGroup? group) => _group = group;

    public NodeBoard? Board => ShaderSpace is { } space ? space.Board : Group;

    // card is out and in reach
    public bool IsShown => ShaderSpace is { } space
        ? space.IsShown
        : !Packed.Value && Slot is { IsDestroyed: false, IsActive: true };

    public GraphLanguage Language => ShaderSpace?.Language ?? GraphLanguage.Script;

    public NodeOverload? Resolve(out string? error)
    {
        string type = NodeType.Value ?? string.Empty;
        string signature = Signature.Value ?? string.Empty;
        int version = Version.Value;
        var registry = Language.Registry;
        if (type != _resolvedType || signature != _resolvedSignature || version != _resolvedVersion
            || !ReferenceEquals(registry, _resolvedRegistry))
        {
            _resolvedType = type;
            _resolvedSignature = signature;
            _resolvedVersion = version;
            _resolvedRegistry = registry;
            _overload = null;
            _resolveError = null;

            if (!registry.TryGetDefinition(type, out var definition))
                _resolveError = NodePlaceholder.Is(type)
                    ? "Loom.Node.Unconverted".AsLocale("{0} was not converted; it does nothing, and the nodes around it run without it",
                        NodePlaceholder.Original(type)).Resolve()
                    : "Loom.Node.UnknownType".AsLocale("unknown node type '{0}'", type).Resolve();
            else if (definition.Version != version)
                _resolveError = "Loom.Node.OtherVersion".AsLocale("{0} v{1}, this build has v{2}",
                    definition.Name, version, definition.Version).Resolve();
            else if (registry.TryResolveSaved(definition, type, signature.Length == 0 ? null : signature, out var overload, out var why))
                _overload = overload;
            else
                _resolveError = why;
        }
        error = _resolveError;
        return _overload;
    }

    public NodeOverload? Overload => Resolve(out _);

    // kept here and not on the card, a wire to another graph moves the node to a new view and the open drawer would
    // slam shut halfway through using it - xlinka
    internal ScriptDrawerState? Drawer { get; set; }

    // why the last type/ports typed on this machine's card were refused, shown until an edit is accepted
    // local only, not part of the node
    public string? SignatureRefusal { get; internal set; }

    // last segment of the node path, what the card shows
    public string Title
    {
        get
        {
            var path = Overload?.Definition.Path;
            if (string.IsNullOrEmpty(path))
                return NodeType.Value is { } type && NodePlaceholder.Is(type) ? NodePlaceholder.Original(type) : NodeType.Value ?? string.Empty;
            int slash = path.LastIndexOf('/');
            return slash >= 0 ? path[(slash + 1)..] : path;
        }
    }

    public string Category
    {
        get
        {
            var path = Overload?.Definition.Path;
            if (string.IsNullOrEmpty(path))
                return string.Empty;
            int slash = path.IndexOf('/');
            return slash >= 0 ? path[..slash] : path;
        }
    }

    // hash of everything a check reads off this node. rewalked only after an edit, a bound object going away isn't
    // an edit so each one's presence is checked every time
    public int ContentHash()
    {
        if (_hashedVersion != EditVersion)
        {
            _hash = HashEntries();
            _hashedVersion = EditVersion;
        }
        if (_bound.Count == 0)
            return _hash;
        var hash = new HashCode();
        hash.Add(_hash);
        foreach (var reference in _bound)
            hash.Add(reference.Target is { IsDestroyed: false });
        return hash.ToHashCode();
    }

    private int HashEntries()
    {
        _bound.Clear();
        var hash = new HashCode();
        hash.Add(NodeId.Value);
        hash.Add(NodeType.Value);
        hash.Add(Signature.Value);
        hash.Add(Version.Value);
        // so the card and the text follow a comment, the graph built from the node never carries it
        hash.Add(Note.Value);
        foreach (var value in Values)
        {
            hash.Add(value.Port.Value);
            hash.Add(value.Json.Value);
            hash.Add(value.Reference.Value.RawValue);
            if (!value.Reference.Value.IsNull)
                _bound.Add(value.Reference);
        }
        foreach (var wire in Inputs)
        {
            hash.Add(wire.Port.Value);
            hash.Add(wire.Node.Value.RawValue);
            hash.Add(wire.NodePort.Value);
        }
        foreach (var wire in Exits)
        {
            hash.Add(1);
            hash.Add(wire.Port.Value);
            hash.Add(wire.Node.Value.RawValue);
            hash.Add(wire.NodePort.Value);
        }
        return hash.ToHashCode();
    }

    public ScriptGraphValue? FindValue(string port)
    {
        foreach (var value in Values)
        {
            if (value.Port.Value == port)
                return value;
        }
        return null;
    }

    public void SetValue(string port, GraphValue value)
    {
        var entry = FindValue(port) ?? AddValue(port);
        entry.Reference.Target = null!;
        entry.Json.Value = value.ToJson();
    }

    // binds a world object to an input, or the Stored Value node a Write Value writes
    public void SetReference(string port, IWorldElement? target)
    {
        var entry = FindValue(port) ?? AddValue(port);
        entry.Json.Value = string.Empty;
        entry.Reference.Target = target!;
    }

    public void ClearValue(string port)
    {
        foreach (var value in Values)
        {
            if (value.Port.Value != port)
                continue;
            if (!string.IsNullOrEmpty(value.Json.Value))
                value.Json.Value = string.Empty;
            if (!value.Reference.Value.IsNull)
                value.Reference.Target = null!;
        }
    }

    public ScriptGraphWire? FindInput(string port) => Find(Inputs, port);

    public ScriptGraphWire? FindExit(string exit) => Find(Exits, exit);

    // replaces whatever fed the input. false with the reason when the two don't fit
    public bool ConnectInput(string input, ScriptGraphNode from, string output, out string? error)
    {
        error = CheckData(from, output, input);
        if (error != null)
            return false;
        var wire = FindInput(input) ?? AddWire(Inputs, input);
        wire.Node.Target = from;
        wire.NodePort.Value = output;
        return true;
    }

    // replaces whatever ran after that exit
    public bool ConnectExit(string exit, ScriptGraphNode to, string input, out string? error)
    {
        error = CheckFlow(exit, to, input);
        if (error != null)
            return false;
        var wire = FindExit(exit) ?? AddWire(Exits, exit);
        wire.Node.Target = to;
        wire.NodePort.Value = input;
        return true;
    }

    public void DisconnectInput(string input) => Remove(Inputs, input);

    public void DisconnectExit(string exit) => Remove(Exits, exit);

    // ignores whether both are in one graph yet. null when valid
    public string? WireProblem(bool exit, string port, ScriptGraphNode other, string otherPort)
        => exit ? CheckFlow(port, other, otherPort, anyGraph: true) : CheckData(other, otherPort, port, anyGraph: true);

    private string? CheckData(ScriptGraphNode from, string output, string input, bool anyGraph = false)
    {
        if (from == null || from.IsDestroyed)
            return NodeGone;
        if (ReferenceEquals(from, this))
            return "Loom.Wire.OwnOutput".AsLocale("a node cannot read its own output").Resolve();
        if (GraphProblem(from, anyGraph) is { } apart)
            return apart;
        var consumer = Resolve(out var error);
        if (consumer == null)
            return error;
        var producer = from.Resolve(out error);
        if (producer == null)
            return error;
        int inputIndex = consumer.InputIndex(input);
        if (inputIndex < 0 || consumer.Inputs[inputIndex].IsFixed)
            return "Loom.Wire.NoInput".AsLocale("{0} has no input '{1}'", Title, input).Resolve();
        if (consumer.Inputs[inputIndex].IsSetting)
            return "Loom.Wire.Setting".AsLocale("'{0}' is a setting: set it on the node instead of wiring it", input).Resolve();
        int outputIndex = producer.OutputIndex(output);
        if (outputIndex < 0)
            return "Loom.Wire.NoOutput".AsLocale("{0} has no output '{1}'", from.Title, output).Resolve();
        var wanted = consumer.Inputs[inputIndex].Type;
        var given = producer.Outputs[outputIndex].Type;
        return Language.Accepts(wanted, given) || (anyGraph && ScriptGraphOverloads.SelectInput(this, input, given) != null)
            ? null
            : "Loom.Wire.Mismatch".AsLocale("'{0}' takes {1}, '{2}' gives {3}", input, wanted.Name, output, given.Name).Resolve();
    }

    private static string NodeGone => "Loom.Wire.NodeGone".AsLocale("that node is gone").Resolve();

    private string? CheckFlow(string exit, ScriptGraphNode to, string input, bool anyGraph = false)
    {
        if (to == null || to.IsDestroyed)
            return NodeGone;
        if (GraphProblem(to, anyGraph) is { } apart)
            return apart;
        var from = Resolve(out var error);
        if (from == null)
            return error;
        var next = to.Resolve(out error);
        if (next == null)
            return error;
        if (!Contains(from.FlowOutputs, exit))
            return "Loom.Wire.NoFlowOutput".AsLocale("{0} has no flow output '{1}'", Title, exit).Resolve();
        if (!Contains(next.FlowInputs, input))
            return "Loom.Wire.NoFlowInput".AsLocale("{0} has no flow input '{1}'", to.Title, input).Resolve();
        return null;
    }

    // script nodes join groups by wiring, shader nodes stay in their material's graph
    private string? GraphProblem(ScriptGraphNode other, bool anyGraph)
    {
        var space = ShaderSpace;
        var otherSpace = other.ShaderSpace;
        if (space == null && otherSpace == null)
            return null;
        if (space == null || otherSpace == null)
            return "Loom.Wire.OtherKind".AsLocale("those nodes are in different kinds of graph").Resolve();
        return anyGraph || ReferenceEquals(space, otherSpace)
            ? null : "Loom.Wire.OtherGraph".AsLocale("those nodes are in different graphs").Resolve();
    }

    private ScriptGraphValue AddValue(string port)
    {
        var entry = Values.Add();
        entry.Port.Value = port;
        return entry;
    }

    private static ScriptGraphWire AddWire(SyncList<ScriptGraphWire> list, string port)
    {
        var wire = list.Add();
        wire.Port.Value = port;
        return wire;
    }

    private static ScriptGraphWire? Find(SyncList<ScriptGraphWire> list, string port)
    {
        foreach (var wire in list)
        {
            if (wire.Port.Value == port)
                return wire;
        }
        return null;
    }

    private static void Remove(SyncList<ScriptGraphWire> list, string port)
    {
        foreach (var wire in list)
        {
            if (wire.Port.Value != port || wire.Node.Value.IsNull)
                continue;
            wire.Node.Target = null!;
            wire.NodePort.Value = string.Empty;
        }
    }

    private static bool Contains(System.Collections.Generic.IReadOnlyList<string> names, string name)
    {
        foreach (var candidate in names)
        {
            if (string.Equals(candidate, name, StringComparison.Ordinal))
                return true;
        }
        return false;
    }
}
