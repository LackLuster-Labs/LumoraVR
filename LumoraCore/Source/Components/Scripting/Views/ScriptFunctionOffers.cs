// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Scripting;

namespace Lumora.Core.Components.Scripting;

// compares every call with the Function it points at while the cards are out. ports that differ get a note and a button
// that takes the Functions ports over, all before the graph runs - xlinka
internal sealed class ScriptFunctionOffers
{
    private const double LookSeconds = 0.3;

    public readonly record struct Offer(ScriptGraphNode? Function, string Note);

    private static readonly Offer None = new(null, string.Empty);

    private readonly Dictionary<ScriptGraphNode, (Offer Offer, double At, int Edit)> _known = new();

    public Offer Of(ScriptGraphNode node, double now)
    {
        if (node.ShaderSpace != null || node.Overload?.Definition is not { } definition
            || !definition.IsValueCall && !definition.IsScriptRun && !definition.IsScriptCall && definition.TakesFunction == null
                && definition.ClrType != typeof(FunctionValue))
            return None;
        if (_known.TryGetValue(node, out var last) && now - last.At < LookSeconds && last.Edit == node.EditVersion)
            return last.Offer;
        var offer = Look(node);
        _known[node] = (offer, now, node.EditVersion);
        return offer;
    }

    public void Forget(ScriptGraphNode node) => _known.Remove(node);

    private static Offer Look(ScriptGraphNode node)
    {
        if (ScriptGraphEditing.KnownFunction(node) is not { } function)
            return new Offer(null, ScriptGraphEditing.LostFunction(node));
        string problem = ScriptGraphEditing.ShapeProblem(node, function);
        return problem.Length > 0 ? new Offer(function, problem) : None;
    }
}
