// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Concurrent;
using System.Text;

namespace Lumora.Core.Assets;

internal static class MaterialVariantSource
{
    private const string Folder = "res://Shaders/";

    private static readonly ConcurrentDictionary<long, string?> Known = new();

    private static long Key(int kind, int a, int b = 0, int c = 0, int d = 0, int e = 0)
        => kind | ((long)(a & 0xFF) << 4) | ((long)(b & 0xFF) << 12) | ((long)(c & 0xFF) << 20) | ((long)(d & 0xFF) << 28) | ((long)(e & 0xFF) << 36);

    public static bool Apply(MaterialAsset asset, string? source, string shippedFile, bool generatedBefore)
    {
        if (source != null)
        {
            asset.SetCustomShaderSource(source);
            return true;
        }
        if (generatedBefore)
            asset.SetCustomShader(shippedFile);
        return false;
    }

    // ---------------------------------------------------------------- unlit
    // one file per blend and culling. Transparent shares the alpha file as a plain fade not premultiplied, pictures
    // all over the game set it expecting that -xlinka

    public static string UnlitFile(BlendMode blend, Culling culling)
    {
        long key = Key(6, (int)blend, (int)culling);
        if (!Known.TryGetValue(key, out var file))
            Known[key] = file = $"{Folder}Mat_Unlit{UnlitBlendVariant(blend)}{CullVariant(culling)}.gdshader";
        return file!;
    }

    // billboards face the camera anyway so they draw both sides whatever the culling is set to
    public static string? Unlit(BlendMode blend, Culling culling, ZWrite zWrite, bool depthOffset, bool billboard)
    {
        long key = Key(1, (int)blend, (int)culling, (int)zWrite, depthOffset ? 1 : 0, billboard ? 1 : 0);
        if (!Known.TryGetValue(key, out var source))
            Known[key] = source = BuildUnlit(blend, culling, zWrite, depthOffset, billboard);
        return source;
    }

    private static string UnlitBlendVariant(BlendMode blend) => blend switch
    {
        BlendMode.Cutout => "Cutout",
        BlendMode.Alpha or BlendMode.Transparent => "Alpha",
        BlendMode.Additive => "Add",
        BlendMode.Multiply => "Mul",
        _ => string.Empty
    };

    private static string? BuildUnlit(BlendMode blend, Culling culling, ZWrite zWrite, bool depthOffset, bool billboard)
    {
        bool fades = blend is BlendMode.Alpha or BlendMode.Transparent;
        bool layered = blend is BlendMode.Additive or BlendMode.Multiply;
        string shippedDepth = fades ? "depth_prepass_alpha" : layered ? "depth_draw_never" : string.Empty;
        string depth = zWrite switch
        {
            // opaque and cutout already write depth
            ZWrite.On => fades || layered ? "depth_draw_always" : string.Empty,
            ZWrite.Off => "depth_draw_never",
            _ => shippedDepth,
        };
        if (depth == shippedDepth && !depthOffset && !billboard)
            return null;

        var sb = new StringBuilder("shader_type spatial;\nrender_mode unshaded, ");
        sb.Append(blend switch
        {
            BlendMode.Additive => "blend_add",
            BlendMode.Multiply => "blend_mul",
            _ => "blend_mix",
        });
        if (depth.Length > 0)
            sb.Append(", ").Append(depth);
        sb.Append(", ").Append(billboard ? "cull_disabled, skip_vertex_transform" : CullMode(culling)).Append(";\n");
        if (fades || layered)
            sb.Append("#define TRANSPARENT_PASS\n");
        sb.Append(blend switch
        {
            BlendMode.Cutout => "#define UNLIT_CUTOUT\n",
            BlendMode.Alpha or BlendMode.Transparent => "#define UNLIT_BLEND\n",
            BlendMode.Additive => "#define UNLIT_ADDITIVE\n",
            BlendMode.Multiply => "#define UNLIT_MULTIPLY\n",
            _ => string.Empty,
        });
        if (billboard)
            sb.Append("#define BILLBOARD\n");
        if (depthOffset)
            sb.Append("#define DEPTH_OFFSET\n");
        sb.Append("#include \"res://Shaders/Unlit_Core.gdshaderinc\"\n");
        return sb.ToString();
    }

