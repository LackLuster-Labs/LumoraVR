// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Lumora.Script;

namespace Lumora.Shading;

// LumoraCore registers "texture" before first use. graph compiled alone = stand-in becomes the texture type -xlinka
public static class ShaderNodes
{
    private static readonly object _lock = new();
    private static NodeRegistry? _registry;

    public static NodeRegistry Registry
    {
        get
        {
            var registry = _registry;
            if (registry != null)
                return registry;
            lock (_lock)
            {
                if (_registry == null)
                {
                    RegisterTypes();
                    var own = typeof(ShaderNode).Assembly;
                    var taken = new HashSet<string>(own.GetTypes().Where(t => typeof(ShaderNode).IsAssignableFrom(t)).Select(t => t.Name), StringComparer.Ordinal);
                    _registry = NodeRegistry.Scan(new[] { own, typeof(ValueNode).Assembly },
                        type => type.Assembly == own || IsShared(type, taken),
                        method => method.DeclaringType?.Assembly == own || method.GetCustomAttribute<GpuAttribute>() != null);
                }
                return _registry;
            }
        }
    }

    // a Loom value node shader graphs can use, shader code on some overload, not generic, not named like a shader node
    public static bool IsShared(Type type) => IsShared(type, null);

    private static bool IsShared(Type type, HashSet<string>? taken)
        => typeof(ValueNode).IsAssignableFrom(type) && !typeof(ShaderNode).IsAssignableFrom(type) && !type.IsGenericTypeDefinition
           && (taken == null || !taken.Contains(type.Name))
           && type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly).Any(m => m.GetCustomAttribute<GpuAttribute>() != null);

    public static void RegisterTypes()
    {
        ScriptTypes.RegisterEnum("shaderSurface", typeof(ShaderSurface));
        ScriptTypes.RegisterEnum("shaderLighting", typeof(ShaderLighting));
        ScriptTypes.RegisterEnum("shaderCull", typeof(ShaderCull));
        ScriptTypes.RegisterEnum("shaderZWrite", typeof(ShaderZWrite));
        ScriptTypes.RegisterEnum("shaderSpace", typeof(ShaderSpace));
        ScriptTypes.RegisterEnum("shaderUV", typeof(ShaderUV));
        ScriptTypes.RegisterEnum("shaderColorSpace", typeof(TextureColorSpace));
        ScriptTypes.RegisterEnum("shaderFilter", typeof(TextureFilter));
        ScriptTypes.RegisterEnum("shaderWrap", typeof(TextureWrap));
        ScriptTypes.RegisterEnum("shaderMix", typeof(MixMode));
        ScriptTypes.RegisterEnum("shaderCompare", typeof(CompareMode));
        ScriptTypes.RegisterEnum("shaderRamp", typeof(RampBlend));
        if (ScriptTypes.TryGet("texture", out _))
            ScriptTypes.RegisterStandIn(typeof(ShaderTexture), "texture");
        else
            ScriptTypes.RegisterHandle("texture", typeof(ShaderTexture));
    }
}
