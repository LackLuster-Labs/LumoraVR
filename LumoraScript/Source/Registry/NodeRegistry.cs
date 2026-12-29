// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;

namespace Lumora.Script;

// Skip malformed definitions and collect them in Problems so one invalid node cannot prevent registry startup. - xlinka
public sealed class NodeRegistry
{
    private readonly Dictionary<string, NodeDefinition> _byName = new(StringComparer.Ordinal);
    private readonly List<NodeDefinition> _definitions = new();
    private readonly List<string> _problems = new();

    public IReadOnlyList<NodeDefinition> Definitions => _definitions;

    public IReadOnlyList<string> Problems => _problems;

    private Func<MethodInfo, bool>? _keepOverload;

    public static NodeRegistry Scan(IEnumerable<Assembly> assemblies) => Scan(assemblies, null, null);

    public static NodeRegistry Scan(IEnumerable<Assembly> assemblies, Func<Type, bool>? keepType, Func<MethodInfo, bool>? keepOverload)
    {
        var registry = new NodeRegistry { _keepOverload = keepOverload };
        foreach (var assembly in assemblies.Distinct())
        {
            foreach (var type in LoadableTypes(assembly).OrderBy(t => t.FullName, StringComparer.Ordinal))
            {
                if (!typeof(ScriptNode).IsAssignableFrom(type) || type.IsAbstract || (keepType != null && !keepType(type)))
                    continue;
                var attribute = type.GetCustomAttribute<NodeAttribute>();
                if (attribute == null)
                    continue;
                try
                {
                    registry.Add(type, attribute);
                }
                catch (Exception ex)
                {
                    registry._problems.Add($"{type.FullName}: {ex.Message}");
                }
            }
        }
        return registry;
    }

    public bool TryGetDefinition(string name, out NodeDefinition definition)
        => _byName.TryGetValue(name, out definition!);

    private NodeDefinition[]? _offered;

    // what a builder may be offered for a new card: every node but the Hidden ones. saved cards resolve against all -xlinka
    public IReadOnlyList<NodeDefinition> Offered => _offered ??= _definitions.Where(d => !d.Hidden).ToArray();

    // a list naming a node to offer it: false for a Hidden node, and for a former name, which offers its new node
    // under its own name already -xlinka
    public bool TryGetOffered(string name, out NodeDefinition definition)
        => TryGetDefinition(name, out definition) && definition.Name == name && !definition.Hidden;

    // Resolve former names through FormerName. Use its Signature only when the saved card has none, and expose mapped ports/values under the card's old names without rewriting it. - xlinka
    public bool TryResolveSaved(string? savedType, string? signature, out NodeOverload overload, out string error)
    {
        if (TryGetDefinition(savedType ?? string.Empty, out var definition))
            return TryResolveSaved(definition, savedType, signature, out overload, out error);
        overload = null!;
        error = $"unknown node type '{savedType}'";
        return false;
    }

    public bool TryResolveSaved(NodeDefinition definition, string? savedType, string? signature, out NodeOverload overload, out string error)
    {
        var former = savedType == definition.Name ? null : definition.FormerNamed(savedType);
        if (former != null && string.IsNullOrEmpty(signature))
            signature = former.Signature;
        if (!TryResolve(definition, signature, out overload, out error))
        {
            if (!TryResolveGrown(definition, signature, out overload))
                return false;
            error = string.Empty;
        }
        if (former != null)
            overload = Viewed(overload, former);
        return true;
    }

    // a card saved before the node got more inputs on the end only names the start of the longer form
    // the new inputs read at default like on a card that saved no form, and of two that start alike the first one wins - xlinka
    private static bool TryResolveGrown(NodeDefinition definition, string? signature, out NodeOverload overload)
    {
        overload = null!;
        if (string.IsNullOrEmpty(signature) || definition.IsGeneric || definition.IsVariadic || definition.GrowsExits || definition.GrowsRepeats
            || FunctionSignature.IsFunctionNode(definition.Kind) || definition.IsScriptCall || definition.IsScriptRun || definition.IsMethodCall
            || definition.IsValueCall || !TryCanonicalSignature(signature, out var canonical))
            return false;
        foreach (var candidate in definition.Overloads)
        {
            if (!candidate.Signature.StartsWith(canonical + ",", StringComparison.Ordinal))
                continue;
            overload = candidate;
            return true;
        }
        return false;
    }

    // overload as an old card under that former name sees it, a port renamed only where the name is free and a value
    // fixed only where the input exists, so a card stepped to another form keeps what still fits -xlinka
    public static NodeOverload Viewed(NodeOverload overload, NodeFormerName? former)
    {
        var real = overload.Real;
        if (former == null || !former.Reshapes)
            return real;
        return TryView(real, former, strict: false, out var view, out _) ? view : real;
    }

    private static bool TryView(NodeOverload real, NodeFormerName former, bool strict, out NodeOverload view, out string? error)
    {
        error = null;
        var definition = real.Definition;
        lock (definition.Lock)
        {
            if (definition.Views.TryGetValue((former, real), out view!))
                return true;
        }

        var back = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (old, now) in former.Ports)
            back[now] = old;
        var met = new HashSet<string>(StringComparer.Ordinal);

        var data = real.Inputs.Select(p => p.Name).Concat(real.Outputs.Select(p => p.Name)).ToArray();
        var flow = real.FlowInputs.Concat(real.FlowOutputs).ToArray();
        var dataNames = Rename(data, back, met, strict, ref error);
        var flowNames = Rename(flow, back, met, strict, ref error);
        if (error != null)
            return false;
        if (strict)
        {
            foreach (var (old, now) in former.Ports)
            {
                if (!met.Contains(now))
                {
                    error = $"Ports maps '{old}' onto '{now}', which {definition.Name} ({real.Signature}) does not have";
                    return false;
                }
            }
        }

        var inputs = new NodePort[real.Inputs.Count];
        for (int i = 0; i < inputs.Length; i++)
            inputs[i] = dataNames[i] == real.Inputs[i].Name ? real.Inputs[i] : real.Inputs[i].Renamed(dataNames[i]);
        foreach (var (port, json) in former.Values)
        {
            int index = real.InputIndex(port);
            if (index < 0)
            {
                if (!strict)
                    continue;
                error = $"Values fixes '{port}', which {definition.Name} ({real.Signature}) does not take";
                return false;
            }
            if (!TryFixed(real.Inputs[index].Type, json, out var value, out var why))
            {
                if (!strict)
                    continue;
                error = $"Values fixes '{port}' at {json}: {why}";
                return false;
            }
            inputs[index] = inputs[index].FixedAt(value);
        }
        var outputs = new NodePort[real.Outputs.Count];
        for (int i = 0; i < outputs.Length; i++)
        {
            var name = dataNames[real.Inputs.Count + i];
            outputs[i] = name == real.Outputs[i].Name ? real.Outputs[i] : real.Outputs[i].Renamed(name);
        }
        var flowIn = flowNames.Take(real.FlowInputs.Count).ToArray();
        var flowOut = flowNames.Skip(real.FlowInputs.Count).ToArray();

