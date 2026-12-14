// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Assets.Interop.Shaders;

public static class PackageShaderLocale
{
    public static LocaleText Summary(int own, int fallback)
        => "Import.PackageShader.Summary".AsLocale(
            "{0, plural, one {# material keeps its own shader} other {# materials keep their own shader}}, {1, plural, one {# fell back to ours} other {# fell back to ours}}",
            own, fallback);
    public static LocaleText FellBack(string list) => "Import.PackageShader.FellBack".AsLocale("Drawn with our materials instead: {0}", list);
    public static LocaleText Approximated(string list) => "Import.PackageShader.Approximated".AsLocale("Converted, with some parts approximated: {0}", list);
    public static LocaleText Converted(string shader) => "Import.PackageShader.Converted".AsLocale("Its own shader, converted from {0}", shader);
    public static LocaleText ConvertedWith(string shader, string notes) => "Import.PackageShader.ConvertedWith".AsLocale("Its own shader, converted from {0}. Approximated: {1}", shader, notes);
    public static LocaleText ConvertedPasses(string shader, int passes) => "Import.PackageShader.ConvertedPasses".AsLocale("Its own shader in {1} passes, converted from {0}", shader, passes);
    public static LocaleText ConvertedPassesWith(string shader, int passes, string notes)
        => "Import.PackageShader.ConvertedPassesWith".AsLocale("Its own shader in {1} passes, converted from {0}. Approximated: {2}", shader, passes, notes);
    public static LocaleText MultiPass(int materials)
        => "Import.PackageShader.MultiPass".AsLocale("{0, plural, one {# material draws its shader in several passes} other {# materials draw their shader in several passes}}", materials);
    public static LocaleText Kept(string shader, string reason) => "Import.PackageShader.Kept".AsLocale("Drawn with our material in place of {0}: {1}", shader, reason);
    public static readonly LocaleText LitNative = "Import.PackageShader.LitNative".AsLocale("its lighting needs the scene's lights, and it reads like a material we draw with them");
    public static readonly LocaleText Unreadable = "Import.PackageShader.Unreadable".AsLocale("its shader file could not be read");
    public static readonly LocaleText Unstored = "Import.PackageShader.Unstored".AsLocale("its converted source could not be stored");
}
