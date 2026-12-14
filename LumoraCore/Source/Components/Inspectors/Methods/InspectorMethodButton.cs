// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Reflection;
using Helio.UI;
using Lumora.Core;
using Lumora.Core.Logging;

namespace Lumora.Core.Components;

// [SyncMethod] and parameter types re-checked at invoke, so a renamed row can't call an arbitrary method
[ComponentCategory("Utility/Inspectors")]
public class InspectorMethodButton : Component
{
    public readonly SyncRef<Component> Target;
    public readonly Sync<string> MethodName;
    public readonly SyncRefList<InspectorMethodArgument> Arguments = new();

    public InspectorMethodButton()
    {
        Target = new SyncRef<Component>(this);
        MethodName = new Sync<string>(this, "");
    }

    [SyncMethod]
    public void OnPressed(Button button, UIInteractionContext context)
    {
        var target = Target.Target;
        string name = MethodName.Value;
        if (target == null || target.IsDestroyed || string.IsNullOrEmpty(name))
            return;
        if (InspectorAccessView.Refuses(target, InspectorAccessView.Actor(World, context.Actor)))
            return;

        int count = Arguments.Count;
        var method = FindMethod(target.GetType(), name, count);
        if (method == null)
            return;

        var parameters = method.GetParameters();
        var values = new object?[count];
        for (int i = 0; i < count; i++)
        {
            var argument = Arguments[i];
            string text = argument?.Value.Value ?? "";
            if (argument == null || !InspectorMethodArgument.TryParse(text, parameters[i].ParameterType, out values[i]))
            {
                Logger.Warn($"Inspector method row '{target.GetType().Name}.{name}': '{text}' is not a {parameters[i].ParameterType.Name} for {parameters[i].Name}");
                return;
            }
        }

        try
        {
            method.Invoke(target, values);
        }
        catch (Exception ex)
        {
            Logger.Error($"Inspector method row '{target.GetType().Name}.{name}' threw: {ex.InnerException ?? ex}");
        }
    }

    // public void [SyncMethod] with exactly count params, all of types a row can carry
    public static MethodInfo? FindMethod(Type type, string name, int count)
    {
        foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance))
        {
            if (method.Name == name && method.GetParameters().Length == count && IsButton(method))
                return method;
        }
        return null;
    }

    // what gets a row with a button, Call Method in a graph reads the same test
    public static bool IsButton(MethodInfo method)
        => !method.IsSpecialName && !method.IsStatic && method.IsPublic && method.ReturnType == typeof(void)
           && InspectorMethodArgument.AreSupported(method.GetParameters())
           && method.GetCustomAttribute<SyncMethodAttribute>() != null;
}
