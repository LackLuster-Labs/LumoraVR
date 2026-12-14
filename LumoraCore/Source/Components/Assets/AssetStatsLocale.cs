// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Assets;

public static class AssetStatsLocale
{
    public static readonly LocaleText NoUrl = "Inspector.Asset.NoUrl".AsLocale("no URL");
    public static readonly LocaleText NotLoaded = "Inspector.Asset.NotLoaded".AsLocale("not loaded");
    public static readonly LocaleText CardOnly = "Inspector.Asset.CardOnly".AsLocale("on the graphics card only");
    public static readonly LocaleText NoReport = "Inspector.VolumeTexture.NoReport".AsLocale("renderer has not reported yet");
    public static readonly LocaleText Size = "Inspector.VolumeTexture.Size".AsLocale("Size");
    public static readonly LocaleText Format = "Inspector.VolumeTexture.Format".AsLocale("Format");
    public static readonly LocaleText Mips = "Inspector.VolumeTexture.Mips".AsLocale("Mips");
    public static readonly LocaleText Source = "Inspector.Asset.Source".AsLocale("Source");
    public static readonly LocaleText Status = "Inspector.Asset.Status".AsLocale("Status");
    public static readonly LocaleText None = "Inspector.Asset.None".AsLocale("none");

    public static readonly LocaleText Texture = "Inspector.Texture.Label".AsLocale("Texture");
    public static readonly LocaleText Variant = "Inspector.Texture.Variant".AsLocale("Variant");
    public static LocaleText VariantCap(int pixels) => "Inspector.Texture.VariantCap".AsLocale("{0} px cap", pixels);
    public static readonly LocaleText SourceResolution = "Inspector.Texture.SourceResolution".AsLocale("source resolution");
    public static readonly LocaleText QualityCap = "Inspector.Texture.QualityCap".AsLocale("Quality cap");
    public static LocaleText Override(LocaleText size) => "Inspector.Texture.Override".AsLocale("{0} (override)", size);
    public static readonly LocaleText NotAnalyzed = "Inspector.Texture.NotAnalyzed".AsLocale("not analyzed");
    public static readonly LocaleText Alpha = "Inspector.Texture.Alpha".AsLocale("Alpha");
    public static readonly LocaleText AlphaPresent = "Inspector.Texture.AlphaPresent".AsLocale("present (scanned)");
    public static readonly LocaleText AlphaNone = "Inspector.Texture.AlphaNone".AsLocale("none (scanned)");
    public static readonly LocaleText ColorSpace = "Inspector.Texture.ColorSpace".AsLocale("Color space");
    public static readonly LocaleText SrgbDeclared = "Inspector.Texture.SrgbDeclared".AsLocale("sRGB (declared)");
    public static readonly LocaleText LinearDeclared = "Inspector.Texture.LinearDeclared".AsLocale("linear (declared)");
    public static readonly LocaleText NotDeclared = "Inspector.Texture.NotDeclared".AsLocale("not declared");
    public static readonly LocaleText Marked = "Inspector.Texture.Marked".AsLocale("Marked");
    public static readonly LocaleText NormalMap = "Inspector.Texture.NormalMap".AsLocale("normal map");
    public static readonly LocaleText Range = "Inspector.Texture.Range".AsLocale("Range");
    public static readonly LocaleText Hdr = "Inspector.Texture.Hdr".AsLocale("HDR (half float, no resolution cap)");
    public static readonly LocaleText Stored = "Inspector.Texture.Stored".AsLocale("Stored");
    public static readonly LocaleText Decoded = "Inspector.Texture.Decoded".AsLocale("Decoded");
    public static readonly LocaleText NoFormat = "Inspector.Texture.NoFormat".AsLocale("renderer has not reported a format");
    public static readonly LocaleText CachedVariants = "Inspector.Texture.CachedVariants".AsLocale("Cached variants");
    public static readonly LocaleText NoneGenerated = "Inspector.Texture.NoneGenerated".AsLocale("none generated yet");