    // ---------------------------------------------------------------- fresnel

    public static string FresnelFile(BlendMode blend, Culling culling)
    {
        long key = Key(2, (int)blend, (int)culling);
        if (!Known.TryGetValue(key, out var file))
            Known[key] = file = $"{Folder}Mat_Fresnel{BlendVariant(blend)}{CullVariant(culling)}.gdshader";
        return file!;
    }

    // godot only does the normal depth test, the inverted one or none, cheers godot
    // Less/LessOrEqual = normal, Greater/GreaterOrEqual = inverted, Always/Disabled = no test, Never draws nothing
    // Equal and NotEqual have no godot equivalent so they keep the normal test
    public static string? Fresnel(BlendMode blend, Culling culling, ZWrite zWrite, ZTest zTest, bool depthOffset)
    {
        long key = Key(3, (int)blend, (int)culling, (int)zWrite, (int)zTest, depthOffset ? 1 : 0);
        if (!Known.TryGetValue(key, out var source))
            Known[key] = source = BuildFresnel(blend, culling, zWrite, zTest, depthOffset);
        return source;
    }

    private static string? BuildFresnel(BlendMode blend, Culling culling, ZWrite zWrite, ZTest zTest, bool depthOffset)
    {
        bool transparent = blend is BlendMode.Alpha or BlendMode.Transparent or BlendMode.Additive or BlendMode.Multiply;
        string shippedDepth = !transparent ? string.Empty
            : blend is BlendMode.Alpha or BlendMode.Transparent ? "depth_prepass_alpha" : "depth_draw_never";
        string depth = zWrite switch
        {
            // opaque already writes depth
            ZWrite.On => transparent ? "depth_draw_always" : string.Empty,
            ZWrite.Off => "depth_draw_never",
            _ => shippedDepth,
        };
        string test = zTest switch
        {
            ZTest.Always or ZTest.Disabled => "depth_test_disabled",
            ZTest.Greater or ZTest.GreaterOrEqual => "depth_test_inverted",
            _ => string.Empty,
        };
        bool never = zTest == ZTest.Never;
        if (depth == shippedDepth && test.Length == 0 && !never && !depthOffset)
            return null;

        var sb = new StringBuilder("shader_type spatial;\nrender_mode unshaded, ");
        sb.Append(blend switch
        {
            BlendMode.Additive => "blend_add",
            BlendMode.Multiply => "blend_mul",
            _ => "blend_mix",
        });
        if (depth.Length > 0)
            sb.Append(", ").Append(depth);
        if (test.Length > 0)
            sb.Append(", ").Append(test);
        sb.Append(", ").Append(CullMode(culling)).Append(";\n");
        if (transparent)
            sb.Append("#define TRANSPARENT_PASS\n");
        if (never)
            sb.Append("#define ZTEST_NEVER\n");
        if (depthOffset)
            sb.Append("#define DEPTH_OFFSET\n");
        sb.Append("#include \"res://Shaders/Fresnel_Core.gdshaderinc\"\n");
        return sb.ToString();
    }

    // ---------------------------------------------------------------- specular

    // opaque and cutout ship as files, cutout with its discard compiled in
    // blended modes are rare on specular so theyre generated. alpha fades everything, transparent is premultiplied so
    // reflections stay, additive and multiply overlay and never write depth
    public static string SpecularFile(Culling culling, BlendMode blend)
    {
        long key = Key(4, (int)blend, (int)culling);
        if (!Known.TryGetValue(key, out var file))
            Known[key] = file = $"{Folder}Mat_PBS_Specular{(blend == BlendMode.Cutout ? "Cutout" : string.Empty)}{CullVariant(culling)}.gdshader";
        return file!;
    }

    public static string? Specular(Culling culling, BlendMode blend, bool depthOffset)
    {
        long key = Key(5, (int)blend, (int)culling, depthOffset ? 1 : 0);
        if (!Known.TryGetValue(key, out var source))
            Known[key] = source = BuildSpecular(culling, blend, depthOffset);
        return source;
    }

