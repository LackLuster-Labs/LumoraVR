// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Lumora.Core.Math;
using Lumora.Core.Persistence;

namespace Lumora.Core.Assets.Interop;

// glyph method comes from the atlas and canvas text style applies through StyleFromUITextK4 - xlinka
public static partial class PackageMemberMapper
{
    // members aliased to this never land by name, ApplyMatsText handles them
    private const string HandledMatsText = "\u0000matst";

    private sealed record UITextLookMats(float OffsetFactor, float OffsetUnits, bool AutoBackground, colorHDR? Background);

    private static readonly ConditionalWeakTable<UITextMaterial, UITextLookMats> UITextLooksMats = new();

    static void MemberAliasesMatsText(Dictionary<string, Dictionary<string, string>> table)
    {
        MergeMats(table, "TextMaterial", ("FontAtlas", "GlyphAtlas"), ("GlyphRenderMethod", HandledMatsText));
        MergeMats(table, "UITextMaterial", ("FontAtlas", "GlyphAtlas"), ("GlyphRenderMethod", HandledMatsText),
            ("OffsetFactor", HandledMatsText), ("OffsetUnits", HandledMatsText),
            ("AutoBackgroundColor", HandledMatsText), ("BackgroundColor", HandledMatsText),
            ("Overlay", HandledMatsText), ("OverlayTint", HandledMatsText));
        MergeMats(table, "UIUnlitMaterial", ("Overlay", "TintHidden"), ("OverlayTint", "HiddenTint"),
            ("TextureMode", HandledMatsText));
    }

    static void ApplyMatsText(Component component, DataTreeDictionary data)
    {
        switch (component)
        {
            case TextMaterial text:
                WarnGlyphMethodMats(text, data);
                break;
            case UITextMaterial uiText:
                WarnGlyphMethodMats(uiText, data);
                var look = new UITextLookMats(
                    StoredMats(data, "OffsetFactor") is IConvertible factor and not string ? Convert.ToSingle(factor, System.Globalization.CultureInfo.InvariantCulture) : 0f,
                    StoredMats(data, "OffsetUnits") is IConvertible units and not string ? Convert.ToSingle(units, System.Globalization.CultureInfo.InvariantCulture) : 0f,
                    StoredMats(data, "AutoBackgroundColor") is not false,
                    StoredColorMats(data, "BackgroundColor"));
                UITextLooksMats.AddOrUpdate(uiText, look);
                if (StoredMats(data, "Overlay") is true)
                    Logging.Logger.Warn($"Package import: UITextMaterial on '{component.Slot?.Name}' tints its letters where they are hidden; text here has no hidden tint, so they draw untinted.");
                break;
            case UIUnlitMaterial ui:
                if (StoredMats(data, "TextureMode") is string mode)
                {
                    ui.TextureMode.Value = mode == "NormalMap" ? UITextureMode.NormalMap : UITextureMode.Color;
                    // LerpColor blends two per-vertex colours, our canvas doesn't make that pair
                    if (mode == "LerpColor")
                        Logging.Logger.Warn($"Package import: UIUnlitMaterial on '{component.Slot?.Name}' blends two vertex colours by its picture; ours shows the picture's colours.");
                }
                break;
        }
    }

    private static void CarryUITextLookMats(UITextMaterial from, TextMaterial style)
    {
        if (!UITextLooksMats.TryGetValue(from, out var look))
            return;
        style.DepthOffsetSlope.Value = look.OffsetFactor;
        style.DepthOffsetUnits.Value = look.OffsetUnits;
        style.AutoBackground.Value = look.AutoBackground;
        if (look.Background is { } background)
            style.BackgroundColor.Value = background;
    }

    private static void WarnGlyphMethodMats(Component component, DataTreeDictionary data)
    {
        if (StoredMats(data, "GlyphRenderMethod") is string method && method != "MSDF")
            Logging.Logger.Warn($"Package import: {component.GetType().Name} on '{component.Slot?.Name}' asks for {method} glyphs; ours draw from the font's distance-field atlas.");
    }

    private static colorHDR? StoredColorMats(DataTreeDictionary data, string name)
        => (data.TryGetNode(name) as DataTreeDictionary)?.TryGetNode("Data") is { } node
            && TryConvert(node, typeof(colorHDR), out var value, static url => url, name) && value is colorHDR colour
            ? colour
            : null;
}
