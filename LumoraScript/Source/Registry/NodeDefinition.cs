// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Script;

public sealed class NodeDefinition
{
    public string Name { get; }
    public string Path { get; }
    public string Description { get; }
    public NodeKind Kind { get; }
    public Capability Capability { get; }
    public int Version { get; }
    public Type ClrType { get; }
    public int GenericArity { get; }
    public IReadOnlyList<string> FormerNames { get; internal set; }

    public IReadOnlyList<string> Keywords { get; }

    // retired, see NodeAttribute.Hidden. nothing that offers nodes lists it -xlinka
    public bool Hidden { get; internal set; }

    // event that may name the object it listens to, see SourcedEventAttribute
    public bool TakesSource { get; }

    // script type the source binds as, for events that take one
    public string SourceType { get; } = "slot";

    // event the host raises on a clock, every "seconds"
    public bool TakesInterval { get; }

    // event a user fires by hand, see ActedEventAttribute
    public bool IsActed { get; }

    // an acted event the user meant, not one triggered by moving around
    public bool IsChosen { get; }

    // Call Script Function = an await whose ports come from its own "sig" like a function node
    public bool IsScriptCall { get; }

    // Call Method and Call Method And Wait = an action or an await whose ports after the component and method come from
    // its own "sig" like a Function's
    public bool IsMethodCall { get; }

    // Run Script Function = an action whose ports after the target and function name come from its own "sig", answered
    // in the call
    public bool IsScriptRun { get; }

    // Call Function Value = Run Script Function with the target and name in one function value
    public bool IsValueCall { get; }

    // calls the function handed to its "function" input, see TakesFunctionAttribute. null for one that does not
    public TakesFunctionAttribute? TakesFunction { get; }

    // ports typed in "sig" as a FunctionSignature on the card, a Function, Call Script Function, Run Script Function,
    // Call Function Value or a method call
    public bool HasPorts => Kind == NodeKind.Function || IsScriptCall || IsScriptRun || IsMethodCall || IsValueCall;

    // event whose flow its sender may wait on, see WaitedOnAttribute
    public bool IsWaitedOn { get; }

    // action whose next waits for what it set off while this bool setting is on, see WaitsForAttribute. null for none
    public string? WaitsFor { get; }

    // max inputs a variadic node's two-input overloads stretch to, 0 for non-variadic
    public int MaxInputs { get; }

    // see VariadicAttribute.FoldsThrough, null for a node whose pair just repeats
    public Type? FoldsThrough { get; }

    // first input picks which of the others gets worked out, see PicksAttribute
    // MaxPicks is how many it can pick from when it grows, 0 when it doesnt
    public bool Picks { get; }
    public int MaxPicks { get; }

    // set once its first overload is built, "sig" names no count at that length
    public int PickRun { get; internal set; }

    public bool GrowsPicks => MaxPicks > 0;

    public Evaluation Evaluation { get; }

    public bool IsVariadic => MaxInputs > 2;

    public int ExitRun { get; internal set; }

    public bool GrowsExits => ExitRun > 0;

    // a repeating run of inputs, see RepeatsAttribute. RepeatRun is the count the Run declares, 0 when it doesnt repeat
    public int RepeatGroup { get; }
    public int MinRepeats { get; }
    public int MaxRepeats { get; }
    public int RepeatRun { get; internal set; }
    internal string? RepeatDefaults { get; }

    public bool GrowsRepeats => RepeatRun > 0;

    // starting overload for a card picked from the browser when [Preferred] marks one
    // graphs saved without "sig" still open as the first declared
    public NodeOverload? Preferred { get; internal set; }

    internal readonly List<NodeOverload> Overloads = new();
    internal readonly Dictionary<string, NodeOverload> Closed = new(StringComparer.Ordinal);

    // keyed by signature. kept apart from Closed which is a graphs own ports, not choices to step through
    internal readonly Dictionary<string, NodeOverload> Shaped = new(StringComparer.Ordinal);

    // former names that took, and the views old cards under them read through -xlinka
    internal readonly Dictionary<string, NodeFormerName> Formers = new(StringComparer.Ordinal);
    internal readonly Dictionary<(NodeFormerName, NodeOverload), NodeOverload> Views = new();
    internal readonly object Lock = new();

    // what an old card saved under that name means here, null for the node's own name or one it never had -xlinka
    public NodeFormerName? FormerNamed(string? name)
        => name != null && Formers.TryGetValue(name, out var former) ? former : null;

