// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Lumora.Core.Math;
using Lumora.Core.Persistence;
using Lumora.Core.Scripting;
using Lumora.Script;

namespace Lumora.Core.Assets.Interop;

// keep graph constants in imported coordinates and mirror only at world boundaries
// negate Z for position and direction and X Y for angular rates - xlinka
internal sealed class PackageGraphWriter
{
    public abstract record Source;
    public sealed record Port(string Node, string Name) : Source;
    // package type names must survive the conversion so colours and numeric casts keep their format - xlinka
    public sealed record Constant(object? Raw, string? Their = null) : Source;
    public sealed record WorldObject(IWorldElement? Element) : Source;
    public sealed record Through(PackageNode Node, string Input) : Source;

    public abstract record Target;
    public sealed record FlowIn(string Node, string Name) : Target;
    public sealed record CallThrough(PackageNode Node, string Call) : Target;
    public sealed record Ends : Target;

    private enum Spatial : byte { None, Point, Axial, Rotation, Box }

    private readonly PackageNodeIndex _index;
    private readonly NodeRegistry _registry;
    private readonly Dictionary<(PackageNode, string), Source> _outputs = new();
    private readonly Dictionary<(PackageNode, string), Target> _operations = new();
    private readonly List<(string Node, string Port, PackageNode From, string? Id, object? Unwired)> _inputs = new();
    private readonly List<(string Node, string Exit, PackageNode From, string? Id)> _exits = new();
    private readonly List<(IWorldElement Element, string Type)> _bindings = new();
    private readonly Dictionary<string, GraphNode> _ours = new(StringComparer.Ordinal);
    private Dictionary<string, string>? _fieldFrom;
    private int _next;
    private PackageNode? _current;

    // slot the script sits on, converted stores keep their value here
    public Slot Home { get; }

    // first of our nodes per package node, and the field or ref each store became
    public Dictionary<PackageNode, string> Main { get; } = new();
    public Dictionary<PackageNode, IWorldElement> Holders { get; } = new();

    public ScriptGraph Graph { get; } = new();
    public List<string> Problems { get; } = new();
    public List<PackageNode> Unconverted { get; } = new();
    public int Converted { get; private set; }

    public PackageGraphWriter(PackageNodeIndex index, NodeRegistry registry, Slot home)
    {
        _index = index;
        _registry = registry;
        Home = home;
    }

    public IReadOnlyList<IWorldElement> Bindings => _bindings.Select(b => b.Element).ToList();

    public void Begin(PackageNode node) => _current = node;

    public void Done(bool converted)
    {
        if (converted)
            Converted++;
        else if (_current != null)
            Unconverted.Add(_current);
    }

    public string Add(string type, string? signature = null)
    {
        string id = "n" + (++_next).ToString(CultureInfo.InvariantCulture);
        var node = new GraphNode(id, type) { Signature = signature };
        Graph.Nodes.Add(node);
        _ours[id] = node;
        if (_current != null)
            Main.TryAdd(_current, id);
        return id;
    }

    // unconverted package node, kept as a placeholder so the graph shows where it was and the rest still runs
    public string Placeholder(PackageNode node) => Add(NodePlaceholder.For(node.Class));

    public void Output(PackageNode node, string output, Source source) => _outputs[(node, output)] = source;

    public bool HasOutput(PackageNode node, string output) => _outputs.ContainsKey((node, output));

    public Source? OutputOf(PackageNode node, string output) => _outputs.GetValueOrDefault((node, output));

    public void Operation(PackageNode node, string operation, Target target) => _operations[(node, operation)] = target;

    public void Input(string ourNode, string ourPort, PackageNode from, string? id, object? unwired)
        => _inputs.Add((ourNode, ourPort, from, id, unwired));

    public void Exit(string ourNode, string ourExit, PackageNode from, string? id)
        => _exits.Add((ourNode, ourExit, from, id));

    public void Wire(string fromNode, string fromPort, string toNode, string toPort)
        => Graph.Data.Add(new GraphWire(fromNode, fromPort, toNode, toPort));

    public void Flow(string fromNode, string fromExit, string toNode, string toIn)
        => Graph.Flow.Add(new GraphWire(fromNode, fromExit, toNode, toIn));

    public void Set(string ourNode, string port, GraphValue value) => _ours[ourNode].Values[port] = value;

