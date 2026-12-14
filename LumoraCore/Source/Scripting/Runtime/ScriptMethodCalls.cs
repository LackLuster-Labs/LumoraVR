// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// expose only public instance SyncMethods on inspectable types, excluding InspectorOnly and unsupported types
// writes use the graph's permission scope, including after awaits - xlinka
internal static class ScriptMethodCalls
{
    private static readonly ConcurrentDictionary<(Type Type, string Name, string Ports, bool Waits), MethodInfo?> Found = new();

    public static object?[]? Call(ScriptContext ctx, object? target, string? method, FunctionSignature signature, object?[] arguments)
    {
        if (Find(ctx, target, method, signature, waits: false, out var component, out var found) is { } why)
        {
            ctx.Fail(why);
            return null;
        }
        ScriptWrites.Check(ctx, component.Enabled);
        object? returned;
        try
        {
            returned = found.Invoke(component, arguments);
        }
        catch (TargetInvocationException wrapped) when (wrapped.InnerException is UnauthorizedAccessException refusal)
        {
            throw refusal;
        }
        catch (TargetInvocationException wrapped)
        {
            ctx.Fail($"{method} stopped part way: {wrapped.InnerException?.Message ?? wrapped.Message}");
            return null;
        }
        return signature.Outputs.Count == 0 ? Array.Empty<object?>() : new[] { returned };
    }

    // run the first part immediately under graph authority, then resume waits on the world thread with that authority
    // complete the ticket only when the method's task finishes - xlinka
    public static void Start(ScriptContext ctx, CallTicket ticket, object? target, string? method, FunctionSignature signature, object?[] arguments)
    {
        if (Find(ctx, target, method, signature, waits: true, out var component, out var found) is { } why)
        {
            ticket.Fail(why);
            return;
        }
        if (ScriptWrites.RefusalFor(ctx, component.Enabled) is { } refused)
        {
            ticket.Fail(refused);
            return;
        }
        var outside = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new ScriptMethodContinuations(ctx.World, ctx.Actor));
        Task? task;
        try
        {
            task = found.Invoke(component, arguments) as Task;
        }
        catch (TargetInvocationException wrapped)
        {
            ticket.Fail($"{method} stopped part way: {wrapped.InnerException?.Message ?? wrapped.Message}");
            return;
        }
        catch (ArgumentException wrong)
        {
            ticket.Fail(wrong.Message);
            return;
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(outside);
        }
        if (task == null)
        {
            ticket.Fail($"{method} gave no task to wait on");
            return;
        }
        task.ContinueWith(done => Answer(done, ticket, found), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    private static void Answer(Task done, CallTicket ticket, MethodInfo found)
    {
        if (done.IsCanceled)
            ticket.Fail($"{found.Name} was cancelled");
        else if (done.IsFaulted)
            ticket.Fail($"{found.Name} failed: {done.Exception?.InnerException?.Message ?? done.Exception?.Message}");
        else if (found.ReturnType.IsGenericType)
            ticket.Return(new[] { found.ReturnType.GetProperty(nameof(Task<int>.Result))!.GetValue(done) });
        else
            ticket.Return(Array.Empty<object?>());
    }

    // null when it can be called, else why not
    private static string? Find(ScriptContext ctx, object? target, string? method, FunctionSignature signature, bool waits, out Component component,
        out MethodInfo found)
    {
        component = null!;
        found = null!;
        if (target is not Component { IsDestroyed: false } named || !ReferenceEquals(named.World, ctx.World))
            return target == null ? "no component" : "the component is gone";
        component = named;
        if (string.IsNullOrEmpty(method))
            return "no method";
        var match = Found.GetOrAdd((named.GetType(), method, signature.Canonical, waits), key => Search(key.Type, key.Name, signature, key.Waits));
        if (match == null)
            return $"{ScriptComponents.TypeName(named)} has no method {method}({Spell(signature)}) a graph may {(waits ? "wait on" : "call")}";
        found = match;
        return null;
    }

    private static MethodInfo? Search(Type type, string name, FunctionSignature signature, bool waits)
    {
        if (type.GetCustomAttribute<HideInInspectorAttribute>() != null)
            return null;
        foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance))
        {
            if (method.Name == name && Allowed(method) && Fits(method, signature, waits))
                return method;
        }
        return null;
    }

    private static bool Allowed(MethodInfo method)
        => !method.IsSpecialName && !method.IsStatic && method.IsPublic && !method.ContainsGenericParameters
            && method.GetCustomAttribute<SyncMethodAttribute>() != null && method.GetCustomAttribute<InspectorOnlyAttribute>() == null;

    private static bool Fits(MethodInfo method, FunctionSignature signature, bool waits)
    {
        var parameters = method.GetParameters();
        if (parameters.Length != signature.Inputs.Count)
            return false;
        for (int i = 0; i < parameters.Length; i++)
        {
            if (parameters[i].ParameterType.IsByRef || PortType(parameters[i].ParameterType) != signature.Inputs[i].Type.Name)
                return false;
        }
        var gives = method.ReturnType;
        if (waits)
        {
            if (gives == typeof(Task))
                return signature.Outputs.Count == 0;
            return gives.IsGenericType && gives.GetGenericTypeDefinition() == typeof(Task<>) && signature.Outputs.Count == 1
                && PortType(gives.GetGenericArguments()[0]) == signature.Outputs[0].Type.Name;
        }
        if (gives == typeof(void))
            return signature.Outputs.Count == 0;
        return !typeof(Task).IsAssignableFrom(gives) && signature.Outputs.Count == 1 && PortType(gives) == signature.Outputs[0].Type.Name;
    }

    // the script type a parameter or result carries as, any component as component, null for one scripts cannot carry
    public static string? PortType(Type type)
    {
        if (ScriptTypes.TryGet(type, out var known))
            return known.Name;
        return typeof(Component).IsAssignableFrom(type) ? "component" : null;
    }

    private static string Spell(FunctionSignature signature)
    {
        var text = new System.Text.StringBuilder();
        for (int i = 0; i < signature.Inputs.Count; i++)
            text.Append(i > 0 ? ", " : "").Append(signature.Inputs[i].Type.Name);
        return text.ToString();
    }
}
