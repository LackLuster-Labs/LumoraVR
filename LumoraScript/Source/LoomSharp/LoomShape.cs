// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Script.LoomSharp;

// a saved node as the registry reads it, resolved the way the compiler does so the printer and the reader agree on
// its ports. null from Resolve means the node is written out whole
internal sealed class LoomShape
{
    public NodeOverload Overload { get; }
    public NodeDefinition Definition => Overload.Definition;
    public NodeKind Kind => Definition.Kind;

    // inputs a call names by position: not settings, not ones an old card never had
    public IReadOnlyList<NodePort> Positional { get; }

    public string? Entry => Overload.FlowInputs.Count > 0 ? Overload.FlowInputs[0] : null;

    // the exit the next statement hangs off, next, completed or then
    public string? Continuation { get; }

    public bool HasFlow => Overload.FlowInputs.Count > 0 || Overload.FlowOutputs.Count > 0;

    public IReadOnlyList<string> Exits => Overload.FlowOutputs;

    private LoomShape(NodeOverload overload)
    {
        Overload = overload;
        var positional = new List<NodePort>();
        foreach (var port in overload.Inputs)
        {
            if (!port.IsSetting && !port.IsFixed)
                positional.Add(port);
        }
        Positional = positional;
        foreach (var exit in overload.FlowOutputs)
        {
            if (exit is "next" or "completed" or "then")
            {
                Continuation = exit;
                break;
            }
        }
    }

    public static LoomShape? Resolve(NodeRegistry registry, string type, string? signature, int version)
    {
        if (!registry.TryGetDefinition(type, out var definition) || definition.Version != version)
            return null;
        if (!registry.TryResolveSaved(definition, type, string.IsNullOrEmpty(signature) ? null : signature, out var overload, out _))
            return null;
        return new LoomShape(overload);
    }

    public int InputIndex(string port) => Overload.InputIndex(port);

    public bool HasExit(string exit)
    {
        foreach (var name in Overload.FlowOutputs)
        {
            if (name == exit)
                return true;
        }
        return false;
    }

    // the value key that names another node by id, var on a write and fn on a Return or a call
    public string? PointerKey => Kind == NodeKind.WriteVariable ? "var"
        : FunctionSignature.FollowsFunction(Kind) ? "fn" : null;

    public static string? KeywordClass(string keyword) => keyword switch
    {
        "if" => "If",
        "while" => "While",
        "repeat" => "For",
        "for" => "RangeLoop",
        "foreach" => "ForEachItem",
        "sequence" => "Sequence",
        "waiting" => "WaitingSequence",
        "pulse" => "Pulse",
        _ => null,
    };

    public static string? KeywordOf(string type) => type switch
    {
        "If" => "if",
        "While" => "while",
        "For" => "repeat",
        "RangeLoop" => "for",
        "ForEachItem" => "foreach",
        "Sequence" => "sequence",
        "WaitingSequence" => "waiting",
        "Pulse" => "pulse",
        _ => null,
    };

    // the exits a keyword form spells, in the order the node has them
    public bool FitsKeyword(string keyword)
    {
        var inputs = Overload.FlowInputs;
        var exits = Overload.FlowOutputs;
        if (inputs.Count != 1 || inputs[0] != "in")
            return false;
        switch (keyword)
        {
            case "if":
                return exits.Count == 2 && exits[0] == "true" && exits[1] == "false";
            case "while":
            case "repeat":
            case "for":
            case "foreach":
                return exits.Count == 2 && exits[0] == "body" && exits[1] == "completed";
            case "sequence":
            case "waiting":
                for (int i = 0; i < exits.Count; i++)
                {
                    if (exits[i] != "out" + i.ToString(System.Globalization.CultureInfo.InvariantCulture))
                        return false;
                }
                return exits.Count > 0;
            case "pulse":
                return exits.Count == 1 && exits[0] == "next" && Overload.Inputs.Count == 0;
        }
        return false;
    }

    // a sequence's "sig" for n steps, none at the declared length
    public static string? StepsSignature(NodeRegistry registry, string type, int steps)
    {
        if (!registry.TryGetDefinition(type, out var definition) || !definition.GrowsExits)
            return null;
        return steps == definition.ExitRun ? null : steps.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }
}