    public void Bind(string ourNode, string port, IWorldElement element, string type)
        => _ours[ourNode].Values[port] = GraphValue.OfBinding(BindingOf(element, type));

    public void Problem(string message) => Problems.Add(_current != null ? $"{_current.Class}: {message}" : message);

    // wires everything up after every node is handled
    public void Finish()
    {
        foreach (var (node, port, from, id, unwired) in _inputs)
        {
            var source = id == null ? null : Resolve(from, id, 0);
            if (source == null)
            {
                if (unwired != null)
                    SetConstant(node, port, unwired);
                else if (id != null)
                    Problems.Add($"{from.Class}: an input comes from something that was not converted");
                continue;
            }
            switch (source)
            {
                case Port p:
                    Wire(p.Node, p.Name, node, port);
                    break;
                case Constant c:
                    if (c.Raw != null)
                        SetConstant(node, port, c.Raw, c.Their);
                    else if (unwired != null)
                        SetConstant(node, port, unwired);
                    break;
                case WorldObject w when port == "source" && Overload(node)?.Definition is { TakesSource: true } listens:
                    // event source is a setting, bound to the slot of whatever it names
                    if (w.Element is Component owner && listens.SourceType == "slot")
                        Bind(node, port, owner.Slot, "slot");
                    else if (w.Element != null)
                        Bind(node, port, w.Element, listens.SourceType);
                    break;
                case WorldObject w:
                    if (w.Element != null && PortType(node, port, input: true) is { IsHandle: true } type && type != ScriptTypes.String)
                    {
                        var element = PackageObjectImporter.VolumeTwinFor(w.Element, type.ClrType);
                        if (type.ClrType.IsInstanceOfType(element))
                            Bind(node, port, element, type.Name);
                        else if (OwnerOf(w.Element) is { } component && type.ClrType.IsInstanceOfType(component.Slot))
                            Bind(node, port, component.Slot, type.Name);
                        else
                            Problems.Add($"{from.Class}: {Describe(w.Element)} cannot go into {_ours[node].Type}.{port}, which takes {type.Name}");
                    }
                    break;
            }
        }

        foreach (var (node, exit, from, id) in _exits)
        {
            if (id == null)
                continue;
            if (ResolveFlow(id, 0, out bool ends) is { } target)
                Flow(node, exit, target.Node, target.Name);
            else if (!ends)
                Problems.Add($"{from.Class}: flow goes on to something that was not converted");
        }

        ConvertWhereTypesDiffer();
        MirrorAtTheWorld();
        for (int i = 0; i < _bindings.Count; i++)
            Graph.Bindings.Add(new GraphBinding("b" + i.ToString(CultureInfo.InvariantCulture), _bindings[i].Type));
    }

    private Source? Resolve(PackageNode from, string id, int depth)
    {
        if (depth > 64)
            return null;
        if (_index.TryNode(id, out var node, out var member))
        {
            if (!_outputs.TryGetValue((node, member), out var source))
                return null;
            if (source is Through through)
                return through.Node.Ref(through.Input) is { } next ? Resolve(through.Node, next, depth + 1) : new Constant(null);
            return source;
        }
        return new WorldObject(_index.World(id));
    }

    // where flow sent to an operation lands. ends = it stops there on purpose, nothing to land on
    private FlowIn? ResolveFlow(string id, int depth, out bool ends)
    {
        ends = false;
        if (depth > 64 || !_index.TryNode(id, out var node, out var member) || !_operations.TryGetValue((node, member), out var target))
            return null;
        switch (target)
        {
            case FlowIn flow:
                return flow;
            case CallThrough call when call.Node.Ref(call.Call) is { } next:
                return ResolveFlow(next, depth + 1, out ends);
            default:
                ends = true;
                return null;
        }
    }

    private int BindingOf(IWorldElement element, string type)
    {
        for (int i = 0; i < _bindings.Count; i++)
        {
            if (ReferenceEquals(_bindings[i].Element, element) && _bindings[i].Type == type)
                return i;
        }
        _bindings.Add((element, type));
        return _bindings.Count - 1;
    }

    // a member like a player's playback stands for the component holding it, a slot port gets its slot - xlinka
    private static Component? OwnerOf(IWorldElement? element)
    {
        for (int depth = 0; element != null && depth < 16; depth++)
        {
            if (element is Component component)
                return component;
            element = (element as Networking.Sync.SyncElement)?.Parent;
        }
        return null;
    }

