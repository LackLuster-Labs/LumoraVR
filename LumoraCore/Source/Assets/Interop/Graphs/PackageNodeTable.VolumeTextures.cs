// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Assets.Interop;

// volume references use the StoredVolumeTexture imported beside the slice strip - xlinka
internal static partial class PackageNodeTable
{
    private static void TailVolume()
    {
        // unwired position hits no texel in the package and reads clear
        Map("GetTexture3D_Pixel", "GetTexturePixel", "volumeTexture,int3,int", ins: "Texture=texture Position=texel MipLevel=mip", outs: "=color",
            values: "Position=[-1,-1,-1]");

        // the packages sample puts the first and last texel centres at 0 and 1 and clamps past them, ours puts them
        // half a texel in, of course, so uvw is remapped to (uvw (n - 1) + 0.5) / n, n = size per axis -xlinka
        On("SampleTexture3D_UVW", s =>
        {
            string sample = s.Add("SampleTextureUV", "volumeTexture,float3,textureWrapMode,textureFilter,int");
            s.In("Texture", sample, "texture");
            s.Set(sample, "wrap", "Clamp");
            s.Out("", sample, "color");
            if (!s.Wired("UVW"))
                return;
            string info = s.Add("TextureInfo", "volumeTexture");
            s.In("Texture", info, "texture");
            string size = s.Add("ToFloat", "int3");
            s.Wire(info, "size", size, "value");
            string span = s.Add("Subtract", "float3,float3");
            s.Wire(size, "result", span, "a");
            s.Set(span, "b", new[] { 1d, 1d, 1d });
            string spread = s.Add("Multiply", "float3,float3");
            s.In("UVW", spread, "a");
            s.Wire(span, "result", spread, "b");
            string centred = s.Add("Add", "float3,float3");
            s.Wire(spread, "result", centred, "a");
            s.Set(centred, "b", new[] { 0.5d, 0.5d, 0.5d });
            string onto = s.Add("Divide", "float3,float3");
            s.Wire(centred, "result", onto, "a");
            s.Wire(size, "result", onto, "b");
            s.Wire(onto, "result", sample, "uvw");
        });

        // nothing loaded reads -1 for size and mips in the package
        // the format is our own kind, nothing in the package reads it
        On("Texture3D_Format", s =>
        {
            string info = s.Add("TextureInfo", "volumeTexture");
            s.In("Texture", info, "texture");
            if (s.IsRead("Size"))
            {
                string size = s.Add("Conditional", "int3");
                s.Wire(info, "readable", size, "condition");
                s.Wire(info, "size", size, "whenTrue");
                s.Set(size, "whenFalse", new[] { -1d, -1d, -1d });
                s.Out("Size", size, "result");
            }
            if (s.IsRead("MipMapCount"))
            {
                string mips = s.Add("Conditional", "int");
                s.Wire(info, "readable", mips, "condition");
                s.Wire(info, "mips", mips, "whenTrue");
                s.Set(mips, "whenFalse", -1d);
                s.Out("MipMapCount", mips, "result");
            }
            if (s.IsRead("Format"))
                s.Problem("its texture format has no counterpart here, so what reads it reads nothing");
            s.OutConstant("Format", null);
        });
    }
}