    private static string? BuildSpecular(Culling culling, BlendMode blend, bool depthOffset)
    {
        bool blended = blend is BlendMode.Alpha or BlendMode.Transparent or BlendMode.Additive or BlendMode.Multiply;
        if (!blended && !depthOffset)
            return null;

        var sb = new StringBuilder("shader_type spatial;\nrender_mode ");
        sb.Append(blend switch
        {
            BlendMode.Transparent => "blend_premul_alpha, depth_prepass_alpha",
            BlendMode.Alpha => "blend_mix, depth_prepass_alpha",
            BlendMode.Additive => "blend_add, depth_draw_never",
            BlendMode.Multiply => "blend_mul, depth_draw_never",
            _ => "blend_mix",
        });
        sb.Append(", ").Append(CullMode(culling)).Append(";\n");
        if (blended)
            sb.Append("#define TRANSPARENT_PASS\n");
        if (blend == BlendMode.Transparent)
            sb.Append("#define PREMULTIPLIED\n");
        if (blend == BlendMode.Cutout)
            sb.Append("#define ALPHA_CUTOUT\n");
        if (depthOffset)
            sb.Append("#define DEPTH_OFFSET\n");
        sb.Append("#include \"res://Shaders/PBS_Specular_Core.gdshaderinc\"\n");
        return sb.ToString();
    }

    // ---------------------------------------------------------------- depth bias copies
    // writing DEPTH kills early depth rejection, fucking great, so the shipped files leave the bias out and only a
    // material that has one wears a copy with it, the files own render modes and defines plus DEPTH_OFFSET

    public static string MetallicFile(BlendMode blend, Culling culling)
    {
        long key = Key(11, (int)blend, (int)culling);
        if (!Known.TryGetValue(key, out var file))
            Known[key] = file = $"{Folder}Mat_PBS_Metallic{blend switch { BlendMode.Cutout => "Cutout", BlendMode.Transparent => "Transparent", _ => BlendVariant(blend) }}{CullVariant(culling)}.gdshader";
        return file!;
    }

    public static string? Metallic(BlendMode blend, Culling culling, bool depthOffset)
    {
        if (!depthOffset)
            return null;
        long key = Key(7, (int)blend, (int)culling);
        if (!Known.TryGetValue(key, out var source))
            Known[key] = source = MetallicText(blend, culling, true);
        return source;
    }

    internal static string MetallicText(BlendMode blend, Culling culling, bool depthOffset)
    {
        var sb = new StringBuilder("shader_type spatial;\nrender_mode ");
        sb.Append(blend switch
        {
            BlendMode.Alpha => "blend_mix, depth_prepass_alpha",
            BlendMode.Transparent => "blend_premul_alpha, depth_prepass_alpha",
            BlendMode.Additive => "blend_add, depth_draw_never",
            BlendMode.Multiply => "blend_mul, depth_draw_never",
            _ => "blend_mix",
        }).Append(", ").Append(CullMode(culling)).Append(";\n");
        if (RenderModeText.IsBlended(blend))
            sb.Append("#define TRANSPARENT_PASS\n");
        if (blend == BlendMode.Transparent)
            sb.Append("#define PREMULTIPLIED\n");
        if (blend == BlendMode.Cutout)
            sb.Append("#define ALPHA_CUTOUT\n");
        if (depthOffset)
            sb.Append("#define DEPTH_OFFSET\n");
        sb.Append("#include \"res://Shaders/PBS_Metallic_Core.gdshaderinc\"\n");
        return sb.ToString();
    }

    // colour mask files only come back culled
    public static string? ColorMask(bool specular, bool transparent, bool depthOffset)
    {
        if (!depthOffset)
            return null;
        long key = Key(8, specular ? 1 : 0, transparent ? 1 : 0);
        if (!Known.TryGetValue(key, out var source))
            Known[key] = source = ColorMaskText(specular, transparent, true);
        return source;
    }