    private static string Describe(IWorldElement element) => element switch
    {
        Slot slot => $"slot '{slot.Name.Value}'",
        Component component => component.GetType().Name,
        _ => element.GetType().Name,
    };

    // overload an added node resolves to, for a port's type
    private NodeOverload? Overload(string ourNode)
    {
        var node = _ours[ourNode];
        return _registry.TryResolveSaved(node.Type, node.Signature, out var overload, out _) ? overload : null;
    }

    private ScriptType? PortType(string ourNode, string port, bool input)
    {
        var overload = Overload(ourNode);
        if (overload == null)
            return null;
        var ports = input ? overload.Inputs : overload.Outputs;
        int index = input ? overload.InputIndex(port) : overload.OutputIndex(port);
        return index >= 0 ? ports[index].Type : null;
    }

    // package constant to our value, shaped by the port it lands on
    private void SetConstant(string ourNode, string port, object raw, string? their = null)
    {
        if (raw is GraphValue ready)
        {
            Set(ourNode, port, ready);
            return;
        }
        var type = PortType(ourNode, port, input: true);
        if (ToValue(raw, type, their) is { } value)
            Set(ourNode, port, value);
    }

    public static bool IsLinearProfile(DataTreeList list)
    {
        foreach (var item in list)
        {
            if ((item as DataTreeValue)?.Value is string profile)
                return profile == "Linear";
        }
        return false;
    }