    public static readonly LocaleText Cubemap = "Inspector.Cubemap.Label".AsLocale("Cubemap");
    public static readonly LocaleText FaceSize = "Inspector.Cubemap.FaceSize".AsLocale("Face size");
    public static readonly LocaleText Requested = "Inspector.Cubemap.Requested".AsLocale("Requested");
    public static readonly LocaleText FromSource = "Inspector.Cubemap.FromSource".AsLocale("from source");
    public static LocaleText Picture(int width, int height, string layout) => "Inspector.Cubemap.Picture".AsLocale("{0}x{1} {2}", width, height, layout);
    public static LocaleText PictureAuto(int width, int height, string layout) => "Inspector.Cubemap.PictureAuto".AsLocale("{0}x{1} {2} (auto)", width, height, layout);
    public static readonly LocaleText NotFromPicture = "Inspector.Cubemap.NotFromPicture".AsLocale("not read from a picture");
    public static readonly LocaleText Generated = "Inspector.Cubemap.Generated".AsLocale("generated");
    public static readonly LocaleText Faces = "Inspector.Cubemap.Faces".AsLocale("Faces");
    public static readonly LocaleText NotAssembled = "Inspector.Cubemap.NotAssembled".AsLocale("not assembled");
    public static readonly LocaleText Assembled = "Inspector.Cubemap.Assembled".AsLocale("assembled");
    public static readonly LocaleText NoFaces = "Inspector.Cubemap.NoFaces".AsLocale("no faces assigned");
    public static LocaleText WaitingFor(string face) => "Inspector.Cubemap.WaitingFor".AsLocale("waiting for {0}", face);
    public static LocaleText Not8Bit(string face, string format) => "Inspector.Cubemap.Not8Bit".AsLocale("{0} is {1}, faces must be 8-bit", face, format);
    public static LocaleText WrongSize(string face, int width, int height, int size)
        => "Inspector.Cubemap.WrongSize".AsLocale("{0} is {1}x{2}, expected {3}x{3}", face, width, height, size);
    public static LocaleText SizeOutside(int size, int min, int max) => "Inspector.Cubemap.SizeOutside".AsLocale("face size {0} is outside {1}..{2}", size, min, max);
    public static readonly LocaleText Reading = "Inspector.Cubemap.Reading".AsLocale("reading the faces' pixels");
    public static readonly LocaleText ReadFailed = "Inspector.Cubemap.ReadFailed".AsLocale("a face's pixels could not be read back from its file");

    public static readonly LocaleText EditCurves = "Inspector.Animation.EditCurves".AsLocale("Edit curves");

