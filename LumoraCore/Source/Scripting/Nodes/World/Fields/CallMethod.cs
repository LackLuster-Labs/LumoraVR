// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using Lumora.Core.Components;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// invoke only inspector-exposed methods with text arguments through the button parser
// writes retain graph authority - xlinka
[Node("World/Components/Press Method Button", Capability.WorldWrite, Hidden = true, Description = "Presses one of a component's inspector buttons by its method name, arguments read as text like the button's own boxes. Call Method replaced it, with typed arguments and a result.",
    Keywords = "invoke, run function, call function, press button, inspector button, trigger, regenerate, rebake, rebuild")]
public sealed class CallMethod : ActionNode
{
    public static void Run(ScriptContext ctx, Component? component, string? method)
        => Call(ctx, component, method, Array.Empty<string>());

    public static void Run(ScriptContext ctx, Component? component, string? method, float argument)
        => Call(ctx, component, method, new[] { argument.ToString("R", CultureInfo.InvariantCulture) });

    public static void Run(ScriptContext ctx, Component? component, string? method, double argument)
        => Call(ctx, component, method, new[] { argument.ToString("R", CultureInfo.InvariantCulture) });

    public static void Run(ScriptContext ctx, Component? component, string? method, int argument)
        => Call(ctx, component, method, new[] { argument.ToString(CultureInfo.InvariantCulture) });

    public static void Run(ScriptContext ctx, Component? component, string? method, long argument)
        => Call(ctx, component, method, new[] { argument.ToString(CultureInfo.InvariantCulture) });

    public static void Run(ScriptContext ctx, Component? component, string? method, bool argument)
        => Call(ctx, component, method, new[] { argument ? "True" : "False" });

    // also how a choice goes in, by its name
    public static void Run(ScriptContext ctx, Component? component, string? method, string? argument)
        => Call(ctx, component, method, new[] { argument ?? "" });

    // one entry per box in order, for a button that takes more than one
    public static void Run(ScriptContext ctx, Component? component, string? method, ScriptList<string>? arguments)
        => Call(ctx, component, method, arguments?.Items ?? Array.Empty<string>());

    private static void Call(ScriptContext ctx, Component? component, string? method, IReadOnlyList<string> arguments)
    {
        if (!ScriptReads.Reached(ctx, component))
            return;
        if (string.IsNullOrEmpty(method))
        {
            ctx.Fail("no method");
            return;
        }
        var overloads = ScriptComponents.Methods(component!, method);
        if (overloads.Length == 0)
        {
            ctx.Fail($"{ScriptComponents.TypeName(component!)} has no button '{method}' a graph may press");
            return;
        }
        MethodInfo? found = null;
        foreach (var candidate in overloads)
        {
            if (candidate.GetParameters().Length == arguments.Count)
            {
                found = candidate;
                break;
            }
        }
        if (found == null)
        {
            int wants = overloads[0].GetParameters().Length;
            ctx.Fail($"{method} takes {wants} argument{(wants == 1 ? "" : "s")}, {arguments.Count} given");
            return;
        }

        var parameters = found.GetParameters();
        var values = new object?[parameters.Length];
        for (int i = 0; i < parameters.Length; i++)
        {
            if (!InspectorMethodArgument.TryParse(arguments[i], parameters[i].ParameterType, out values[i]))
            {
                ctx.Fail($"'{arguments[i]}' is not a {parameters[i].ParameterType.Name} for {parameters[i].Name}");
                return;
            }
        }

        ScriptWrites.Check(ctx, component!.Enabled);
        try
        {
            found.Invoke(component, values);
        }
        catch (TargetInvocationException wrapped) when (wrapped.InnerException is UnauthorizedAccessException refusal)
        {
            throw refusal;
        }
        catch (TargetInvocationException wrapped)
        {
            ctx.Fail($"{method} stopped part way: {wrapped.InnerException?.Message ?? wrapped.Message}");
        }
    }
}
