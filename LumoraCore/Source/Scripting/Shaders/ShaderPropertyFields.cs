// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Shading;

namespace Lumora.Core.Scripting;

internal static class ShaderPropertyFields
{
    private static readonly ConditionalWeakTable<ShaderUniformParam, Dictionary<Type, IField>> Views = new();

    // by name, as the material lists it, else the property nodes given name so "Base Color" is base_color, else
    // case-insensitive
    // null for any other kind of material
    public static ShaderUniformParam? Find(IAssetProvider<MaterialAsset>? material, string? name)
    {
        if (material is not CustomShaderMaterial { IsDestroyed: false } custom || string.IsNullOrWhiteSpace(name))
            return null;
        foreach (var param in custom.Parameters)
        {
            if (param.Name.Value == name)
                return param;
        }
        var uniform = GlslNames.FromText(name, string.Empty);
        if (uniform.Length > 0 && uniform != name)
        {
            foreach (var param in custom.Parameters)
            {
                if (param.Name.Value == uniform)
                    return param;
            }
        }
        foreach (var param in custom.Parameters)
        {
            if (string.Equals(param.Name.Value, name, StringComparison.OrdinalIgnoreCase))
                return param;
        }
        return null;
    }

    // colour property named Color or Base Color, else the first colour property. null when there's none
    public static ShaderUniformParam? MainColor(CustomShaderMaterial? material)
    {
        if (material == null || material.IsDestroyed)
            return null;
        ShaderUniformParam? first = null;
        foreach (var param in material.Parameters)
        {
            if (!param.IsColor.Value || !ShaderPropertyLanes.Fits(typeof(Math.colorHDR), param))
                continue;
            if (string.Equals(param.Name.Value, "color", StringComparison.OrdinalIgnoreCase)
                || string.Equals(param.Name.Value, "base_color", StringComparison.OrdinalIgnoreCase))
                return param;
            first ??= param;
        }
        return first;
    }

    // texture property by name, same lookup as Find
    public static ShaderUniformParam? Texture(IAssetProvider<MaterialAsset>? material, string? name)
        => Find(material, name) is { Type.Value: ShaderUniformType.Texture2D, ArraySize.Value: <= 0 } param ? param : null;

    public static ShaderPropertyField<T> Of<T>(ShaderUniformParam param) => (ShaderPropertyField<T>)For(param, typeof(T));

    public static IField For(ShaderUniformParam param, Type type)
    {
        var views = Views.GetValue(param, static _ => new Dictionary<Type, IField>());
        lock (views)
        {
            if (!views.TryGetValue(type, out var view))
            {
                var made = ShaderPropertyLanes.EntryOf(type) is { } entry
                    ? typeof(ShaderArrayField<>).MakeGenericType(entry)
                    : typeof(ShaderPropertyField<>).MakeGenericType(type);
                view = (IField)Activator.CreateInstance(made, param)!;
                views[type] = view;
            }
            return view;
        }
    }

    // null when the property isn't of that type
    public static IField? As(ShaderUniformParam param, Type wanted)
    {
        if (param.IsDestroyed)
            return null;
        if (wanted == typeof(IField))
            return ShaderPropertyLanes.Natural(param) is { } natural ? For(param, natural) : null;
        if (!wanted.IsGenericType || wanted.GetGenericTypeDefinition() != typeof(IField<>))
            return null;
        var type = wanted.GetGenericArguments()[0];
        if (ShaderPropertyLanes.EntryOf(type) is { } entry)
            return ShaderPropertyLanes.FitsEntries(entry, param) ? For(param, type) : null;
        return ShaderPropertyLanes.IsLaneType(type) && ShaderPropertyLanes.Fits(type, param) ? For(param, type) : null;
    }

    public static IField? Natural(ShaderUniformParam param) => As(param, typeof(IField));

    public static bool Accepts(IWorldElement? element, Type wanted) => element is ShaderUniformParam param && As(param, wanted) != null;

    // a bound shader property becomes its field view for that port type, anything else passes as is
    public static object? Adapt(object? bound, Type wanted)
        => bound is ShaderUniformParam param && As(param, wanted) is { } field ? field : bound;

    // field view's owner, for comparing with what is bound
    public static object? Unwrap(object? value) => value is IFieldView view ? view.Owner : value;
}