    // unsupported vector lanes use their low 32 bits and color32 channels use byte / 255 - xlinka
    public static GraphValue? ToValue(object? raw, ScriptType? type, string? their = null)
    {
        if (raw is DataTreeValue leaf)
            raw = leaf.Value;
        switch (raw)
        {
            case null:
                return null;
            case GraphValue value:
                return value;
            case bool flag:
                return GraphValue.Of(flag);
            case string text:
                if (type != null && type.LaneCount > 1 && Numbers(text) is { Length: > 0 } parsed)
                    return GraphValue.Of(parsed);
                // the package keeps a decimal as its digits, runs as a double here
                if ((their == "decimal" || type?.Kind is ScriptTypeKind.Double or ScriptTypeKind.Float)
                    && decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal digits))
                    return GraphValue.Of((double)digits);
                return GraphValue.Of(PackageTextMarkup.Translate(text));
            case DataTreeList list:
                {
                    if ((type == null || type.LaneCount == list.Count * list.Count) && Rows(list) is { } matrix)
                        return GraphValue.Of(matrix);
                    bool whole = WholeLanes(type);
                    var numbers = new List<double>();
                    foreach (var item in list)
                    {
                        object? lane = (item as DataTreeValue)?.Value;
                        // a bool vector keeps bools for lanes, which a graph spells 1 and 0
                        if (lane is bool flag)
                            numbers.Add(flag ? 1d : 0d);
                        // a long, uint or ulong lane rides on an int one as its low 32 bits
                        else if (whole && LowBits(lane) is { } bits)
                            numbers.Add(bits);
                        else if (lane is IConvertible number and not string)
                            numbers.Add(Convert.ToDouble(number, CultureInfo.InvariantCulture));
                        else
                            break;
                    }
                    // a color32 is four bytes, read as a color the package's way
                    if (their == "color32" && numbers.Count == 4)
                    {
                        for (int i = 0; i < 4; i++)
                            numbers[i] = (double)(float)((float)numbers[i] * 0.003921569f);
                        return GraphValue.Of(numbers.ToArray());
                    }
                    for (int i = 0; i < numbers.Count; i++)
                    {
                        if (double.IsNaN(numbers[i]))
                            return null;
                        numbers[i] = Finite(numbers[i]);
                    }
                    // colours name their profile last, ours hold sRGB, so Linear gets converted
                    if (numbers.Count >= 3 && IsLinearProfile(list))
                    {
                        for (int i = 0; i < 3; i++)
                        {
                            float lane = (float)numbers[i];
                            numbers[i] = lane < 0f ? -ColorSpace.LinearToGamma(-lane) : ColorSpace.LinearToGamma(lane);
                        }
                    }
                    return numbers.Count > 0 ? GraphValue.Of(numbers.ToArray()) : null;
                }
            case double[] lanes:
                return GraphValue.Of(lanes);
            // past 2^53 a double cant hold a ulong and a ulong port refuses the nearest one, so pass the digits as text ffs
            case ulong big when big > 9007199254740992UL && type?.Name == "ulong":
                return GraphValue.Of(big.ToString(CultureInfo.InvariantCulture));
            case decimal wide when type?.Name == "ulong" && wide > 9007199254740992m && wide <= ulong.MaxValue && wide == decimal.Truncate(wide):
                return GraphValue.Of(wide.ToString(CultureInfo.InvariantCulture));
            case IConvertible number:
                {
                    double d = Convert.ToDouble(number, CultureInfo.InvariantCulture);
                    return double.IsNaN(d) ? null : GraphValue.Of(Finite(d));
                }
        }
        return null;
    }

    private static bool WholeLanes(ScriptType? type) => type?.Name is "int2" or "int3" or "int4";

    // low 32 bits of a whole number as a signed int, null for anything else or a fraction
    private static double? LowBits(object? lane) => lane switch
    {
        int i => i,
        long l => unchecked((int)l),
        ulong u => unchecked((int)u),
        uint u => unchecked((int)u),
        short or ushort or byte or sbyte => Convert.ToInt32(lane, CultureInfo.InvariantCulture),
        double d when d == System.Math.Floor(d) && d >= -9.2233720368547758E18 && d < 1.8446744073709552E19
            => d < 9.2233720368547758E18 ? unchecked((int)(long)d) : unchecked((int)(ulong)d),
        _ => null,
    };

    // package matrices are stored as rows, ours lays lanes out column by column
    private static double[]? Rows(DataTreeList list)
    {
        int n = list.Count;
        if (n is < 2 or > 4)
            return null;
        var lanes = new double[n * n];
        for (int r = 0; r < n; r++)
        {
            var row = list[r] is DataTreeDictionary held ? held.TryGetNode("Data") : list[r];
            if (row is not DataTreeList entries || entries.Count != n)
                return null;
            for (int c = 0; c < n; c++)
            {
                if ((entries[c] as DataTreeValue)?.Value is not IConvertible number || number is string or bool)
                    return null;
                double d = Convert.ToDouble(number, CultureInfo.InvariantCulture);
                if (double.IsNaN(d))
                    return null;
                lanes[c * n + r] = Finite(d);
            }
        }
        return lanes;
    }

    // graphs hold finite numbers so infinity becomes the largest number, a float port reads it back as infinity, a
    // double port as double.MaxValue, nothing compares past either
    // packages seed nearest-of searches with one and without it the search has nothing to beat
    private static double Finite(double d)
        => double.IsPositiveInfinity(d) ? double.MaxValue : double.IsNegativeInfinity(d) ? double.MinValue : d;

    private static double[]? Numbers(string text)
    {
        var parts = text.Split(new[] { '[', ']', ';', ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);
        var numbers = new List<double>();
        foreach (var part in parts)
        {
            if (!double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out double d))
                break;
            numbers.Add(d);
        }
        return numbers.Count > 0 ? numbers.ToArray() : null;
    }

    private void ConvertWhereTypesDiffer()
    {
        foreach (var wire in Graph.Data.ToList())
        {
            if (_ours[wire.ToNode].Type != "ComponentSlot" || PortType(wire.FromNode, wire.FromPort, input: false) != ScriptTypes.Get("slot"))
                continue;
            for (int i = 0; i < Graph.Data.Count; i++)
            {
                var read = Graph.Data[i];
                if (read.FromNode == wire.ToNode && read.FromPort == "slot")
                    Graph.Data[i] = new GraphWire(wire.FromNode, wire.FromPort, read.ToNode, read.ToPort);
            }
            Graph.Data.Remove(wire);
        }

        var wires = Graph.Data.ToList();
        Graph.Data.Clear();
        foreach (var wire in wires)
        {
            var from = PortType(wire.FromNode, wire.FromPort, input: false);
            var to = PortType(wire.ToNode, wire.ToPort, input: true);
            if (from == null || to == null || ScriptTypes.Accepts(to, from))
            {
                Graph.Data.Add(wire);
                continue;
            }
            if (Bits(from.Name, to.Name, wire.FromNode, wire.FromPort) is { } carried)
            {
                Graph.Data.Add(new GraphWire(carried.Node, carried.Port, wire.ToNode, wire.ToPort));
                continue;
            }
            if (Converter(from.Name, to.Name) is not { } converter)
            {
                Graph.Data.Add(wire);
                continue;
            }
            string node = Add(converter.Type, converter.Signature);
            Wire(wire.FromNode, wire.FromPort, node, converter.Input);
            Graph.Data.Add(new GraphWire(node, converter.Output, wire.ToNode, wire.ToPort));
        }
    }

    // an int into a uint/ulong read is a lane carried as its bits per PackageNode.OurType, read it back unsigned not
    // clamped to zero like To UInt does with a negative
    private (string Node, string Port)? Bits(string from, string to, string node, string port)
    {
        if (from != "int" || to is not ("uint" or "ulong"))
            return null;
        string wide = Add("ToLong", "int");
        Wire(node, port, wide, "value");
        string low = Add("And", "long,long");
        Wire(wide, "result", low, "a");
        Set(low, "b", GraphValue.Of(4294967295d));
        string back = Add(to == "uint" ? "ToUInt" : "ToULong", "long");
        Wire(low, "result", back, "value");
        return (back, "result");
    }

    private static (string Type, string? Signature, string Input, string Output)? Converter(string from, string to)
    {
        bool number = from is "float" or "double" or "int" or "long" or "byte" or "sbyte" or "short" or "ushort" or "uint" or "ulong";
        return (from, to) switch
        {
            ("colorHDR", "color") => ("HdrToColor", null, "value", "color"),
            ("color", "colorHDR") => ("ColorToHdr", null, "value", "color"),
            // the character itself, where To Text would spell out a newline or a space
            ("char", "string") => ("CharToText", null, "character", "result"),
            (_, "string") => ("ToText", from, "value", "result"),
            (_, "float") when number => ("ToFloat", from, "value", "result"),
            (_, "double") when number => ("ToDouble", from, "value", "result"),
            (_, "int") when number => ("ToInt", from, "value", "result"),
            (_, "long") when number => ("ToLong", from, "value", "result"),
            (_, "byte") when number => ("ToByte", from, "value", "result"),
            // a small lane read as its own type is in range, so holding at the ends changes nothing
            (_, "sbyte") when number => ("ToSByte", from, "value", "result"),
            (_, "short") when number => ("ToShort", from, "value", "result"),
            (_, "ushort") when number => ("ToUShort", from, "value", "result"),
            (_, "uint") when number => ("ToUInt", from, "value", "result"),
            (_, "ulong") when number => ("ToULong", from, "value", "result"),
            _ => null,
        };
    }

    // mirror every wire and constant on a world-touching node that carries a position, direction, angle or rotation
    // a wire between two such ports of the same kind is already in our space, left alone
    private void MirrorAtTheWorld()
    {
        var wires = Graph.Data.ToList();
        _fieldFrom = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var wire in wires)
        {
            if (wire.ToPort == "field")
                _fieldFrom.TryAdd(wire.ToNode, wire.FromNode);
        }
        Graph.Data.Clear();
        foreach (var wire in wires)
        {
            var from = Kind(wire.FromNode, wire.FromPort, input: false);
            var to = Kind(wire.ToNode, wire.ToPort, input: true);
            if (from == to || (from == Spatial.None && to == Spatial.None))
            {
                Graph.Data.Add(wire);
                continue;
            }
            var (node, port) = (wire.FromNode, wire.FromPort);
            if (from != Spatial.None)
                (node, port) = Mirror(from, node, port);
            if (to != Spatial.None)
                (node, port) = Mirror(to, node, port);
            Graph.Data.Add(new GraphWire(node, port, wire.ToNode, wire.ToPort));
        }

        foreach (var node in Graph.Nodes.ToList())
        {
            foreach (var (port, value) in node.Values.ToList())
            {
                if (value.Kind != GraphValueKind.Numbers)
                    continue;
                var kind = Kind(node.Id, port, input: true);
                var n = value.Numbers;
                if (kind == Spatial.Point && n.Length == 3)
                    node.Values[port] = GraphValue.Of(new[] { n[0], n[1], -n[2] });
                else if (kind == Spatial.Axial && n.Length == 3)
                    node.Values[port] = GraphValue.Of(new[] { -n[0], -n[1], n[2] });
                else if (kind == Spatial.Rotation && n.Length == 4)
                    node.Values[port] = GraphValue.Of(new[] { -n[0], -n[1], n[2], n[3] });
                else if (kind == Spatial.Box && n.Length == 6)
                    node.Values[port] = GraphValue.Of(new[] { n[0], n[1], -n[5], n[3], n[4], -n[2] });
            }
        }
    }

    private (string Node, string Port) Mirror(Spatial kind, string node, string port)
    {
        if (kind == Spatial.Rotation)
        {
            // conjugation about Z gives (-x, -y, z, w), including the stored quaternion sign - xlinka
            var halfTurn = GraphValue.Of(new[] { 0d, 0d, 1d, 0d });
            string first = Add("CombineRotations", "floatQ,floatQ");
            Wire(node, port, first, "then");
            Set(first, "first", halfTurn);
            string second = Add("CombineRotations", "floatQ,floatQ");
            Wire(first, "rotation", second, "first");
            Set(second, "then", GraphValue.Of(new[] { 0d, 0d, -1d, 0d }));
            return (second, "rotation");
        }
        if (kind == Spatial.Box)
        {
            // box round the mirrored corners, min and max swap places on Z - xlinka
            string across = Add("TransformBounds");
            Wire(node, port, across, "bounds");
            Set(across, "matrix", GraphValue.Of(new[] { 1d, 0d, 0d, 0d, 0d, 1d, 0d, 0d, 0d, 0d, -1d, 0d, 0d, 0d, 0d, 1d }));
            return (across, "transformed");
        }
        string flip = Add("Multiply", "float3,float3");
        Wire(node, port, flip, "a");
        Set(flip, "b", GraphValue.Of(kind == Spatial.Point ? new[] { 1d, 1d, -1d } : new[] { -1d, -1d, 1d }));
        return (flip, "result");
    }

    private Spatial Kind(string ourNode, string port, bool input)
    {
        var overload = Overload(ourNode);
        // the drawing nodes draw in the world, so what they draw crosses the mirror as any world position does
        if (overload == null || overload.Definition.Path.StartsWith("Math/", StringComparison.Ordinal)
            || (overload.Definition.Capability == Capability.Core && !overload.Definition.Path.StartsWith("Debug/Drawing/", StringComparison.Ordinal)))
            return Spatial.None;
        // scale has no handedness
        if (overload.Definition.Path.EndsWith("Convert Scale", StringComparison.Ordinal))
            return Spatial.None;
        var ports = input ? overload.Inputs : overload.Outputs;
        int index = input ? overload.InputIndex(port) : overload.OutputIndex(port);
        if (index < 0)
            return Spatial.None;
        var type = ports[index].Type;
        if (type == ScriptTypes.Get(typeof(floatQ)))
            return Spatial.Rotation;
        if (type == ScriptTypes.Get(typeof(BoundingBox)))
            return Spatial.Box;
        if (type != ScriptTypes.Get(typeof(float3)))
            return Spatial.None;

        string name = port;
        if (overload.Definition.Path.StartsWith("World/Fields/", StringComparison.Ordinal))
        {
            name = "Value";
            foreach (var value in _ours[ourNode].Values.Values)
            {
                if (value.Kind == GraphValueKind.Binding && value.Binding < _bindings.Count
                    && _index.FieldName(_bindings[value.Binding].Element) is { } field)
                    name = field;
            }
            // a field read off a variable by name is only known as it runs, the package's variables of that name say
            // which field it is, so a tweened position crosses the mirror and a scale doesnt - xlinka
            if (name == "Value" && _fieldFrom != null && _fieldFrom.TryGetValue(ourNode, out var source)
                && _ours.TryGetValue(source, out var read) && read.Type == "ReadScopedVariable"
                && read.Values.TryGetValue("path", out var path) && path.Kind == GraphValueKind.String
                && _index.VariableField(path.String!) is { } held)
                name = held;
        }
        return Classify(name);
    }

    private static Spatial Classify(string name)
    {
        string lower = name.ToLowerInvariant();
        foreach (var never in new[] { "scale", "size", "extent", "range", "color", "colour", "value", "seed", "phase" })
        {
            if (lower.Contains(never, StringComparison.Ordinal))
                return Spatial.None;
        }
        foreach (var axial in new[] { "angular", "euler", "torque", "spin", "angles" })
        {
            if (lower.Contains(axial, StringComparison.Ordinal))
                return Spatial.Axial;
        }
        return Spatial.Point;
    }
}
