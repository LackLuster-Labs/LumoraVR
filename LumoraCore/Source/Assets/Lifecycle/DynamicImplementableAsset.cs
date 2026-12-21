// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Reflection;

namespace Lumora.Core.Assets;

public static class AssetHookRegistry
{
    private static readonly Dictionary<Type, Type> _assetToHook = new();

    public static void Register<TAsset, THook>()
        where TAsset : IAsset
        where THook : IAssetHook
    {
        Register(typeof(TAsset), typeof(THook));
    }

    public static void Register(Type assetType, Type hookType)
    {
        if (!typeof(IAsset).IsAssignableFrom(assetType))
        {
            throw new ArgumentException($"Asset type {assetType} must implement IAsset");
        }

        if (!typeof(IAssetHook).IsAssignableFrom(hookType))
        {
            throw new ArgumentException($"Hook type {hookType} must implement IAssetHook");
        }

        _assetToHook[assetType] = hookType;
    }

    public static Type GetHookType(Type assetType)
    {
        if (_assetToHook.TryGetValue(assetType, out var hookType))
            return hookType;

        var baseType = assetType.BaseType;
        while (baseType != null && baseType != typeof(object))
        {
            if (_assetToHook.TryGetValue(baseType, out hookType))
                return hookType;
            baseType = baseType.BaseType;
        }

        return null!;
    }

    public static void Clear() => _assetToHook.Clear();

    // same as HookTypeRegistry.RegisterFromAssembly, asset side -xlinka
    public static int RegisterFromAssembly(Assembly assembly, Func<Type, bool>? keep = null)
    {
        if (assembly == null) return 0;

        int registered = 0;
        foreach (var type in assembly.GetTypes())
        {
            if (type.IsAbstract || !typeof(IAssetHook).IsAssignableFrom(type) || (keep != null && !keep(type)))
                continue;

            var attrs = type.GetCustomAttributes(typeof(ImplementableHookAttribute), inherit: false);
            foreach (ImplementableHookAttribute attr in attrs)
            {
                foreach (var target in attr.Targets)
                {
                    if (target == null) continue;
                    if (!typeof(IAsset).IsAssignableFrom(target)) continue;
                    Register(target, type);
                    registered++;
                }
            }
        }
        return registered;
    }
}

public abstract class DynamicImplementableAsset<C> : DynamicAsset where C : class, IAssetHook
{
    public C Hook { get; private set; } = null!;

    protected virtual C InstantiateHook()
    {
        Type hookType = GetHookType();
        if (hookType == null)
        {
            return null!;
        }
        return (C)Activator.CreateInstance(hookType)!;
    }

    protected virtual Type GetHookType()
    {
        return AssetHookRegistry.GetHookType(GetType());
    }

    public override void InitializeDynamic(AssetManager? manager = null)
    {
        base.InitializeDynamic(manager);
        InitializeHook();
    }

    private void InitializeHook()
    {
        Hook = InstantiateHook();
        Hook?.Initialize(this);
    }

    public override void Unload()
    {
        Hook?.Unload();
    }
}