    public static readonly LocaleText Shader = "Inspector.Shader.Label".AsLocale("Shader");
    public static readonly LocaleText NoShaderSource = "Inspector.Shader.NoSource".AsLocale("no shader source");
    public static LocaleText BuiltIn(string path) => "Inspector.Shader.BuiltIn".AsLocale("built-in ({0})", path);
    public static readonly LocaleText Sandbox = "Inspector.Shader.Sandbox".AsLocale("Sandbox");
    public static readonly LocaleText Passed = "Inspector.Shader.Passed".AsLocale("passed");
    public static readonly LocaleText Rejected = "Inspector.Shader.Rejected".AsLocale("REJECTED (not compiled)");
    public static readonly LocaleText Errors = "Inspector.Shader.Errors".AsLocale("Errors");
    public static LocaleText More(int count) => "Inspector.Shader.More".AsLocale("+{0} more", count);
    public static readonly LocaleText Warnings = "Inspector.Shader.Warnings".AsLocale("Warnings");
    public static readonly LocaleText ShaderType = "Inspector.Shader.Type".AsLocale("Shader type");
    public static readonly LocaleText Unknown = "Inspector.Shader.Unknown".AsLocale("unknown");
    public static readonly LocaleText Uniforms = "Inspector.Shader.Uniforms".AsLocale("Uniforms");
    public static readonly LocaleText TextureSamples = "Inspector.Shader.TextureSamples".AsLocale("Texture samples");
    public static readonly LocaleText Loops = "Inspector.Shader.Loops".AsLocale("Loops");
    public static LocaleText LoopCount(int loops, int bound) => "Inspector.Shader.LoopCount".AsLocale("{0} (max bound {1})", loops, bound);
    public static readonly LocaleText TextureVram = "Inspector.Shader.TextureVram".AsLocale("Texture VRAM");
    public static LocaleText TexturesAll(string bytes, int count)
        => "Inspector.Shader.TexturesAll".AsLocale("{0} ({1} tex)", bytes, count);
    public static LocaleText TexturesMeasured(string bytes, int measured, int count)
        => "Inspector.Shader.TexturesMeasured".AsLocale("{0} ({1}/{2} tex measured)", bytes, measured, count);
    public static readonly LocaleText ReferencedBy = "Inspector.Shader.ReferencedBy".AsLocale("Referenced by");
    public static readonly LocaleText Passes = "Inspector.Shader.Passes".AsLocale("Extra passes");
    public static LocaleText PassesDrawn(int drawn, int count) => "Inspector.Shader.PassesDrawn".AsLocale("{0} of {1} drawn", drawn, count);
    public static LocaleText PassNumber(int number) => "Inspector.Shader.PassNumber".AsLocale("Pass {0}", number);
    public static readonly LocaleText PassLoading = "Inspector.Shader.PassLoading".AsLocale("source still loading");
    public static LocaleText PassOverCount(int max) => "Inspector.Shader.PassOverCount".AsLocale("past the pass limit ({0} after the main one)", max);
    public static LocaleText PassOverUniforms(int count, int max)
        => "Inspector.Shader.PassOverUniforms".AsLocale("too many uniforms with the passes before it ({0}, max {1})", count, max);
    public static readonly LocaleText NotEditable = "Inspector.Shader.NotEditable".AsLocale("Not editable");
    public static LocaleText NotEditableType(string name, string type)
        => "Inspector.Shader.NotEditableType".AsLocale("{0} ({1}): this type can't be set on a material", name, type);
    public static LocaleText NotEditableSize(string name, string type)
        => "Inspector.Shader.NotEditableSize".AsLocale("{0} ({1}): the array size has to be a plain number", name, type);

    public static readonly LocaleText Graph = "Inspector.ShaderGraph.Graph".AsLocale("Graph");
    public static LocaleText GraphState(bool open, int nodes, bool off)
        => "Inspector.ShaderGraph.State".AsLocale(
            "{0, select, open {open} other {closed}}, {1, plural, one {# node} other {# nodes}}{2, select, off {, switched off: the material keeps its last shader} other {}}",
            open ? "open" : "closed", nodes, off ? "off" : "on");
    public static readonly LocaleText NotCompiledHere = "Inspector.ShaderGraph.NotCompiledHere".AsLocale("not compiled here yet");
    public static readonly LocaleText Compiled = "Inspector.ShaderGraph.Compiled".AsLocale("compiled");
    public static LocaleText Problems(int count)
        => "Inspector.ShaderGraph.Problems".AsLocale("{0, plural, one {# problem, wearing the last good one} other {# problems, wearing the last good one}}", count);
    public static readonly LocaleText Properties = "Inspector.ShaderGraph.Properties".AsLocale("Properties");
    public static readonly LocaleText TextureReads = "Inspector.ShaderGraph.TextureReads".AsLocale("Texture reads");
    public static readonly LocaleText CloseGraph = "Inspector.ShaderGraph.Close".AsLocale("Close graph");
    public static readonly LocaleText OpenGraph = "Inspector.ShaderGraph.Open".AsLocale("Open graph");

    public static readonly LocaleText NoData = "AudioClip.Edit.Detail.NoData".AsLocale("no data arrived");
    public static readonly LocaleText TooLarge = "AudioClip.Edit.Detail.TooLarge".AsLocale("this file is far too large to load as a clip.");
}
