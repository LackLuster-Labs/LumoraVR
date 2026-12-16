// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

public static class DashGlass
{
    // opaque so no unblurred world shows through, mostly tint so the ground stays dark against a bright sky and text reads
    public const float BlurRadius = 8f;
    public const float Opacity = 1f;
    public const float TintStrength = 0.8f;

    public static CustomShaderMaterial Attach(Slot slot)
    {
        var material = slot.GetComponent<CustomShaderMaterial>() ?? slot.AttachComponent<CustomShaderMaterial>();
        material.ShaderPath.Value = "res://Shaders/Glass.gdshader";
        material.BlendMode.Value = BlendMode.Alpha;
        material.Culling.Value = Culling.None;
        if (material.Parameters.Count == 0)
        {
            var tint = DashTheme.MeshTint(DashTheme.Surface);
            AddColor(material, "tint_color", new colorHDR(tint.r, tint.g, tint.b, TintStrength));
            AddFloat(material, "blur_radius", BlurRadius);
            AddFloat(material, "opacity", Opacity);
        }
        return material;
    }

    // capture made on a clear background, drawn over the world. uncovered parts show the world behind, blurred and
    // darkened
    // ignores depth like any userspace surface, nothing in the room covers it
    public const string CompositeShader = "res://Shaders/DashComposite.gdshader";
    // the simple menu is a solid plate with nothing round it. a shader of its own, one that names the screen texture
    // makes the renderer copy the whole view for it whether it reads it or not - xlinka
    public const string PlainShader = "res://Shaders/DashPlain.gdshader";

    public static void SetPlain(CustomShaderMaterial? material, bool plain)
    {
        string path = plain ? PlainShader : CompositeShader;
        if (material != null && !material.IsDestroyed && material.ShaderPath.Value != path)
            material.ShaderPath.Value = path;
    }

    public static CustomShaderMaterial AttachComposite(Slot slot, IAssetProvider<TextureAsset> capture, int renderQueue)
    {
        var material = slot.GetComponent<CustomShaderMaterial>() ?? slot.AttachComponent<CustomShaderMaterial>();
        material.ShaderPath.Value = CompositeShader;
        material.BlendMode.Value = BlendMode.Alpha;
        material.Culling.Value = Culling.None;
        material.RenderQueue.Value = renderQueue;
        ShaderUniformParam? texture = null;
        foreach (var param in material.Parameters)
        {
            if (param.Name.Value == "dash_tex")
                texture = param;
        }
        if (texture == null)
        {
            texture = material.Parameters.Add();
            texture.Name.Value = "dash_tex";
            texture.Type.Value = ShaderUniformType.Texture2D;
        }
        texture.Texture.Target = capture;
        return material;
    }

    public static IAssetProvider<TextureAsset>? CompositeCapture(CustomShaderMaterial? material)
    {
        if (material == null)
            return null;
        foreach (var param in material.Parameters)
        {
            if (param.Name.Value == "dash_tex")
                return param.Texture.Target;
        }
        return null;
    }

    private static void AddColor(CustomShaderMaterial material, string name, colorHDR value)
    {
        var param = material.Parameters.Add();
        param.Name.Value = name;
        param.Type.Value = ShaderUniformType.Vec4;
        param.IsColor.Value = true;
        param.Value.Value = new float4(value.r, value.g, value.b, value.a);
    }

    private static void AddFloat(CustomShaderMaterial material, string name, float value)
    {
        var param = material.Parameters.Add();
        param.Name.Value = name;
        param.Type.Value = ShaderUniformType.Float;
        param.Value.Value = new float4(value, 0f, 0f, 0f);
    }
}