        bool same = inputs.Select((p, i) => ReferenceEquals(p, real.Inputs[i])).All(s => s)
            && outputs.Select((p, i) => ReferenceEquals(p, real.Outputs[i])).All(s => s)
            && flowIn.SequenceEqual(real.FlowInputs) && flowOut.SequenceEqual(real.FlowOutputs);
        NodeOverload made = real;
        if (!same)
        {
            var inputList = new PortList(inputs);
            // an event's Fires runs on the event's own inputs, so it reads them by the same names -xlinka
            var fires = real.Fires is { } check
                ? NodeOverload.View(check, former, inputList, check.Outputs, check.FlowInputs, check.FlowOutputs, null)
                : null;
            made = NodeOverload.View(real, former, inputList, new PortList(outputs), flowIn, flowOut, fires);
        }
        lock (definition.Lock)
        {
            if (definition.Views.Count >= MaxShapedPerNode)
                definition.Views.Clear();
            if (!definition.Views.TryGetValue((former, real), out view!))
                definition.Views[(former, real)] = view = made;
        }
        return true;
    }

    // new names to old in one namespace, data or flow. an old name already taken by another port there keeps the new
    // one, strict says so instead -xlinka
    private static string[] Rename(string[] names, Dictionary<string, string> back, HashSet<string> met, bool strict, ref string? error)
    {
        var renamed = new string[names.Length];
        for (int i = 0; i < names.Length; i++)
        {
            if (back.TryGetValue(names[i], out var old))
            {
                met.Add(names[i]);
                renamed[i] = old;
            }
            else
            {
                renamed[i] = names[i];
            }
        }
        for (int i = 0; i < renamed.Length; i++)
        {
            if (renamed[i] == names[i] || Array.IndexOf(renamed, renamed[i]) == i && Array.LastIndexOf(renamed, renamed[i]) == i)
                continue;
            if (strict && error == null)
                error = $"Ports gives '{renamed[i]}' to two ports";
            renamed[i] = names[i];
        }
        return renamed;
    }

    // the json a card saves for that port, to the value the call gets -xlinka
    private static bool TryFixed(ScriptType type, string json, out object? value, out string why)
    {
        value = null;
        GraphValue parsed;
        try
        {
            parsed = GraphValue.ParseJson(json);
        }
        catch (GraphFormatException ex)
        {
            why = ex.Message;
            return false;
        }
        if (!ConstantValue.TryConvert(parsed, type, out var constant, out why))
            return false;
        if (constant.Binding >= 0)
        {
            why = "a fixed value cannot be a binding";
            return false;
        }
        value = constant.Value;
        return true;
    }

    // a former name that doesnt fit its node is left out with a problem, the node itself stays -xlinka
    private List<string> TakeFormers(NodeDefinition definition, Type type)
    {
        var taken = new List<string>();
        foreach (var attribute in type.GetCustomAttributes<FormerNameAttribute>())
        {
            string? problem = null;
            NodeFormerName? former = null;
            try
            {
                if (!NodePort.IsValidName(attribute.Name) || attribute.Name == definition.Name || taken.Contains(attribute.Name)
                    || NodePlaceholder.Is(attribute.Name))
                    throw new InvalidOperationException("is not a usable former name");
                former = new NodeFormerName(attribute);
            }
            catch (InvalidOperationException ex)
            {
                problem = ex.Message;
            }
            // every old card of a generic node saved its types, so with no Signature there is no one form to check -xlinka
            if (former != null && (former.Signature != null || (former.Reshapes && !definition.IsGeneric)))
            {
                if (!TryResolve(definition, former.Signature, out var meant, out var why))
                    problem = former.Signature != null ? $"Signature \"{former.Signature}\": {why}" : why;
                else if (former.Reshapes && !TryView(meant.Real, former, strict: true, out _, out why))
                    problem = why;
            }
            if (problem != null)
            {
                _problems.Add($"{type.FullName}: [FormerName(\"{attribute.Name}\")] {problem}; old cards of it do not load");
                continue;
            }
            definition.Formers[former!.Name] = former;
            taken.Add(former.Name);
        }
        return taken;
    }

    // generic node = signature is its type arguments. overloaded node = its input types
    // no signature picks the first declared overload so graphs saved when there was only that one still open
    public bool TryResolve(NodeDefinition definition, string? signature, out NodeOverload overload, out string error)
    {
        overload = null!;
        error = string.Empty;

        if (FunctionSignature.IsFunctionNode(definition.Kind) || definition.IsScriptCall || definition.IsScriptRun || definition.IsMethodCall
            || definition.IsValueCall)
            return TryShapeFunction(definition, signature, out overload, out error);

        if (definition.IsGeneric)
        {
            if (string.IsNullOrEmpty(signature))
            {
                error = $"{definition.Name} needs its type in \"sig\"";
                return false;
            }
            if (definition.GrowsPicks && SplitPickCount(signature, out var types, out int count))
                return TryGrowPicks(definition, types, count, out overload, out error);
            return TryClose(definition, signature, out overload, out error);
        }

        var candidates = definition.Overloads;
        if (string.IsNullOrEmpty(signature))
        {
            overload = candidates[0];
            return true;
        }
        if (definition.GrowsExits)
            return TryGrow(definition, signature, out overload, out error);
        if (definition.GrowsRepeats)
            return TryGrowRepeats(definition, signature, out overload, out error);

        if (!TryCanonicalSignature(signature, out var canonical))
        {
            error = $"\"{signature}\" names a type that does not exist";
            return false;
        }
        foreach (var candidate in candidates)
        {
            if (candidate.Signature == canonical)
            {
                overload = candidate;
                return true;
            }
        }
        if (definition.IsVariadic && TryFold(definition, canonical, out overload, out error))
            return true;
        error = string.IsNullOrEmpty(error) ? $"{definition.Name} has no overload ({canonical})" : error;
        return false;
    }

    private const int MaxShapedPerNode = 4096;

    private static bool TryShapeFunction(NodeDefinition definition, string? signature, out NodeOverload overload, out string error)
    {
        overload = null!;
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(signature))
        {
            overload = definition.Overloads[0];
            return true;
        }
        lock (definition.Lock)
        {
            if (definition.Shaped.TryGetValue(signature, out overload!))
                return true;
        }
        if (!FunctionSignature.TryParse(signature, out var parsed, out var why))
        {
            error = why!;
            return false;
        }
        NodeOverload made;
        try
        {
            made = FunctionShape(definition, parsed!);
        }
        catch (InvalidOperationException ex)
        {
            error = ex.Message;
            return false;
        }
        lock (definition.Lock)
        {
            if (definition.Shaped.Count >= MaxShapedPerNode)
                definition.Shaped.Clear();
            if (!definition.Shaped.TryGetValue(made.Signature, out overload!))
            {
                overload = made;
                definition.Shaped[made.Signature] = made;
            }
            definition.Shaped[signature] = overload;
        }
        return true;
    }

    // a method call's own ports ahead of what the method takes
    public const string MethodComponentPort = "component";
    public const string MethodNamePort = "method";

    // Run Script Function's own ports, both names a FunctionSignature keeps for itself so no argument takes them
    public const string ScriptRunTargetPort = "target";
    public const string ScriptRunFunctionPort = "function";
    public const string ValueCallFunctionPort = "function";

    private static NodeOverload FunctionShape(NodeDefinition definition, FunctionSignature signature)
    {
        if (definition.IsScriptCall)
        {
            if (!ScriptTypes.TryGet("slot", out var slot))
                throw new InvalidOperationException("calling another script needs the slot type, which this host does not have");
            var takes = new List<NodePort> { new("target", slot, null, hasDefault: false) };
            takes.AddRange(signature.Inputs);
            var gives = new List<NodePort>(signature.Outputs) { new(CallTicket.ReasonPort, ScriptTypes.String, null, hasDefault: false) };
            return new NodeOverload(definition, Array.Empty<ScriptType>(), takes, gives, new[] { "in" },
                new[] { "next", CallTicket.ReturnedExit, CallTicket.FailedExit }, null, false, null, null, typeof(CallAnswer), function: signature);
        }
        if (definition.IsScriptRun)
        {
            if (!ScriptTypes.TryGet("slot", out var slot))
                throw new InvalidOperationException("calling another script needs the slot type, which this host does not have");
            var takes = new List<NodePort>
            {
                new(ScriptRunTargetPort, slot, null, hasDefault: false),
                new(ScriptRunFunctionPort, ScriptTypes.String, null, hasDefault: false),
            };
            takes.AddRange(signature.Inputs);
            return new NodeOverload(definition, Array.Empty<ScriptType>(), takes, signature.Outputs, new[] { "in" },
                new[] { "next", ActionNode.FailedExit }, null, false, null, null, null, function: signature);
        }
        if (definition.IsValueCall)
        {
            if (!ScriptTypes.TryGet("function", out var function))
                throw new InvalidOperationException("calling a function value needs the function type");
            foreach (var port in signature.Inputs)
            {
                if (port.Name == ValueCallFunctionPort)
                    throw new InvalidOperationException($"'{port.Name}' is the node's own port, give the argument another name");
            }
            var takes = new List<NodePort> { new(ValueCallFunctionPort, function, null, hasDefault: false) };
            takes.AddRange(signature.Inputs);
            return new NodeOverload(definition, Array.Empty<ScriptType>(), takes, signature.Outputs, new[] { "in" },
                new[] { "next", ActionNode.FailedExit }, null, false, null, null, null, function: signature);
        }
        if (definition.IsMethodCall)
        {
            if (!ScriptTypes.TryGet("component", out var component))
                throw new InvalidOperationException("calling a component's method needs the component type, which this host does not have");
            foreach (var port in signature.Inputs)
            {
                if (port.Name is MethodComponentPort or MethodNamePort)
                    throw new InvalidOperationException($"'{port.Name}' is the node's own port, give the argument another name");
            }
            if (signature.Outputs.Count > 1)
                throw new InvalidOperationException("a method gives back one value at most");
            var takes = new List<NodePort>
            {
                new(MethodComponentPort, component, null, hasDefault: false),
                new(MethodNamePort, ScriptTypes.String, null, hasDefault: false),
            };
            takes.AddRange(signature.Inputs);
            if (definition.Kind == NodeKind.Action)
                return new NodeOverload(definition, Array.Empty<ScriptType>(), takes, signature.Outputs, new[] { "in" },
                    new[] { "next", ActionNode.FailedExit }, null, false, null, null, null, function: signature);
            var waited = new List<NodePort>(signature.Outputs) { new(CallTicket.ReasonPort, ScriptTypes.String, null, hasDefault: false) };
            return new NodeOverload(definition, Array.Empty<ScriptType>(), takes, waited, new[] { "in" },
                new[] { "next", CallTicket.ReturnedExit, CallTicket.FailedExit }, null, false, null, null, typeof(CallAnswer), function: signature);
        }
        IReadOnlyList<NodePort> none = Array.Empty<NodePort>();
        IReadOnlyList<NodePort> inputs = signature.Inputs;
        IReadOnlyList<NodePort> outputs = signature.Outputs;
        string[] flowIn = { "in" };
        string[] flowOut = { "next" };
        string[] noFlow = Array.Empty<string>();
        switch (definition.Kind)
        {
            case NodeKind.Function:
                outputs = inputs;
                inputs = none;
                flowIn = noFlow;
                break;
            case NodeKind.Return:
                inputs = outputs;
                outputs = none;
                flowOut = noFlow;
                break;
            case NodeKind.EvaluateFunction:
                flowIn = noFlow;
                flowOut = noFlow;
                break;
        }
        return new NodeOverload(definition, Array.Empty<ScriptType>(), inputs, outputs, flowIn, flowOut, null, false, null, null, null,
            function: signature);
    }

    // flow node exits at the length "sig" gives, "6" for six. the declared length is the node's own overload so
    // graphs saved without "sig" open unchanged
    private static bool TryGrow(NodeDefinition definition, string signature, out NodeOverload overload, out string error)
    {
        overload = null!;
        error = string.Empty;
        if (!int.TryParse(signature.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int count))
        {
            error = $"{definition.Name} takes its number of exits in \"sig\", not \"{signature}\"";
            return false;
        }
        if (count < FlowBuilder.MinExits || count > FlowBuilder.MaxExits)
        {
            error = $"{definition.Name} has {FlowBuilder.MinExits} to {FlowBuilder.MaxExits} exits, not {count}";
            return false;
        }
        if (count == definition.ExitRun)
        {
            overload = definition.Overloads[0];
            return true;
        }
        var key = count.ToString(CultureInfo.InvariantCulture);
        lock (definition.Lock)
        {
            if (definition.Shaped.TryGetValue(key, out overload!))
                return true;
        }
        NodeOverload made;
        try
        {
            made = BuildFlow(definition, definition.ClrType, Array.Empty<ScriptType>(), count);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            error = $"{definition.Name}: {ex.Message}";
            return false;
        }
        lock (definition.Lock)
        {
            if (!definition.Shaped.TryGetValue(key, out overload!))
                definition.Shaped[key] = overload = made;
        }
        return true;
    }

    // inputs ending in a number make the repeating run, Group of them per repeat, numbered from 1 in order. the rest
    // keep their places, the runs settings stay after it
    private static int RepeatsOf(NodeDefinition definition, NodeOverload declared, out List<string> bases)
    {
        bases = new List<string>();
        int group = definition.RepeatGroup;
        var run = declared.Inputs.Where(p => !p.IsSetting && p.Name.Length > 1 && char.IsDigit(p.Name[^1])).ToList();
        if (run.Count == 0 || run.Count % group != 0)
            throw new InvalidOperationException($"[Repeats] wants its numbered inputs in groups of {group}");
        int count = run.Count / group;
        for (int i = 0; i < group; i++)
        {
            var name = run[i].Name;
            if (!name.EndsWith('1') || name.Length < 2 || char.IsDigit(name[^2]))
                throw new InvalidOperationException($"[Repeats] numbers its first repeat 1, not {name}");
            bases.Add(name[..^1]);
        }
        for (int r = 0; r < count; r++)
        {
            for (int i = 0; i < group; i++)
            {
                if (run[r * group + i].Name != bases[i] + (r + 1).ToString(CultureInfo.InvariantCulture))
                    throw new InvalidOperationException($"[Repeats] expected {bases[i]}{r + 1}, found {run[r * group + i].Name}");
            }
        }
        if (count < definition.MinRepeats || count > definition.MaxRepeats)
            throw new InvalidOperationException($"[Repeats] declares {count} repeats, outside {definition.MinRepeats} to {definition.MaxRepeats}");
        return count;
    }

    // a repeating node at the count "sig" gives, "5" for five. the declared count is its own overload so cards saved
    // without "sig" open unchanged. no method backs a grown one, the node's own Emit reads its ports
    private static bool TryGrowRepeats(NodeDefinition definition, string signature, out NodeOverload overload, out string error)
    {
        overload = null!;
        error = string.Empty;
        if (!int.TryParse(signature.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int count))
        {
            error = $"{definition.Name} takes its number of repeats in \"sig\", not \"{signature}\"";
            return false;
        }
        if (count < definition.MinRepeats || count > definition.MaxRepeats)
        {
            error = $"{definition.Name} repeats {definition.MinRepeats} to {definition.MaxRepeats} times, not {count}";
            return false;
        }
        if (count == definition.RepeatRun)
        {
            overload = definition.Overloads[0];
            return true;
        }
        var key = count.ToString(CultureInfo.InvariantCulture);
        lock (definition.Lock)
        {
            if (definition.Shaped.TryGetValue(key, out overload!))
                return true;
        }
        var declared = definition.Overloads[0];
        RepeatsOf(definition, declared, out var bases);
        var defaults = definition.RepeatDefaults is { } named
            ? definition.ClrType.GetMethod(named, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, new[] { typeof(string), typeof(int), typeof(int) })
            : null;
        var inputs = new List<NodePort>();
        bool placed = false;
        foreach (var port in declared.Inputs)
        {
            bool repeating = !port.IsSetting && port.Name.Length > 1 && char.IsDigit(port.Name[^1]);
            if (!repeating)
            {
                inputs.Add(port);
                continue;
            }
            if (placed)
                continue;
            placed = true;
            for (int r = 1; r <= count; r++)
            {
                for (int i = 0; i < bases.Count; i++)
                {
                    var template = declared.Inputs.First(p => p.Name == bases[i] + "1");
                    object? value = template.Default;
                    bool has = template.HasDefault;
                    if (defaults?.Invoke(null, new object[] { bases[i], r, count }) is { } given)
                    {
                        value = given;
                        has = true;
                    }
                    inputs.Add(new NodePort(bases[i] + r.ToString(CultureInfo.InvariantCulture), template.Type, value, has));
                }
            }
        }
        var made = new NodeOverload(definition, declared.TypeArguments, inputs, declared.Outputs, Array.Empty<string>(), Array.Empty<string>(),
            null, false, null, null, null, signature: key);
        lock (definition.Lock)
        {
            if (!definition.Shaped.TryGetValue(key, out overload!))
                definition.Shaped[key] = overload = made;
        }
        return true;
    }

    // "float*6" = a growing picks types and how many it picks from. false for a "sig" with no count
    private static bool SplitPickCount(string signature, out string types, out int count)
    {
        types = signature;
        count = 0;
        int star = signature.LastIndexOf('*');
        if (star <= 0 || !int.TryParse(signature.AsSpan(star + 1).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out count))
            return false;
        types = signature[..star];
        return true;
    }

    // "sig" for a growing pick picking from count inputs, just its types at the declared length
    public static string PickSignature(NodeDefinition definition, string types, int count)
        => !definition.GrowsPicks || count == definition.PickRun ? types : $"{types}*{count.ToString(CultureInfo.InvariantCulture)}";

    public static int PickCount(NodeOverload overload) => overload.Pick == PickKind.None ? 0 : overload.Inputs.Count - 1;

    // a pick at a length other than declared = its first input then count inputs of its outputs type, lettered on
    // no method backs it, the compiler works the picked input out where its used
    private bool TryGrowPicks(NodeDefinition definition, string types, int count, out NodeOverload overload, out string error)
    {
        overload = null!;
        if (!TryClose(definition, types, out var declared, out error))
            return false;
        if (count == declared.Inputs.Count - 1)
        {
            overload = declared;
            return true;
        }
        if (count < 2 || count > definition.MaxPicks)
        {
            error = $"{definition.Name} picks from 2 to {definition.MaxPicks} inputs, not {count}";
            return false;
        }
        string key = $"{declared.Signature}*{count.ToString(CultureInfo.InvariantCulture)}";
        lock (definition.Lock)
        {
            if (definition.Shaped.TryGetValue(key, out overload!))
                return true;
        }
        var value = declared.Inputs[1];
        var inputs = new List<NodePort> { declared.Inputs[0] };
        for (int i = 0; i < count; i++)
            inputs.Add(new NodePort(((char)('a' + i)).ToString(), value.Type, value.Default, value.HasDefault));
        var made = new NodeOverload(definition, declared.TypeArguments, inputs, declared.Outputs, Array.Empty<string>(), Array.Empty<string>(),
            null, false, null, null, null, signature: key)
        { Pick = declared.Pick };
        lock (definition.Lock)
        {
            if (!definition.Shaped.TryGetValue(key, out overload!))
                definition.Shaped[key] = overload = made;
        }
        return true;
    }

    // three or more inputs of one type on a variadic node fold its two-input overload for that type
    private bool TryFold(NodeDefinition definition, string canonical, out NodeOverload overload, out string error)
    {
        overload = null!;
        error = string.Empty;
        var names = ScriptTypes.SplitTopLevel(canonical);
        if (names == null || names.Length < 3 || names.Any(n => n != names[0]))
            return false;
        if (names.Length > definition.MaxInputs)
        {
            error = $"{definition.Name} takes at most {definition.MaxInputs} inputs";
            return false;
        }

        lock (definition.Lock)
        {
            if (definition.Closed.TryGetValue(canonical, out overload!))
                return true;
        }
        var pair = $"{names[0]},{names[0]}";
        var binary = definition.Overloads.FirstOrDefault(o => o.Signature == pair);
        if (binary == null || binary.Outputs.Count != 1 || binary.Outputs[0].Type != binary.Inputs[0].Type)
            return false;
        NodeOverload? through = null;
        if (definition.FoldsThrough is { } via)
        {
            // the emitter folds the through pair inline and makes one call to this node's pair, nothing else
            through = _definitions.FirstOrDefault(d => d.ClrType == via)?.Overloads.FirstOrDefault(o => o.Signature == pair);
            if (through is not { InlineOpcode: not null } || through.Outputs[0].Type != binary.Inputs[0].Type || !binary.IsHostCall)
            {
                error = $"{definition.Name} folds through {via.Name}, which has no inlined ({pair}) for it";
                return false;
            }
        }
        var folded = NodeOverload.Fold(binary, names.Length, through);
        lock (definition.Lock)
        {
            if (!definition.Closed.TryGetValue(canonical, out overload!))
            {
                definition.Closed.Add(canonical, folded);
                overload = folded;
            }
        }
        return true;
    }

    private void Add(Type type, NodeAttribute attribute)
    {
        if (string.IsNullOrWhiteSpace(attribute.Path) || attribute.Path.Length > 128)
            throw new InvalidOperationException("a node needs a path");
        if (attribute.Version < 1)
            throw new InvalidOperationException("a node version starts at 1");

        var name = type.IsGenericTypeDefinition ? type.Name[..type.Name.IndexOf('`')] : type.Name;
        if (!NodePort.IsValidName(name))
            throw new InvalidOperationException($"'{name}' is not a usable node name");
        if (NodePlaceholder.Is(name))
            throw new InvalidOperationException($"'{name}' starts with {NodePlaceholder.Prefix}, kept for nodes a converter could not make");

        var kind = KindOf(type);
        var definition = new NodeDefinition(name, attribute.Path, kind, attribute.Capability, attribute.Version, type, Array.Empty<string>(),
            attribute.Description, attribute.Keywords)
        { Hidden = attribute.Hidden };

        // awaits close per type like any generic node, the payload isn't generic so outputs never move
        if (definition.GrowsPicks && type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly).Where(m => m.Name == "Run").ToArray() is [var run])
            definition.PickRun = run.GetParameters().Count(p => !p.IsOut) - 1;
        else if (definition.GrowsPicks)
            throw new InvalidOperationException("a growing [Picks] node has one Run");
        if (type.IsGenericTypeDefinition && kind is NodeKind.Await && PayloadOf(type, typeof(AwaitNode<>)) is { ContainsGenericParameters: true })
            throw new InvalidOperationException("an await node's payload cannot be generic");

        if (!definition.IsGeneric)
        {
            switch (kind)
            {
                case NodeKind.Event:
                    definition.Overloads.Add(BuildEvent(definition, type));
                    break;
                case NodeKind.Await when definition.IsScriptCall:
                    // host without slots means no scripts to call, node not offered
                    if (!ScriptTypes.TryGet("slot", out _))
                        return;
                    definition.Overloads.Add(FunctionShape(definition, FunctionSignature.Empty));
                    break;
                case NodeKind.Action when definition.IsValueCall:
                    definition.Overloads.Add(FunctionShape(definition, FunctionSignature.Empty));
                    break;
                case NodeKind.Action when definition.IsScriptRun:
                    // host without slots means no scripts to run, node not offered
                    if (!ScriptTypes.TryGet("slot", out _))
                        return;
                    definition.Overloads.Add(FunctionShape(definition, FunctionSignature.Empty));
                    break;
                case NodeKind.Await when definition.IsMethodCall:
                case NodeKind.Action when definition.IsMethodCall:
                    // same without components
                    if (!ScriptTypes.TryGet("component", out _))
                        return;
                    definition.Overloads.Add(FunctionShape(definition, FunctionSignature.Empty));
                    break;
                case NodeKind.Await:
                    definition.Overloads.AddRange(BuildAwaits(definition, type));
                    definition.Preferred = PreferredOf(definition.Overloads);
                    if (definition.Overloads.TrueForAll(o => o.IsFormer))
                        throw new InvalidOperationException("every overload is a [FormerForm], a new card has nothing to start on");
                    break;
                case NodeKind.Flow:
                    definition.Overloads.Add(BuildFlow(definition, type, Array.Empty<ScriptType>()));
                    break;
                case NodeKind.Memory:
                case NodeKind.Drive:
                    definition.Overloads.Add(BuildShaped(definition, type, Array.Empty<ScriptType>()));
                    break;
                case NodeKind.Pulse:
                case NodeKind.Relay:
                    definition.Overloads.Add(new NodeOverload(definition, Array.Empty<ScriptType>(), Array.Empty<NodePort>(),
                        Array.Empty<NodePort>(), new[] { "in" }, new[] { "next" }, null, false, null, null, null));
                    break;
                case NodeKind.Function:
                case NodeKind.Return:
                case NodeKind.CallFunction:
                case NodeKind.EvaluateFunction:
                    definition.Overloads.Add(FunctionShape(definition, FunctionSignature.Empty));
                    break;
                default:
                    definition.Overloads.AddRange(BuildMethods(definition, type, Array.Empty<ScriptType>()));
                    if (_keepOverload != null)
                    {
                        definition.Overloads.RemoveAll(o => o.Method != null && !_keepOverload(o.Method));
                        if (definition.Overloads.Count == 0)
                            return;
                    }
                    if (definition.RepeatGroup > 0)
                    {
                        if (definition.Overloads.Count != 1)
                            throw new InvalidOperationException("a [Repeats] node has one Run");
                        definition.RepeatRun = RepeatsOf(definition, definition.Overloads[0], out _);
                    }
                    definition.Preferred = PreferredOf(definition.Overloads);
                    if (_keepOverload == null && definition.Overloads.TrueForAll(o => o.IsFormer))
                        throw new InvalidOperationException("every overload is a [FormerForm], a new card has nothing to start on");
                    break;
            }
            if (definition.Overloads.Count == 0)
                throw new InvalidOperationException("no public static Run overload");

            var signatures = new HashSet<string>(StringComparer.Ordinal);
            foreach (var overload in definition.Overloads)
            {
                if (!signatures.Add(overload.Signature))
                    throw new InvalidOperationException($"two overloads take ({overload.Signature})");
            }
        }

        // a clash drops whichever of the two is read second, so the old class goes in the same change as its [FormerName] -xlinka
        var formerNames = TakeFormers(definition, type);
        definition.FormerNames = formerNames;
        foreach (var key in formerNames.Prepend(name))
        {
            if (_byName.TryGetValue(key, out var clash))
                throw new InvalidOperationException($"the name '{key}' is already {clash.ClrType.FullName}");
        }
        foreach (var key in formerNames.Prepend(name))
            _byName.Add(key, definition);
        _definitions.Add(definition);
    }

    private static NodeKind KindOf(Type type)
    {
        if (type.IsGenericTypeDefinition && (type == typeof(StoredValue<>) || type == typeof(LocalValue<>)))
            return NodeKind.StoredVariable;
        if (type.IsGenericTypeDefinition && type == typeof(WriteValue<>))
            return NodeKind.WriteVariable;
        if (type.IsGenericTypeDefinition && (type == typeof(IncrementValue<>) || type == typeof(DecrementValue<>)))
            return NodeKind.WriteVariable;
        if (type.IsGenericTypeDefinition && type == typeof(Display<>))
            return NodeKind.Display;
        if (type.IsGenericTypeDefinition && type == typeof(Constant<>))
            return NodeKind.Constant;
        if (type == typeof(Pulse))
            return NodeKind.Pulse;
        if (type == typeof(FlowRelay) || (type.IsGenericTypeDefinition && type == typeof(Relay<>)))
            return NodeKind.Relay;
        if (type == typeof(Function))
            return NodeKind.Function;
        if (type == typeof(Return))
            return NodeKind.Return;
        if (type == typeof(CallFunction))
            return NodeKind.CallFunction;
        if (type == typeof(EvaluateFunction))
            return NodeKind.EvaluateFunction;
        if (type == typeof(CallScriptFunction) || type == typeof(AwaitComponentMethod))
            return NodeKind.Await;
        if (type == typeof(CallComponentMethod) || type == typeof(RunScriptFunction) || type == typeof(CallFunctionValue))
            return NodeKind.Action;
        if (typeof(ValueNode).IsAssignableFrom(type))
            return NodeKind.Value;
        if (typeof(ReadNode).IsAssignableFrom(type))
            return NodeKind.Read;
        if (typeof(ActionNode).IsAssignableFrom(type))
            return NodeKind.Action;
        if (typeof(FlowNode).IsAssignableFrom(type))
            return NodeKind.Flow;
        if (typeof(MemoryNode).IsAssignableFrom(type))
            return NodeKind.Memory;
        if (typeof(DriveNode).IsAssignableFrom(type))
            return NodeKind.Drive;
        if (PayloadOf(type, typeof(AwaitNode<>)) != null)
            return NodeKind.Await;
        if (EventPayloadOf(type) != null)
            return NodeKind.Event;
        throw new InvalidOperationException("derives from no node kind");
    }

    private static Type? EventPayloadOf(Type type) => PayloadOf(type, typeof(EventNode<>));

    // Increment and Decrement Value = a stored variable write whose input is the step, the compiler adds or subtracts it
    internal static bool IsStep(NodeDefinition definition)
        => definition.ClrType == typeof(IncrementValue<>) || definition.ClrType == typeof(DecrementValue<>);

    // number types Add and Subtract take, so what a stored value can be stepped by
    internal static bool IsSteppable(Type type)
        => type == typeof(int) || type == typeof(long) || type == typeof(float) || type == typeof(double) || type == typeof(uint)
            || type == typeof(ulong);

    private static Type? PayloadOf(Type type, Type openBase)
    {
        for (var current = type; current != null; current = current.BaseType)
        {
            if (current.IsGenericType && current.GetGenericTypeDefinition() == openBase)
                return current.GetGenericArguments()[0];
        }
        return null;
    }

    private bool TryClose(NodeDefinition definition, string signature, out NodeOverload overload, out string error)
    {
        overload = null!;
        error = string.Empty;

        var names = ScriptTypes.SplitTopLevel(signature) ?? new[] { signature };
        if (names.Length != definition.GenericArity)
        {
            error = $"{definition.Name} takes {definition.GenericArity} type argument(s), \"sig\" gives {names.Length}";
            return false;
        }

        var arguments = new ScriptType[names.Length];
        for (int i = 0; i < names.Length; i++)
        {
            if (!ScriptTypes.TryGet(names[i].Trim(), out arguments[i]))
            {
                error = $"\"{names[i].Trim()}\" is not a script type";
                return false;
            }
        }
        var key = string.Join(",", arguments.Select(a => a.Name));

        lock (definition.Lock)
        {
            if (definition.Closed.TryGetValue(key, out overload!))
                return true;
        }

        Type closed;
        try
        {
            closed = definition.ClrType.MakeGenericType(arguments.Select(a => a.ClrType).ToArray());
        }
        catch (ArgumentException)
        {
            error = $"{definition.Name} does not accept <{key}>";
            return false;
        }
        if (!IsDeclaredValid(closed, out var refusal))
        {
            error = refusal ?? $"{definition.Name} does not accept <{key}>";
            return false;
        }

        try
        {
            switch (definition.Kind)
            {
                case NodeKind.StoredVariable:
                    overload = new NodeOverload(definition, arguments, Array.Empty<NodePort>(),
                        new[] { new NodePort("value", arguments[0], null, hasDefault: false) },
                        Array.Empty<string>(), Array.Empty<string>(), null, false, null, null, null);
                    break;
                case NodeKind.WriteVariable:
                    var written = IsStep(definition)
                        ? new NodePort("by", arguments[0], Convert.ChangeType(1, arguments[0].ClrType, System.Globalization.CultureInfo.InvariantCulture), hasDefault: true)
                        : new NodePort("value", arguments[0], null, hasDefault: false);
                    overload = new NodeOverload(definition, arguments, new[] { written }, Array.Empty<NodePort>(),
                        new[] { "in" }, new[] { "next" }, null, false, null, null, null);
                    break;
                case NodeKind.Display:
                    overload = new NodeOverload(definition, arguments,
                        new[] { new NodePort("value", arguments[0], null, hasDefault: false) }, Array.Empty<NodePort>(),
                        Array.Empty<string>(), Array.Empty<string>(), null, false, null, null, null);
                    break;
                case NodeKind.Constant:
                case NodeKind.Relay:
                    overload = new NodeOverload(definition, arguments,
                        new[] { new NodePort("value", arguments[0], null, hasDefault: false, isSetting: definition.Kind == NodeKind.Constant) },
                        new[] { new NodePort("result", arguments[0], null, hasDefault: false) },
                        Array.Empty<string>(), Array.Empty<string>(), null, false, null, null, null);
                    break;
                case NodeKind.Flow:
                    overload = BuildFlow(definition, closed, arguments);
                    break;
                case NodeKind.Memory:
                case NodeKind.Drive:
                    overload = BuildShaped(definition, closed, arguments);
                    break;
                case NodeKind.Await:
                    overload = BuildAwait(definition, closed, arguments);
                    break;
                case NodeKind.Event:
                    overload = BuildEvent(definition, closed, arguments);
                    break;
                default:
                    var built = BuildMethods(definition, closed, arguments);
                    if (built.Count != 1)
                    {
                        error = $"{definition.Name}<{key}> has {built.Count} Run overloads; a generic node has exactly one";
                        return false;
                    }
                    overload = built[0];
                    break;
            }
        }
        catch (Exception ex)
        {
            error = $"{definition.Name}<{key}>: {ex.Message}";
            return false;
        }

        lock (definition.Lock)
        {
            if (definition.Closed.TryGetValue(key, out var raced))
            {
                overload = raced;
                return true;
            }
            definition.Closed.Add(key, overload);
        }
        return true;
    }

    // constraints cant express a type with a JSON form, useless, so generic nodes narrow with a static
    // IsValidGenericType like generic components do
    private static bool IsDeclaredValid(Type closed, out string? refusal)
    {
        refusal = null;
        var property = closed.GetProperty("IsValidGenericType", BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy);
        if (property == null || property.PropertyType != typeof(bool))
            return true;
        try
        {
            return property.GetValue(null) is true;
        }
        catch (TargetInvocationException ex)
        {
            refusal = ex.InnerException?.Message;
            return false;
        }
    }

    private static List<NodeOverload> BuildMethods(NodeDefinition definition, Type type, IReadOnlyList<ScriptType> typeArguments)
    {
        var overloads = new List<NodeOverload>();
        foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
                     .OrderBy(m => m.MetadataToken))
        {
            if (method.Name != "Run")
                continue;
            overloads.Add(BuildMethod(definition, method, typeArguments));
        }
        return overloads;
    }

    private static NodeOverload BuildMethod(NodeDefinition definition, MethodInfo method, IReadOnlyList<ScriptType> typeArguments)
    {
        if (method.IsGenericMethodDefinition)
            throw new InvalidOperationException("Run cannot be a generic method; make the node class generic");

        var parameters = method.GetParameters();
        bool takesContext = parameters.Length > 0 && typeof(ScriptContextBase).IsAssignableFrom(parameters[0].ParameterType);
        if (takesContext && definition.Kind == NodeKind.Value)
            throw new InvalidOperationException("a ValueNode is pure and takes no context");

        var inputs = new List<NodePort>();
        var outputs = new List<NodePort>();
        var names = new HashSet<string>(StringComparer.Ordinal);

        if (method.ReturnType != typeof(void))
        {
            var portName = method.ReturnParameter.GetCustomAttribute<PortAttribute>()?.Name ?? "result";
            outputs.Add(Port(portName, method.ReturnType, null, hasDefault: false, names));
        }

        for (int i = takesContext ? 1 : 0; i < parameters.Length; i++)
        {
            var parameter = parameters[i];
            var portName = parameter.GetCustomAttribute<PortAttribute>()?.Name ?? parameter.Name ?? $"arg{i}";
            if (parameter.IsOut)
            {
                outputs.Add(Port(portName, parameter.ParameterType.GetElementType()!, null, hasDefault: false, names));
                continue;
            }
            if (parameter.ParameterType.IsByRef)
                throw new InvalidOperationException($"parameter '{parameter.Name}' is ref; only out is allowed");
            if (parameter.GetCustomAttribute<BecomesAttribute>() is { } becomes
                && (definition.Kind != NodeKind.Event || method.Name != "Fires" || (!becomes.Any && parameter.ParameterType != typeof(bool))))
                throw new InvalidOperationException($"[Becomes] on '{parameter.Name}' is for an input of an event's Fires, a bool unless it waits for any change");
            var (fallback, hasDefault) = DefaultOf(parameter, portName);
            var tells = parameter.GetCustomAttribute<TellsUnwiredAttribute>();
            var setting = parameter.GetCustomAttribute<SettingAttribute>();
            inputs.Add(Port(portName, parameter.ParameterType, fallback, hasDefault, names, setting != null, tells != null, tells?.Unset, setting?.NewCards));
        }
        CheckUnwiredValues(definition, inputs, takesContext);

        byte? inline = null;
        var wasm = method.GetCustomAttribute<WasmAttribute>();
        if (wasm != null)
        {
            CheckInline(definition, wasm, inputs, outputs, takesContext);
            inline = wasm.Opcode;
        }

        bool flow = definition.Kind == NodeKind.Action;
        return new NodeOverload(definition, typeArguments, inputs, outputs,
            flow ? new[] { "in" } : Array.Empty<string>(),
            flow ? new[] { ActionNode.NextExit, ActionNode.FailedExit } : Array.Empty<string>(),
            method, takesContext, inline, null, null, Body(definition, method, inputs, outputs, takesContext, wasm != null))
        {
            Pick = definition.Picks ? PickOf(inputs, outputs) : PickKind.None,
        };
    }

    // first input is a bool picking between two or an int picking among any, the rest and the output share a type
    private static PickKind PickOf(List<NodePort> inputs, List<NodePort> outputs)
    {
        if (outputs.Count != 1 || inputs.Count < 3 || inputs.Skip(1).Any(p => p.Type != outputs[0].Type || p.IsSetting))
            throw new InvalidOperationException("[Picks] takes what picks, then two or more inputs of the output's type");
        if (inputs[0].Type == ScriptTypes.Bool && inputs.Count == 3)
            return PickKind.ByCondition;
        if (inputs[0].Type == ScriptTypes.Int)
            return PickKind.ByIndex;
        throw new InvalidOperationException("[Picks] picks by a bool between two inputs, or by an int");
    }

    // [WasmBody] writer is a static method of the node class taking a WasmBodyWriter
    // only for pure value overloads of plain numbers, never folded variadic ones, never both inline forms
    private static Action<WasmBodyWriter>? Body(NodeDefinition definition, MethodInfo method, List<NodePort> inputs,
        List<NodePort> outputs, bool takesContext, bool hasOpcode)
    {
        var body = method.GetCustomAttribute<WasmBodyAttribute>();
        if (body == null)
            return null;
        if (definition.Kind != NodeKind.Value || takesContext || hasOpcode)
            throw new InvalidOperationException("[WasmBody] is only for ValueNode overloads without [Wasm]");
        if (inputs.Any(p => p.Type.IsHandle) || outputs.Any(p => p.Type.IsHandle))
            throw new InvalidOperationException("[WasmBody] takes and gives plain numbers only");
        if (definition.IsVariadic && inputs.Count == 2 && inputs[0].Type == inputs[1].Type)
            throw new InvalidOperationException("[WasmBody] cannot go on an overload its variadic node folds");
        var writer = method.DeclaringType!.GetMethod(body.Writer, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
            null, new[] { typeof(WasmBodyWriter) }, null);
        if (writer == null || writer.ReturnType != typeof(void))
            throw new InvalidOperationException($"[WasmBody] names {body.Writer}, which is not a static void {body.Writer}(WasmBodyWriter)");
        return (Action<WasmBodyWriter>)writer.CreateDelegate(typeof(Action<WasmBodyWriter>));
    }

    // a vectors float or double lane can be an infinity, empty box corners, which no saved value spells
    // so lanes get checked with zero there then the infinity goes in -xlinka
    private static (object? Value, bool Has) DefaultOf(ParameterInfo parameter, string port)
    {
        if (parameter.GetCustomAttribute<DefaultAttribute>() is not { } stated)
            return (parameter.HasDefaultValue ? parameter.DefaultValue : null, parameter.HasDefaultValue);
        if (!ScriptTypes.TryGet(parameter.ParameterType, out var type))
            return (null, false);
        if (type.Kind == ScriptTypeKind.Handle)
            throw new InvalidOperationException($"[Default] on '{port}' is for numbers, vectors, colours and rotations, not {type.Name}");
        var lanes = stated.Lanes;
        bool vector = type.Kind == ScriptTypeKind.Vector;
        if (lanes.Length == 1 && vector && type.LaneCount > 1)
            lanes = Enumerable.Repeat(lanes[0], type.LaneCount).ToArray();
        if (lanes.Length == 0 || (!vector && lanes.Length != 1) || lanes.Any(double.IsNaN) || (!vector && double.IsInfinity(lanes[0])))
            throw new InvalidOperationException($"[Default] on '{port}' does not spell a {type.Name}");
        var finite = lanes.Select(lane => double.IsInfinity(lane) ? 0d : lane).ToArray();
        var value = vector ? GraphValue.Of(finite) : GraphValue.Of(finite[0]);
        if (!ConstantValue.TryConvert(value, type, out var constant, out var error))
            throw new InvalidOperationException($"[Default] on '{port}': {error}");
        for (int i = 0; i < lanes.Length; i++)
        {
            if (!double.IsInfinity(lanes[i]))
                continue;
            var leaf = type.Leaves[i];
            if (leaf.ClrType == typeof(float))
                leaf.Set(constant.Value!, (float)lanes[i]);
            else if (leaf.ClrType == typeof(double))
                leaf.Set(constant.Value!, lanes[i]);
            else
                throw new InvalidOperationException($"[Default] on '{port}' puts an infinity in a {type.Name} lane that is not a float or a double");
        }
        return (constant.Value, true);
    }

    private static NodeOverload? PreferredOf(List<NodeOverload> overloads)
    {
        NodeOverload? preferred = null;
        foreach (var overload in overloads)
        {
            if (overload.Method?.IsDefined(typeof(PreferredAttribute), false) != true)
                continue;
            if (preferred != null)
                throw new InvalidOperationException("two overloads are [Preferred]");
            if (overload.IsFormer)
                throw new InvalidOperationException("a [FormerForm] overload cannot be [Preferred]");
            preferred = overload;
        }
        return preferred;
    }

    private static NodePort Port(string name, Type clrType, object? defaultValue, bool hasDefault, HashSet<string> names, bool isSetting = false,
        bool tellsUnwired = false, string? unset = null, object? newCard = null)
    {
        var normalized = NodePort.NormalizeName(name);
        if (!names.Add(normalized))
            throw new InvalidOperationException($"two ports are called '{normalized}'");
        if (!ScriptTypes.TryGet(clrType, out var type))
            throw new InvalidOperationException($"port '{normalized}' has type {clrType}, which scripts cannot carry");
        if (tellsUnwired && type == ScriptTypes.Bool)
            throw new InvalidOperationException($"[TellsUnwired] on '{normalized}' cannot go on a bool: its card flips between two and has no unset to show");
        if (hasDefault && defaultValue == null && !type.IsHandle)
            defaultValue = type.DefaultValue;
        if (newCard != null && (!isSetting || newCard.GetType() != clrType))
            throw new InvalidOperationException($"'{normalized}' starts new cards at {newCard}, which only a setting of that type can");
        return new NodePort(normalized, type, defaultValue, hasDefault, isSetting, tellsUnwired, unset) { NewCard = newCard };
    }

    // a value has no empty handle to stand for no wire, so the call site passes which ones it left unwired in a lane
    // of its own, and only the context can hand that to the node -xlinka
    private static void CheckUnwiredValues(NodeDefinition definition, List<NodePort> inputs, bool takesContext)
    {
        for (int i = 0; i < inputs.Count; i++)
        {
            var port = inputs[i];
            if (!port.TellsUnwired || port.Type.IsHandle)
                continue;
            if (!takesContext)
                throw new InvalidOperationException($"[TellsUnwired] on value input '{port.Name}' needs a node that takes the context, which is where it finds out");
            if (definition.IsVariadic)
                throw new InvalidOperationException($"[TellsUnwired] on value input '{port.Name}' cannot go on a node that grows inputs");
            if (i >= ScriptContextBase.MaxUnwiredInputs)
                throw new InvalidOperationException($"[TellsUnwired] on value input '{port.Name}' sits past input {ScriptContextBase.MaxUnwiredInputs}");
        }
    }

    private static void CheckInline(NodeDefinition definition, WasmAttribute wasm, List<NodePort> inputs, List<NodePort> outputs, bool takesContext)
    {
        if (definition.Kind != NodeKind.Value || takesContext)
            throw new InvalidOperationException("[Wasm] is only for ValueNode overloads");
        if (!InlineOps.TryGet(wasm.Opcode, out var op))
            throw new InvalidOperationException($"opcode 0x{wasm.Opcode:X2} cannot be inlined");
        if (inputs.Count != op.Arity || outputs.Count != 1)
            throw new InvalidOperationException($"opcode 0x{wasm.Opcode:X2} takes {op.Arity} input(s) and gives one output");

        var operand = inputs[0].Type;
        foreach (var input in inputs)
        {
            if (input.Type != operand)
                throw new InvalidOperationException("an inlined overload takes inputs of one type");
        }
        foreach (var lane in operand.Lanes)
        {
            if (lane != op.Operand)
                throw new InvalidOperationException($"opcode 0x{wasm.Opcode:X2} does not operate on {operand.Name}");
        }

        var result = outputs[0].Type;
        if (result.LaneCount != operand.LaneCount || result.Lanes.Any(l => l != op.Result))
            throw new InvalidOperationException($"opcode 0x{wasm.Opcode:X2} cannot produce {result.Name} from {operand.Name}");
        if (operand.LaneCount > 1 && result != operand)
            throw new InvalidOperationException("a lane-wise inlined overload returns its input type");
        if (wasm.Lanes != 0 && wasm.Lanes != operand.LaneCount)
            throw new InvalidOperationException($"[Wasm] says {wasm.Lanes} lanes, {operand.Name} has {operand.LaneCount}");
    }

    // generic events close per type like any generic node, the payload is never generic so outputs never move
    private static NodeOverload BuildEvent(NodeDefinition definition, Type type, IReadOnlyList<ScriptType>? typeArguments = null)
    {
        var payload = EventPayloadOf(type)!;
        if (payload.ContainsGenericParameters)
            throw new InvalidOperationException("an event node's payload cannot be generic");
        typeArguments ??= Array.Empty<ScriptType>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        var outputs = new List<NodePort>();
        foreach (var property in PayloadProperties(payload))
            outputs.Add(Port(property.Name, property.PropertyType, null, hasDefault: false, names));
        NodeOverload? fires = null;
        int becomes = -1;
        bool becomesTrue = false, becomesAny = false;
        if (type.GetMethod("Fires", BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly) is { } method)
        {
            if (method.ReturnType != typeof(bool))
                throw new InvalidOperationException("an event's Fires says yes or no: it gives back a bool");
            fires = BuildMethod(definition, method, typeArguments);
            foreach (var parameter in method.GetParameters())
            {
                if (parameter.GetCustomAttribute<BecomesAttribute>() is not { } turn)
                    continue;
                if (becomes >= 0)
                    throw new InvalidOperationException("an event waits for one input to turn, not two");
                becomes = fires.InputIndex(NodePort.NormalizeName(parameter.GetCustomAttribute<PortAttribute>()?.Name ?? parameter.Name!));
                becomesTrue = turn.Value;
                becomesAny = turn.Any;
            }
        }
        // a plain event has one overload and saved graphs give it no signature, whatever inputs it has grown
        return new NodeOverload(definition, typeArguments, fires != null ? fires.Inputs : Array.Empty<NodePort>(), outputs,
            Array.Empty<string>(), new[] { "next" }, null, false, null, null, payload, signature: typeArguments.Count == 0 ? string.Empty : null)
        {
            Fires = fires,
            Becomes = becomes,
            BecomesTrue = becomesTrue,
            BecomesAny = becomesAny,
        };
    }

    private static MethodInfo[] AwaitStarts(Type type)
        => type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly).Where(m => m.Name == "Start")
            .OrderBy(m => m.MetadataToken).ToArray();

    // a plain await may keep an old Start as a [FormerForm] beside its new one, a generic one has exactly one
    private static List<NodeOverload> BuildAwaits(NodeDefinition definition, Type type)
    {
        var starts = AwaitStarts(type);
        if (starts.Length == 0)
            throw new InvalidOperationException("an await node has a public static Start");
        var built = new List<NodeOverload>(starts.Length);
        foreach (var start in starts)
            built.Add(BuildAwait(definition, type, null, start));
        return built;
    }

    private static NodeOverload BuildAwait(NodeDefinition definition, Type type, IReadOnlyList<ScriptType>? typeArguments = null,
        MethodInfo? start = null)
    {
        var payload = PayloadOf(type, typeof(AwaitNode<>))!;
        var answers = type.GetCustomAttribute<AnswersAttribute>()?.Exits;
        if (answers == null || answers.Length == 0)
            throw new InvalidOperationException("an await node names the exits its answers run with [Answers]");
        var method = start;
        if (method == null)
        {
            var starts = AwaitStarts(type);
            if (starts.Length != 1)
                throw new InvalidOperationException("an await node has exactly one public static Start");
            method = starts[0];
        }
        if (method.IsGenericMethodDefinition || method.ReturnType != typeof(void))
            throw new InvalidOperationException("Start is not generic and gives nothing back; its answer does");

        var parameters = method.GetParameters();
        bool takesContext = parameters.Length > 0 && typeof(ScriptContextBase).IsAssignableFrom(parameters[0].ParameterType);
        int ticket = takesContext ? 1 : 0;
        var ticketType = typeof(AwaitTicket<>).MakeGenericType(payload);
        if (parameters.Length <= ticket || parameters[ticket].ParameterType != ticketType)
            throw new InvalidOperationException($"Start takes an AwaitTicket<{payload.Name}> first, after any context");

        var names = new HashSet<string>(StringComparer.Ordinal);
        var inputs = new List<NodePort>();
        for (int i = ticket + 1; i < parameters.Length; i++)
        {
            var parameter = parameters[i];
            if (parameter.IsOut || parameter.ParameterType.IsByRef)
                throw new InvalidOperationException($"parameter '{parameter.Name}' is ref or out; what comes back comes with the answer");
            var portName = parameter.GetCustomAttribute<PortAttribute>()?.Name ?? parameter.Name ?? $"arg{i}";
            var (fallback, hasDefault) = DefaultOf(parameter, portName);
            var tells = parameter.GetCustomAttribute<TellsUnwiredAttribute>();
            var setting = parameter.GetCustomAttribute<SettingAttribute>();
            inputs.Add(Port(portName, parameter.ParameterType, fallback, hasDefault, names, setting != null, tells != null, tells?.Unset, setting?.NewCards));
        }
        CheckUnwiredValues(definition, inputs, takesContext);
        var outputs = new List<NodePort>();
        foreach (var property in PayloadProperties(payload))
            outputs.Add(Port(property.Name, property.PropertyType, null, hasDefault: false, names));

        var exits = new List<string> { "next" };
        foreach (var answer in answers)
        {
            var exit = NodePort.NormalizeName(answer);
            if (exits.Contains(exit))
                throw new InvalidOperationException($"two flow ports are called '{exit}'");
            exits.Add(exit);
        }
        return new NodeOverload(definition, typeArguments ?? Array.Empty<ScriptType>(), inputs, outputs, new[] { "in" }, exits.ToArray(), method,
            takesContext, null, null, payload);
    }

    internal static PropertyInfo[] PayloadProperties(Type payload)
    {
        var properties = payload.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.GetIndexParameters().Length == 0 && p.CanRead && p.Name != "EqualityContract")
            .ToList();

        foreach (var constructor in payload.GetConstructors())
        {
            var parameters = constructor.GetParameters();
            if (parameters.Length != properties.Count || parameters.Length == 0)
                continue;
            var ordered = new PropertyInfo[parameters.Length];
            bool all = true;
            for (int i = 0; i < parameters.Length && all; i++)
            {
                var match = properties.FirstOrDefault(p => p.Name == parameters[i].Name && p.PropertyType == parameters[i].ParameterType);
                all = match != null;
                if (all)
                    ordered[i] = match!;
            }
            if (all)
                return ordered;
        }

        return properties.OrderBy(p => p.MetadataToken).ToArray();
    }

    private static NodeOverload BuildFlow(NodeDefinition definition, Type type, IReadOnlyList<ScriptType> typeArguments, int? exitCount = null)
    {
        if (type.GetConstructor(Type.EmptyTypes) == null)
            throw new InvalidOperationException("a flow node needs a public parameterless constructor");

        var node = (FlowNode)Activator.CreateInstance(type)!;
        var builder = new FlowBuilder { AskedExits = exitCount };
        node.Build(builder);
        if (builder.Shape == null)
            throw new InvalidOperationException("Build declared no shape");
        if (builder.DeclaredExits > 0 && definition.IsGeneric)
            throw new InvalidOperationException("a generic flow node cannot grow its exits; its \"sig\" is its types");
        if (exitCount != null && builder.DeclaredExits == 0)
            throw new InvalidOperationException("Build declared no run of exits to grow");
        if (exitCount == null && !definition.IsGeneric)
            definition.ExitRun = builder.DeclaredExits;
        if (builder.Shape.Kind is FlowShapeKind.Follow or FlowShapeKind.FrameDelta or FlowShapeKind.Drive)
            throw new InvalidOperationException($"{builder.Shape.Kind} belongs to a memory or drive node, not a flow node");

        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var port in builder.Inputs.Concat(builder.Outputs))
        {
            if (!names.Add(port.Name))
                throw new InvalidOperationException($"two ports are called '{port.Name}'");
        }
        // a shape takes all of its node's flow inputs or none
        int entries = builder.Shape.EntryExits?.Length ?? 0;
        if (builder.Entries.Count != entries)
            throw new InvalidOperationException(entries == 0
                ? $"{builder.Shape.Kind} takes flow by \"in\" alone; declare no flow inputs"
                : $"{builder.Shape.Kind} takes {entries} flow inputs, Build declared {builder.Entries.Count}");
        var flowIn = entries > 0 ? builder.Entries.ToArray() : new[] { "in" };
        var exits = new HashSet<string>(StringComparer.Ordinal);
        foreach (var exit in flowIn.Concat(builder.Exits))
        {
            if (!exits.Add(exit))
                throw new InvalidOperationException($"two flow ports are called '{exit}'");
        }

        return new NodeOverload(definition, typeArguments, builder.Inputs.ToArray(), builder.Outputs.ToArray(),
            flowIn, builder.Exits.ToArray(), null, false, null, builder.Shape, null,
            signature: exitCount is { } asked && asked != builder.DeclaredExits ? asked.ToString(CultureInfo.InvariantCulture) : null);
    }

    // memory and drive nodes, ports and shape come from Build like a flow nodes, no flow in or out
    private static NodeOverload BuildShaped(NodeDefinition definition, Type type, IReadOnlyList<ScriptType> typeArguments)
    {
        if (type.GetConstructor(Type.EmptyTypes) == null)
            throw new InvalidOperationException("a memory or drive node needs a public parameterless constructor");

        var builder = new FlowBuilder();
        switch (Activator.CreateInstance(type))
        {
            case MemoryNode memory:
                memory.Build(builder);
                break;
            case DriveNode drive:
                drive.Build(builder);
                break;
        }
        var shape = builder.Shape ?? throw new InvalidOperationException("Build declared no shape");
        bool fits = definition.Kind == NodeKind.Drive
            ? shape.Kind == FlowShapeKind.Drive
            : shape.Kind is FlowShapeKind.Follow or FlowShapeKind.FrameDelta;
        if (!fits)
            throw new InvalidOperationException($"a {definition.Kind} node cannot have the {shape.Kind} shape");
        if (builder.Exits.Count > 0 || builder.Entries.Count > 0)
            throw new InvalidOperationException("a memory or drive node has no flow in or out");

        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var port in builder.Inputs.Concat(builder.Outputs))
        {
            if (!names.Add(port.Name))
                throw new InvalidOperationException($"two ports are called '{port.Name}'");
        }
        return new NodeOverload(definition, typeArguments, builder.Inputs.ToArray(), builder.Outputs.ToArray(),
            Array.Empty<string>(), Array.Empty<string>(), null, false, null, shape, null);
    }

    private static bool TryCanonicalSignature(string signature, out string canonical)
    {
        canonical = string.Empty;
        var names = ScriptTypes.SplitTopLevel(signature);
        if (names == null)
            return false;
        var parts = new string[names.Length];
        for (int i = 0; i < names.Length; i++)
        {
            if (!ScriptTypes.TryGet(names[i].Trim(), out var type))
                return false;
            parts[i] = type.Name;
        }
        canonical = string.Join(",", parts);
        return true;
    }

    private static IEnumerable<Type> LoadableTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types.Where(t => t != null)!;
        }
    }
}
