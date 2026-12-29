// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace Lumora.Script;

// candidates for an incoming wire, the editor checks the rest of the graph before picking one
public static class NodeOverloadInference
{
    // an old card under a former name steps through its node's forms seen the same way, by its own port names -xlinka
    public static IEnumerable<NodeOverload> ForInput(NodeRegistry registry, NodeOverload current, string input, ScriptType given)
    {
        foreach (var candidate in Candidates(registry, current, input, given))
        {
            var seen = NodeRegistry.Viewed(candidate, current.Former);
            if (seen.ConnectableInputIndex(input) is int index and >= 0 && seen.Inputs[index].Type == given && !seen.Inputs[index].IsFixed)
                yield return seen;
        }
    }

    private static IEnumerable<NodeOverload> Candidates(NodeRegistry registry, NodeOverload current, string input, ScriptType given)
    {
        if (current.Former != null)
        {
            // the real forms by the new node's names, so the input is looked up under its new name there -xlinka
            string real = input;
            foreach (var (old, now) in current.Former.Ports)
            {
                if (old == input)
                    real = now;
            }
            foreach (var candidate in Candidates(registry, current.Real, real, given))
                yield return candidate;
            yield break;
        }
        var definition = current.Definition;
        if (current.ConnectableInputIndex(input) < 0 || FunctionSignature.IsFunctionNode(definition.Kind) || definition.IsScriptCall || definition.IsScriptRun
            || definition.IsValueCall)
            yield break;

        if (!definition.IsGeneric)
        {
            foreach (var binary in definition.KnownOverloads)
            {
                if (binary.Folds != null)
                    continue;
                var candidate = binary;
                if (current.Folds != null)
                {
                    if (binary.Inputs.Count != 2 || binary.Inputs[0].Type != binary.Inputs[1].Type
                        || binary.Outputs.Count != 1 || binary.Outputs[0].Type != binary.Inputs[0].Type
                        || !registry.TryResolve(definition,
                            string.Join(",", Enumerable.Repeat(binary.Inputs[0].Type.Name, current.Inputs.Count)),
                            out candidate, out _))
                        continue;
                }
                if (candidate.ConnectableInputIndex(input) is int index and >= 0 && candidate.Inputs[index].Type == given)
                    yield return candidate;
            }
            yield break;
        }

        if (current.Method is { } method)
        {
            // open declaration keeps TKey and TValue apart even when both are float
            // untouched type arguments keep current values
            var open = definition.ClrType.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .FirstOrDefault(m => m.MetadataToken == method.MetadataToken && m.Module == method.Module);
            var parameter = open?.GetParameters().FirstOrDefault(p => !p.IsOut
                && NodePort.NormalizeName(p.GetCustomAttribute<PortAttribute>()?.Name ?? p.Name ?? "") == input);
            var inferred = new ScriptType?[definition.GenericArity];
            if (parameter == null || !Unify(parameter.ParameterType, given.ClrType, inferred) || inferred.All(t => t == null))
                yield break;
            string signature = string.Join(",", inferred.Select((t, i) => (t ?? current.TypeArguments[i]).Name));
            if (registry.TryResolve(definition, signature, out var candidate, out _)
                && candidate.ConnectableInputIndex(input) is int index and >= 0 && candidate.Inputs[index].Type == given)
                yield return candidate;
            yield break;
        }

        // relay/display and Build-declared flow/memory nodes have no Run method
        // so resolve shapes from the incoming type and its collection arguments then check the actual port
        if (definition.GenericArity == 1)
        {
            foreach (var type in Parts(given).Distinct())
            {
                if (registry.TryResolve(definition, type.Name, out var candidate, out _)
                    && candidate.ConnectableInputIndex(input) is int index and >= 0 && candidate.Inputs[index].Type == given)
                    yield return candidate;
            }
        }
    }

    // inputs before outputs, "list" says more than T when picking a type
    // null for a node that declares its ports some other way
    public static string? PortOfArgument(NodeOverload overload, int argument)
    {
        if (overload.Real.Method is not { } method || !overload.Definition.IsGeneric)
            return null;
        var open = overload.Definition.ClrType.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .FirstOrDefault(m => m.MetadataToken == method.MetadataToken && m.Module == method.Module);
        if (open == null)
            return null;
        foreach (var parameter in open.GetParameters())
        {
            if (Uses(parameter.ParameterType, argument))
                return NodePort.NormalizeName(parameter.GetCustomAttribute<PortAttribute>()?.Name ?? parameter.Name ?? string.Empty);
        }
        return Uses(open.ReturnType, argument) && overload.Outputs.Count > 0 ? overload.Outputs[0].Name : null;
    }

    private static bool Uses(Type type, int argument)
    {
        if (type.HasElementType)
            return Uses(type.GetElementType()!, argument);
        if (type.IsGenericParameter)
            return type.GenericParameterPosition == argument;
        return type.IsGenericType && type.GetGenericArguments().Any(inner => Uses(inner, argument));
    }

    private static bool Unify(Type pattern, Type given, ScriptType?[] arguments)
    {
        if (pattern.IsGenericParameter)
        {
            int index = pattern.GenericParameterPosition;
            if (index >= arguments.Length || !ScriptTypes.TryGet(given, out var type))
                return false;
            if (arguments[index] != null && arguments[index] != type)
                return false;
            arguments[index] = type;
            return true;
        }
        if (!pattern.ContainsGenericParameters)
            return pattern == given;
        if (!pattern.IsGenericType || !given.IsGenericType || pattern.GetGenericTypeDefinition() != given.GetGenericTypeDefinition())
            return false;
        var patterns = pattern.GetGenericArguments();
        var types = given.GetGenericArguments();
        for (int i = 0; i < patterns.Length; i++)
        {
            if (!Unify(patterns[i], types[i], arguments))
                return false;
        }
        return true;
    }

    private static IEnumerable<ScriptType> Parts(ScriptType type)
    {
        yield return type;
        foreach (var argument in type.Arguments)
            foreach (var part in Parts(argument))
                yield return part;
    }
}
