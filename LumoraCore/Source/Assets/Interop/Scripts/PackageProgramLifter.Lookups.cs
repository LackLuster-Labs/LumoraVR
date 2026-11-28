// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Lumora.Core.Assets.Interop.Scripts;

// compiled type-id lookup loops lower to graph tag lookups including base-class matches - xlinka
public sealed partial class PackageProgramLifter
{
    private static readonly Regex Fetch = new(@"^UnityEngine(Component|GameObject|Transform)\.__GetComponents(InParent|InChildren)?__SystemType(_SystemBoolean)?__UnityEngineComponentArray$", RegexOptions.Compiled);

    private const string BaseStub = "LiftedBase";

    // the base class standing for a class known only by its number
    public static string BaseName(long id) => BaseStub + unchecked((ulong)id).ToString("X16", CultureInfo.InvariantCulture);

    private IReadOnlyDictionary<long, string>? _classes;

    private readonly Dictionary<Function, List<Statement>> _replaced = new();

    private sealed class Lookup
    {
        public Step? Fetch;
        public string Kind = string.Empty;
        public long Id;
        public bool Family;
        public uint Result;
        public bool Plural;
    }

    private void FindLookups()
    {
        var shapes = new Dictionary<Function, Lookup>();
        foreach (var function in _functions.Values)
        {
            if (function.Problem == null && function.Entry != null && LookupOf(function) is { } lookup)
                shapes[function] = lookup;
        }
        foreach (var (function, lookup) in shapes)
        {
            if (lookup.Fetch != null)
                Replace(function, lookup.Fetch, lookup);
        }
        // a lookup handed the behaviours already fetched, by a method that does only that fetch and the call: the
        // fetch maybe passed on through a slot first, what was found maybe passed on into a slot of its own after
        foreach (var function in _functions.Values)
        {
            if (_replaced.ContainsKey(function) || function.Problem != null)
                continue;
            var steps = function.Order.SelectMany(b => b.Steps).ToList();
            if (steps.Count is < 2 or > 4 || steps[0].Kind != StepKind.Extern || !Fetch.IsMatch(steps[0].Signature) || steps[0].Args.Length == 0)
                continue;
            int at = 1;
            if (steps[at].Kind == StepKind.Copy && steps[at].Src == steps[0].Args[^1])
                at++;
            if (at >= steps.Count || steps[at].Kind != StepKind.Call || !_functions.TryGetValue(steps[at].Callee, out var callee)
                || !shapes.TryGetValue(callee, out var inner) || inner.Fetch != null)
                continue;
            at++;
            Step? passOn = null;
            if (at < steps.Count && steps[at].Kind == StepKind.Copy && steps[at].Src == inner.Result && _fields.Contains(steps[at].Dst))
                passOn = steps[at++];
            if (at != steps.Count)
                continue;
            Replace(function, steps[0], inner);
            if (passOn != null)
                _replaced[function].Add(new Line(Name(passOn.Dst) + " = " + Name(inner.Result) + ";"));
        }
    }

    private Lookup? LookupOf(Function function)
    {
        var lookup = new Lookup();
        string? key = null;
        var ids = new HashSet<long>();
        var outputs = new HashSet<uint>();
        foreach (var block in function.Order)
        {
            foreach (var step in block.Steps)
            {
                if (step.Kind == StepKind.Call)
                    return null;
                foreach (uint slot in StepSlots(step))
                {
                    if (_program.Slot(slot) is { Type: "System.Int64", Value: { Kind: PackageProgramValueKind.Integer } held } && !_written.Contains(slot))
                        ids.Add(held.Integer);
                }
                if (step.Kind == StepKind.Extern && Fetch.IsMatch(step.Signature) && step.Args.Length >= 3
                    && _program.Slot(step.Args[1])?.Value is { Kind: PackageProgramValueKind.Type, Text: "VRC.Udon.UdonBehaviour" })
                {
                    if (lookup.Fetch != null)
                        return null;
                    lookup.Fetch = step;
                }
                if (step.Kind == StepKind.Extern && step.Signature.StartsWith("VRCUdonCommonInterfacesIUdonEventReceiver.__GetProgramVariable", StringComparison.Ordinal)
                    && step.Args.Length >= 2 && _program.Slot(step.Args[1])?.Value is { Kind: PackageProgramValueKind.String, Text: "__refl_typeid" or "__refl_typeids" } named)
                    key ??= named.Text;
                foreach (uint w in Access(step).Writes)
                {
                    if (_fields.Contains(w) && _program.Slot(w)?.Name is { } name && Regex.IsMatch(name, @"^__\d+__intnlparam$"))
                        outputs.Add(w);
                }
            }
        }
        if (key == null || ids.Count != 1 || outputs.Count != 1)
            return null;
        lookup.Id = ids.First();
        lookup.Family = key == "__refl_typeids";
        lookup.Result = outputs.First();
        lookup.Plural = SlotType(lookup.Result).EndsWith("[]", StringComparison.Ordinal);
        return lookup;
    }