    internal static string ColorMaskText(bool specular, bool transparent, bool depthOffset)
    {
        var sb = new StringBuilder("shader_type spatial;\nrender_mode ");
        sb.Append(transparent ? "blend_premul_alpha, depth_prepass_alpha, cull_back" : "blend_mix, cull_back, depth_draw_opaque").Append(";\n");
        if (specular)
            sb.Append("#define PBS_SPECULAR\n");
        if (transparent)
            sb.Append("#define TRANSPARENT_PASS\n");
        if (depthOffset)
            sb.Append("#define DEPTH_OFFSET\n");
        sb.Append("#include \"res://Shaders/PBS_ColorMask_Core.gdshaderinc\"\n");
        return sb.ToString();
    }

    public static string? Effect(string family, bool specular, bool transparent, Culling culling, bool depthOffset)
    {
        if (!depthOffset)
            return null;
        int which = family switch { "Slice" => 0, "Displace" => 1, _ => 2 };
        long key = Key(9, which, specular ? 1 : 0, transparent ? 1 : 0, (int)culling);
        if (!Known.TryGetValue(key, out var source))
            Known[key] = source = EffectText(family, specular, transparent, culling, true);
        return source;
    }

    internal static string EffectText(string family, bool specular, bool transparent, Culling culling, bool depthOffset)
    {
        var sb = new StringBuilder("shader_type spatial;\nrender_mode ");
        sb.Append(transparent ? "blend_premul_alpha, depth_prepass_alpha" : "blend_mix").Append(", ").Append(CullMode(culling)).Append(";\n");
        if (transparent)
            sb.Append("#define TRANSPARENT_PASS\n#define PREMULTIPLIED\n");
        if (specular)
            sb.Append("#define PBS_SPECULAR\n");
        if (depthOffset)
            sb.Append("#define DEPTH_OFFSET\n");
        sb.Append("#include \"res://Shaders/PBS_").Append(family).Append(".gdshaderinc\"\n");
        return sb.ToString();
    }

    public static string ReflectionFile(BlendMode blend, Culling culling)
    {
        long key = Key(12, (int)blend, (int)culling);
        if (!Known.TryGetValue(key, out var file))
            Known[key] = file = $"{Folder}Mat_Reflection{BlendVariant(blend)}{CullVariant(culling)}.gdshader";
        return file!;
    }

    public static string? Reflection(BlendMode blend, Culling culling, bool depthOffset)
    {
        if (!depthOffset)
            return null;
        long key = Key(10, (int)blend, (int)culling);
        if (!Known.TryGetValue(key, out var source))
            Known[key] = source = ReflectionText(blend, culling, true);
        return source;
    }

    internal static string ReflectionText(BlendMode blend, Culling culling, bool depthOffset)
    {
        var sb = new StringBuilder("shader_type spatial;\nrender_mode unshaded, fog_disabled, ");
        sb.Append(blend switch
        {
            BlendMode.Alpha or BlendMode.Transparent => "blend_mix, depth_prepass_alpha",
            BlendMode.Additive => "blend_add, depth_draw_never",
            BlendMode.Multiply => "blend_mul, depth_draw_never",
            _ => "blend_mix",
        }).Append(", ").Append(CullMode(culling)).Append(";\n");
        if (RenderModeText.IsBlended(blend))
            sb.Append("#define TRANSPARENT_PASS\n");
        if (depthOffset)
            sb.Append("#define DEPTH_OFFSET\n");
        sb.Append("#include \"res://Shaders/Reflection_Core.gdshaderinc\"\n");
        return sb.ToString();
    }

    // same suffixes the shipped files use
    private static string BlendVariant(BlendMode blend) => blend switch
    {
        BlendMode.Additive => "Add",
        BlendMode.Multiply => "Mul",
        BlendMode.Alpha or BlendMode.Transparent => "Alpha",
        _ => string.Empty
    };

    private static string CullVariant(Culling culling) => culling switch
    {
        Culling.Front => "FrontCull",
        Culling.None => "DoubleSided",
        _ => string.Empty
    };

    private static string CullMode(Culling culling) => culling switch
    {
        Culling.Front => "cull_front",
        Culling.None => "cull_disabled",
        _ => "cull_back"
    };
}
