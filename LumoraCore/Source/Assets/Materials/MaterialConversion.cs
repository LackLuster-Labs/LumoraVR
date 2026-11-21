// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Reflection;
using Lumora.Core.Math;

namespace Lumora.Core.Assets;

public static class MaterialConversion
{
    // names one role goes by across material kinds, most common first
    // colour and texture are here for kinds with no shared Color and MainTexture
    private static readonly string[][] Roles =
    {
        new[] { "AlbedoColor", "TintColor", "Color", "BaseColor", "MainColor" },
        new[] { "AlbedoTexture", "Texture", "MainTexture", "BaseTexture" },
        new[] { "TextureScale", "AlbedoTextureScale", "MainTextureScale" },
        new[] { "TextureOffset", "AlbedoTextureOffset", "MainTextureOffset" },
        new[] { "NormalMap", "NormalTexture" },
        new[] { "NormalScale", "NormalStrength", "NormalIntensity" },
        new[] { "EmissiveColor", "EmissionColor" },
        new[] { "EmissiveMap", "EmissionMap", "EmissiveTexture" },
    };

    // on every component, no material's look depends on them
    private static readonly HashSet<string> Skipped = new(StringComparer.Ordinal) { "persistent", "Enabled", "updateOrder" };

    private sealed class Member
    {
        public required Type Kind { get; init; }
        public required bool IsProperty { get; init; }
        public required Type ValueType { get; init; }
        public required Func<object?> Get { get; init; }
        public required Action<object?>? Set { get; init; }
    }

    public static int CopyProperties(MaterialProvider from, MaterialProvider to)
    {
        if (from == null || to == null || ReferenceEquals(from, to))
            return 0;
        var source = Members(from);
        var target = Members(to);
        int copied = 0;

        foreach (var (name, member) in target)
        {
            if (!Skipped.Contains(name) && source.TryGetValue(name, out var other) && Copy(other, member))
                copied++;
        }

        foreach (var names in Roles)
        {
            var from1 = First(source, names);
            var to1 = First(target, names);
            if (from1 == null || to1 == null || from1.Value.Name == to1.Value.Name)
                continue;
            if (Copy(from1.Value.Member, to1.Value.Member))
                copied++;
        }
        return copied;
    }

    private static Dictionary<string, Member> Members(MaterialProvider material)
    {
        var members = new Dictionary<string, Member>(StringComparer.Ordinal);
        for (int i = 0; i < material.SyncMemberCount; i++)
        {
            if (material.GetSyncMember(i) is not IField field)
                continue;
            members[material.GetSyncMemberName(i)] = new Member
            {
                Kind = field.GetType(),
                IsProperty = false,
                ValueType = field.ValueType,
                Get = () => field.BoxedValue,
                Set = field.CanWrite ? value => field.BoxedValue = value! : null,
            };
        }

        foreach (var property in material.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            var owner = property.DeclaringType;
            if (owner == null || owner == typeof(MaterialProvider) || !typeof(MaterialProvider).IsAssignableFrom(owner)
                || !property.CanRead || property.SetMethod is not { IsPublic: true } || property.GetIndexParameters().Length > 0
                || !Carries(property.PropertyType) || members.ContainsKey(property.Name))
                continue;
            members[property.Name] = new Member
            {
                Kind = property.PropertyType,
                IsProperty = true,
                ValueType = property.PropertyType,
                Get = () => property.GetValue(material),
                Set = value => property.SetValue(material, value),
            };
        }
        return members;
    }

    // value types or asset providers only, anything else a kind exposes isn't part of its look
    private static bool Carries(Type type) =>
        type.IsValueType || (type.IsInterface && type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IAssetProvider<>));

    private static (string Name, Member Member)? First(Dictionary<string, Member> members, string[] names)
    {
        foreach (var name in names)
        {
            if (members.TryGetValue(name, out var member))
                return (name, member);
        }
        return null;
    }

    // a reference only copies into one of the same asset kind since every reference boxes as an id
    // the value type alone would happily stick a fucking texture in a cubemap slot - xlinka
    private static bool Copy(Member from, Member to)
    {
        if (to.Set == null)
            return false;
        object? value = from.Get();
        bool sameKind = from.Kind == to.Kind || ((from.IsProperty || to.IsProperty) && from.ValueType == to.ValueType);
        if (!sameKind)
        {
            if (value is color plain && to.ValueType == typeof(colorHDR))
                value = new colorHDR(plain.r, plain.g, plain.b, plain.a);
            else if (value is colorHDR bright && to.ValueType == typeof(color))
                value = new color(bright.r, bright.g, bright.b, bright.a);
            else
                return false;
        }
        if (Equals(to.Get(), value))
            return false;
        to.Set(value);
        return true;
    }
}
