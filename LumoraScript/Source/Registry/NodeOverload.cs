// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using Lumora.Wasm;

namespace Lumora.Script;

public sealed class NodeOverload
{
    public NodeDefinition Definition { get; }
    public IReadOnlyList<ScriptType> TypeArguments { get; }
    // includes settings. order is part of the saved signature and ABI
    public PortList Inputs { get; }
    public PortList Outputs { get; }
    public IReadOnlyList<string> FlowInputs { get; }
    public IReadOnlyList<string> FlowOutputs { get; }
    public MethodInfo? Method { get; }
    // a [FormerForm] one still resolves for saved graphs but KnownOverloads leaves it out
    public bool IsFormer { get; }
    public bool TakesContext { get; }
    public byte? InlineOpcode { get; }

    // written inline by the node's [WasmBody] writer, not called
    public Action<WasmBodyWriter>? InlineBody { get; private init; }

    public FlowShape? Shape { get; }
    public Type? PayloadType { get; }

    public NodeOverload? Folds { get; }

    // the other node's inline pair every input but the last folds through first, see VariadicAttribute.FoldsThrough
    public NodeOverload? FoldsThrough { get; }

    // an old card's look at this node under a [FormerName] with Ports or Values: its own port names, the inputs it
    // never had fixed. same method, same import, same "sig", so anything stepping its form steps the real one -xlinka
    public NodeOverload? ViewOf { get; }
    public NodeFormerName? Former { get; }

    // event Fires overload, called with this overload's inputs before its flow, decides whether it runs on this machine
    public NodeOverload? Fires { get; internal init; }

    // event's [Becomes] input and the value it waits for, -1 for events that fire as they arrive
    public int Becomes { get; internal init; } = -1;
    public bool BecomesTrue { get; internal init; }

    // [Becomes] with no value = any change of the input counts, any type
    public bool BecomesAny { get; internal init; }

    public PickKind Pick { get; internal init; }

    // what a graph writes in "sig" to pick this overload, type arguments for a generic node, spelled-out ports for a
    // function node
    // a flow nodes exit count when it differs from the declared run, input types otherwise
    public string Signature { get; }

    public FunctionSignature? FunctionSignature { get; }

    public string ImportName { get; }
    public WasmFuncType? ImportType { get; }

    // the import takes one more i32 after the inputs, bit n set when this call site left input n unwired, for the
    // [TellsUnwired] value inputs since a value has no empty handle that could say so
    public bool PassesUnwired { get; }

    private NodeInvoker? _invoker;
    private Delegate? _direct;
    private int _directMade;

    // host fuel per node import call, the linker's default
    public const int HostFuel = 10;

    private NodeOverload(NodeOverload binary, IReadOnlyList<NodePort> inputs, NodeOverload? through)
    {
        Definition = binary.Definition;
        TypeArguments = binary.TypeArguments;
        Inputs = inputs as PortList ?? new PortList(inputs);
        Outputs = binary.Outputs;
        FlowInputs = binary.FlowInputs;
        FlowOutputs = binary.FlowOutputs;
        Method = binary.Method;
        IsFormer = binary.IsFormer;
        TakesContext = binary.TakesContext;
        InlineOpcode = binary.InlineOpcode;
        Folds = binary;
        FoldsThrough = through;
        Signature = string.Join(",", Inputs.Select(i => i.Type.Name));
        ImportName = binary.ImportName;
        ImportType = binary.ImportType;
        PassesUnwired = binary.PassesUnwired;
    }

    private NodeOverload(NodeOverload real, NodeFormerName former, PortList inputs, PortList outputs, IReadOnlyList<string> flowInputs,
        IReadOnlyList<string> flowOutputs, NodeOverload? fires)
    {
        ViewOf = real;
        Former = former;
        Definition = real.Definition;
        TypeArguments = real.TypeArguments;
        Inputs = inputs;
        Outputs = outputs;
        FlowInputs = flowInputs;
        FlowOutputs = flowOutputs;
        Method = real.Method;
        IsFormer = real.IsFormer;
        TakesContext = real.TakesContext;
        InlineOpcode = real.InlineOpcode;
        InlineBody = real.InlineBody;
        Shape = real.Shape;
        PayloadType = real.PayloadType;
        Folds = real.Folds;
        FoldsThrough = real.FoldsThrough;
        Fires = fires;
        Becomes = real.Becomes;
        BecomesTrue = real.BecomesTrue;
        BecomesAny = real.BecomesAny;
        Pick = real.Pick;
        Signature = real.Signature;
        FunctionSignature = real.FunctionSignature;
        ImportName = real.ImportName;
        ImportType = real.ImportType;
        PassesUnwired = real.PassesUnwired;
    }

    internal static NodeOverload View(NodeOverload real, NodeFormerName former, PortList inputs, PortList outputs,
        IReadOnlyList<string> flowInputs, IReadOnlyList<string> flowOutputs, NodeOverload? fires)
        => new(real, former, inputs, outputs, flowInputs, flowOutputs, fires);

