// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Avatar;

// a titled plate is the staff plate in the titles colours. the ring turns to the second titles colour round the loop,
// with one title to a colour of its own. sRGB here, the shaders take their uniforms that way -xlinka
public readonly record struct TitlePaint(float4 Hue, float4 Deep, float4 Tail, float4 Top, float4 Bottom, float4 Sheen,
    color Rim, color Fill, color Ink, colorHDR Glint);

public static class StaffTitleLook
{
    private static (float4 Hue, float4 Deep) Pair(string id) => id switch
    {
        "adm" => (new float4(1f, 0.835f, 0.29f, 1f), new float4(1f, 0.5f, 0.12f, 1f)),
        "dev" => (new float4(0.64f, 0.49f, 1f, 1f), new float4(0.33f, 0.27f, 1f, 1f)),
        "cm" => (new float4(1f, 0.43f, 0.78f, 1f), new float4(0.72f, 0.3f, 1f, 1f)),
        "qa" => (new float4(1f, 0.66f, 0.2f, 1f), new float4(0.96f, 0.33f, 0.22f, 1f)),
        "smod" => (new float4(0.26f, 0.45f, 1f, 1f), new float4(0.5f, 0.3f, 1f, 1f)),
        "mod" => (new float4(0.31f, 0.64f, 1f, 1f), new float4(0.24f, 0.86f, 1f, 1f)),
        "jmod" => (new float4(0.24f, 0.86f, 0.69f, 1f), new float4(0.18f, 0.62f, 0.95f, 1f)),
        "ctr" => (new float4(1f, 0.3f, 0.3f, 1f), new float4(1f, 0.55f, 0.2f, 1f)),
        _ => (new float4(0.36f, 0.84f, 0.92f, 1f), new float4(0.5f, 0.28f, 1f, 1f)),
    };

    public static TitlePaint Of(string? id)
    {
        var (hue, deep) = Pair(id ?? string.Empty);
        var tail = Mix(hue, 0.45f);
        var top = new float4(hue.x * 0.28f + 0.03f, hue.y * 0.28f + 0.03f, hue.z * 0.28f + 0.08f, 1f);
        var bottom = new float4(hue.x * 0.07f + 0.02f, hue.y * 0.07f + 0.02f, hue.z * 0.07f + 0.04f, 1f);
        var fill = Mix(hue, 0.12f);
        float light = 0.2126f * fill.x + 0.7152f * fill.y + 0.0722f * fill.z;
        var ink = light > 0.55f ? new color(0.03f, 0.05f, 0.14f, 1f) : new color(1f, 1f, 1f, 1f);
        var glint = Mix(hue, 0.3f);
        return new TitlePaint(hue, deep, tail, top, bottom, Mix(hue, 0.75f),
            new color(hue.x, hue.y, hue.z, 0.95f).ToLinear(), new color(fill.x, fill.y, fill.z, 1f).ToLinear(), ink.ToLinear(),
            new colorHDR(glint.x, glint.y, glint.z, 1f));
    }

    // the tag under the name, same in every language like QA
    public static string Tag(string id) => id.ToUpperInvariant();

    public static LocaleText Name(string id) => id switch
    {
        "adm" => "Staff.Title.Adm".AsLocale("Administrator"),
        "dev" => "Staff.Title.Dev".AsLocale("Developer"),
        "cm" => "Staff.Title.Cm".AsLocale("Community Manager"),
        "qa" => "Staff.Title.Qa".AsLocale("Quality Assurance"),
        "smod" => "Staff.Title.Smod".AsLocale("Senior Moderator"),
        "mod" => "Staff.Title.Mod".AsLocale("Moderator"),
        "jmod" => "Staff.Title.Jmod".AsLocale("Junior Moderator"),
        "ctr" => "Staff.Title.Ctr".AsLocale("Contributor"),
        _ => LocaleText.Plain(id),
    };

    private static float4 Mix(in float4 c, float toWhite)
        => new float4(c.x + (1f - c.x) * toWhite, c.y + (1f - c.y) * toWhite, c.z + (1f - c.z) * toWhite, 1f);
}
