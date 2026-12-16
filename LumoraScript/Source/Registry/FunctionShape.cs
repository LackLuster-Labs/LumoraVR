// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Script;

// the signature a node needs from the function handed to it, with its type parameters filled in
public static class FunctionShape
{
    public readonly record struct Slot(string Name, string Type);

    // node has to be closed over its type arguments already
    public static FunctionSignature Of(Type node)
    {
        var shape = Attribute.GetCustomAttribute(node, typeof(TakesFunctionAttribute), inherit: false) as TakesFunctionAttribute
            ?? throw new ArgumentException($"{node} takes no function");
        var open = node.IsGenericType ? node.GetGenericTypeDefinition().GetGenericArguments() : Type.EmptyTypes;
        var closed = node.IsGenericType ? node.GetGenericArguments() : Type.EmptyTypes;
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < open.Length; i++)
            names[open[i].Name] = ScriptTypes.Get(closed[i]).Name;
        return Filled(shape.Shape, names);
    }

    public static FunctionSignature Filled(string shape, IReadOnlyDictionary<string, string> types)
    {
        var (takes, gives) = Slots(shape);
        string Spell(List<Slot> slots) => string.Join(",", slots.ConvertAll(s => s.Name + ":" + (types.TryGetValue(s.Type, out var type) ? type : s.Type)));
        return FunctionSignature.TryParse(Spell(takes) + FunctionSignature.Bar + Spell(gives), out var signature, out var error)
            ? signature! : throw new ArgumentException($"'{shape}': {error}");
    }

    public static (List<Slot> Takes, List<Slot> Gives) Slots(string shape)
    {
        int bar = shape.IndexOf(FunctionSignature.Bar);
        return (Side(bar < 0 ? shape : shape[..bar]), Side(bar < 0 ? string.Empty : shape[(bar + 1)..]));
    }

    private static List<Slot> Side(string text)
    {
        var slots = new List<Slot>();
        foreach (var entry in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int colon = entry.IndexOf(':');
            slots.Add(new Slot(entry[..colon], entry[(colon + 1)..]));
        }
        return slots;
    }
}