    // the overload a card actually runs, itself unless it is a former name's view -xlinka
    public NodeOverload Real => ViewOf ?? this;

    // extra inputs keep lettering on from the pair, a, b, then c, d, e
    internal static NodeOverload Fold(NodeOverload binary, int count, NodeOverload? through = null)
    {
        var inputs = new List<NodePort>(binary.Inputs);
        var first = binary.Inputs[0];
        bool lettered = binary.Inputs[0].Name == "a" && binary.Inputs[1].Name == "b";
        for (int i = 2; i < count; i++)
        {
            var name = lettered ? ((char)('a' + i)).ToString() : $"{binary.Inputs[1].Name}{i}";
            inputs.Add(new NodePort(name, first.Type, first.Default, first.HasDefault, first.IsSetting));
        }
        return new NodeOverload(binary, inputs, through);
    }

    internal NodeOverload(NodeDefinition definition, IReadOnlyList<ScriptType> typeArguments, IReadOnlyList<NodePort> inputs,
        IReadOnlyList<NodePort> outputs, IReadOnlyList<string> flowInputs, IReadOnlyList<string> flowOutputs,
        MethodInfo? method, bool takesContext, byte? inlineOpcode, FlowShape? shape, Type? payloadType,
        Action<WasmBodyWriter>? inlineBody = null, FunctionSignature? function = null, string? signature = null)
    {
        InlineBody = inlineBody;
        FunctionSignature = function;
        Definition = definition;
        TypeArguments = typeArguments;
        Inputs = inputs as PortList ?? new PortList(inputs);
        Outputs = outputs as PortList ?? new PortList(outputs);
        FlowInputs = flowInputs;
        FlowOutputs = flowOutputs;
        Method = method;
        IsFormer = method?.IsDefined(typeof(FormerFormAttribute), false) == true;
        TakesContext = takesContext;
        InlineOpcode = inlineOpcode;
        Shape = shape;
        PayloadType = payloadType;

        var inputTypes = new string[inputs.Count];
        for (int i = 0; i < inputs.Count; i++)
            inputTypes[i] = inputs[i].Type.Name;

        var typeArgs = new string[typeArguments.Count];
        for (int i = 0; i < typeArguments.Count; i++)
            typeArgs[i] = typeArguments[i].Name;

        Signature = signature ?? function?.Canonical ?? (definition.IsGeneric ? string.Join(",", typeArgs) : string.Join(",", inputTypes));
        ImportName = definition.IsGeneric
            ? $"{definition.Name}<{string.Join(",", typeArgs)}>({string.Join(",", inputTypes)})"
            : $"{definition.Name}({string.Join(",", inputTypes)})";

        PassesUnwired = inputs.Any(p => p.TellsUnwired && !p.Type.IsHandle);
        // an awaits Start takes its await number before the inputs and returns nothing, outputs arrive with the answer
        if (IsHostCall)
        {
            var lanes = LanesOf(inputs);
            if (PassesUnwired)
                lanes = lanes.Append(WasmValueType.I32).ToArray();
            ImportType = definition.Kind == NodeKind.Await
                ? new WasmFuncType(new[] { WasmValueType.I32 }.Concat(lanes).ToArray(), Array.Empty<WasmValueType>())
                : new WasmFuncType(lanes, LanesOf(outputs));
        }
    }

    public bool IsHostCall => Method != null && InlineOpcode == null && InlineBody == null;

    // built once on first use from any thread, a compile on a worker builds the ones its graph links
    public NodeInvoker Invoker => ViewOf?.Invoker ?? Folds?.Invoker ?? LazyInitializer.EnsureInitialized(ref _invoker, () => new NodeInvoker(this));

    // direct native lane call for a pure numeric overload, null otherwise. built once
    internal Delegate? DirectLanes
    {
        get
        {
            if (ViewOf != null)
                return ViewOf.DirectLanes;
            if (Volatile.Read(ref _directMade) == 0)
            {
                var made = NodeInvoker.DirectLanes(this);
                Interlocked.CompareExchange(ref _direct, made, null);
                Volatile.Write(ref _directMade, 1);
            }
            return _direct;
        }
    }

    public int InputIndex(string name)
    {
        for (int i = 0; i < Inputs.Count; i++)
        {
            if (Inputs[i].Name == name)
                return i;
        }
        return -1;
    }

    public int OutputIndex(string name)
    {
        for (int i = 0; i < Outputs.Count; i++)
        {
            if (Outputs[i].Name == name)
                return i;
        }
        return -1;
    }

    // only parameters that can take a data wire. InputIndex also finds editable settings and fixed inputs
    public int ConnectableInputIndex(string name)
    {
        int index = InputIndex(name);
        return index >= 0 && !Inputs[index].IsSetting && !Inputs[index].IsFixed ? index : -1;
    }

    public override string ToString() => ImportName;

    private static WasmValueType[] LanesOf(IReadOnlyList<NodePort> ports)
    {
        var lanes = new List<WasmValueType>();
        foreach (var port in ports)
            lanes.AddRange(port.Type.Lanes);
        return lanes.ToArray();
    }
}