    private void Replace(Function function, Step fetch, Lookup lookup)
    {
        var where = Fetch.Match(fetch.Signature).Groups[2].Value;
        var method = (lookup.Plural ? "GetComponents" : "GetComponent") + where;
        var type = lookup.Family ? BaseName(lookup.Id) : _classes?.GetValueOrDefault(lookup.Id) ?? BaseName(lookup.Id);
        var receiver = Read(fetch.Args[0]).Text;
        _replaced[function] = new List<Statement> { new Line(Name(lookup.Result) + " = " + Wrap(receiver) + "." + method + "<" + type + ">();") };
        _result.Lookups++;
    }

    // infer by-name fields only when every declaration holds a supported object reference - xlinka
    public static Dictionary<string, string> FieldTypes(IEnumerable<PackageProgram> programs)
    {
        var types = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var program in programs)
        {
            foreach (var slot in program.ByName.Values)
            {
                if (!slot.Exported || slot.Name == null || slot.Type.Length == 0)
                    continue;
                bool held = slot.Type is "VRC.Udon.UdonBehaviour" or "UnityEngine.GameObject" or "UnityEngine.Transform" or "UnityEngine.Component";
                if (!held)
                    types[slot.Name] = null;
                else if (!types.TryGetValue(slot.Name, out var had))
                    types[slot.Name] = slot.Type;
                else if (had != null && had != "VRC.Udon.UdonBehaviour" && slot.Type == "VRC.Udon.UdonBehaviour")
                    types[slot.Name] = slot.Type;
            }
        }
        var known = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, type) in types)
        {
            if (type != null)
                known[name] = type;
        }
        return known;
    }

    private IReadOnlyDictionary<string, string>? _fieldTypes;

    // the stand-in base classes a class's own chain of numbers asks for: each derives from the next, the last from the
    // behaviour base
    public static IEnumerable<(string Name, string Base)> BaseChain(PackageProgram program)
    {
        if (!program.ByName.TryGetValue("__refl_typeids", out var slot) || slot.Value.Kind != PackageProgramValueKind.Array)
            yield break;
        var ids = slot.Value.Items.Where(i => i.Kind == PackageProgramValueKind.Integer).Select(i => i.Integer).ToList();
        for (int i = 1; i < ids.Count; i++)
            yield return (BaseName(ids[i]), i + 1 < ids.Count ? BaseName(ids[i + 1]) : PackageScriptProgram.BehaviourBase);
    }

    // the stand-in base classes as one script text, each declared once
    public static string BaseText(IEnumerable<(string Name, string Base)> chain)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var text = new System.Text.StringBuilder("// the base classes lifted programs name only by number\n");
        foreach (var (name, parent) in chain)
        {
            if (seen.Add(name))
                text.Append("public abstract class ").Append(name).Append(" : ").Append(parent).Append("\n{\n}\n");
        }
        return text.ToString();
    }

    private string ClassBase()
    {
        foreach (var (name, _) in BaseChain(_program))
            return name;
        return PackageScriptProgram.BehaviourBase;
    }
}