    internal NodeDefinition(string name, string path, NodeKind kind, Capability capability, int version, Type clrType,
        IReadOnlyList<string> formerNames, string description, string? keywords = null)
    {
        Name = name;
        Path = path;
        Description = description?.Trim() ?? string.Empty;
        Keywords = string.IsNullOrWhiteSpace(keywords)
            ? Array.Empty<string>()
            : keywords.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Kind = kind;
        Capability = capability;
        Version = version;
        ClrType = clrType;
        GenericArity = clrType.IsGenericTypeDefinition ? clrType.GetGenericArguments().Length : 0;
        FormerNames = formerNames;
        TakesSource = kind == NodeKind.Event && Attribute.IsDefined(clrType, typeof(SourcedEventAttribute), inherit: false);
        if (TakesSource && clrType.GetCustomAttributes(typeof(SourcedEventAttribute), false) is [SourcedEventAttribute sourced, ..])
            SourceType = sourced.SourceType;
        TakesInterval = kind == NodeKind.Event && Attribute.IsDefined(clrType, typeof(TimedEventAttribute), inherit: false);
        IsScriptCall = clrType == typeof(CallScriptFunction);
        IsMethodCall = clrType == typeof(CallComponentMethod) || clrType == typeof(AwaitComponentMethod);
        IsScriptRun = clrType == typeof(RunScriptFunction);
        IsValueCall = clrType == typeof(CallFunctionValue);
        if (kind == NodeKind.Action && clrType.GetCustomAttributes(typeof(TakesFunctionAttribute), false) is [TakesFunctionAttribute takes, ..])
            TakesFunction = takes;
        IsActed = kind == NodeKind.Event && Attribute.IsDefined(clrType, typeof(ActedEventAttribute), inherit: false);
        IsChosen = IsActed && clrType.GetCustomAttributes(typeof(ActedEventAttribute), false) is [ActedEventAttribute { InPassing: false }, ..];
        IsWaitedOn = kind == NodeKind.Event && Attribute.IsDefined(clrType, typeof(WaitedOnAttribute), inherit: false);
        if (kind == NodeKind.Action && clrType.GetCustomAttributes(typeof(WaitsForAttribute), false) is [WaitsForAttribute waits, ..])
            WaitsFor = waits.Setting;
        if (kind == NodeKind.Value && clrType.GetCustomAttributes(typeof(VariadicAttribute), false) is [VariadicAttribute variadic, ..])
        {
            MaxInputs = variadic.MaxInputs;
            FoldsThrough = variadic.FoldsThrough;
        }
        if (clrType.GetCustomAttributes(typeof(PicksAttribute), false) is [PicksAttribute picks, ..])
        {
            if (kind != NodeKind.Value)
                throw new InvalidOperationException("[Picks] is for a ValueNode");
            Picks = true;
            MaxPicks = picks.Grows <= 0 ? 0 : Math.Clamp(picks.Grows, 2, VariadicAttribute.Limit);
        }
        if (clrType.GetCustomAttributes(typeof(RepeatsAttribute), false) is [RepeatsAttribute repeats, ..])
        {
            if (kind != NodeKind.Value || clrType.IsGenericTypeDefinition)
                throw new InvalidOperationException("[Repeats] is for a non-generic ValueNode");
            RepeatGroup = Math.Clamp(repeats.Group, 1, 8);
            MaxRepeats = Math.Clamp(repeats.Max, 1, RepeatsAttribute.Limit);
            MinRepeats = Math.Clamp(repeats.Min, 1, MaxRepeats);
            RepeatDefaults = repeats.Defaults;
        }
        var declared = clrType.GetCustomAttributes(typeof(EvaluatesAttribute), false) is [EvaluatesAttribute evaluates, ..] ? evaluates.Evaluation : (Evaluation?)null;
        if (declared != null && (kind != NodeKind.Read || declared is not (Evaluation.Fixed or Evaluation.Tree or Evaluation.Field or Evaluation.Changing or Evaluation.Held)))
            throw new InvalidOperationException("[Evaluates] says Fixed, Tree, Field, Changing or Held, on a ReadNode");
        Evaluation = kind switch
        {
            NodeKind.Value => Evaluation.Pure,
            NodeKind.Read => declared ?? Evaluation.Changing,
            NodeKind.Event => Evaluation.Event,
            NodeKind.Action => Evaluation.Action,
            _ => Evaluation.Shaped,
        };
    }

    public bool IsGeneric => GenericArity > 0;

    // the ones a card can be put on, former forms only ever come back from a save
    public IReadOnlyList<NodeOverload> KnownOverloads
    {
        get
        {
            lock (Lock)
            {
                var all = new List<NodeOverload>(Overloads.Count);
                foreach (var overload in Overloads)
                {
                    if (!overload.IsFormer)
                        all.Add(overload);
                }
                all.AddRange(Closed.Values);
                return all;
            }
        }
    }

    public bool HasFormerForms
    {
        get
        {
            lock (Lock)
                return Overloads.Exists(o => o.IsFormer);
        }
    }

    public override string ToString() => $"{Name} ({Path})";
}
