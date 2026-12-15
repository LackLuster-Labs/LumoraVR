// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Components.UI;
using Lumora.Core.Math;

namespace Lumora.Core.Assets.Interop.Unity;

// the package stores a dropdowns open list as a switched off child. our Dropdown builds its own list, so that
// child is only read for its look and never built into the world - xlinka
internal static class UnityWorldDropdowns
{
    // a space, with an empty Placeholder the Dropdown picks the first option
    private const string NoWords = " ";

    private static long Id(UnityDocument d, string key) => d[key]?.Ref.FileId ?? 0;

    // no caption and no list, such a dropdown only stores options for a script
    public static bool IsBare(UnityDocument d) => Id(d, "m_Template") == 0 && Id(d, "m_CaptionText") == 0 && Id(d, "m_CaptionImage") == 0;

    public static IEnumerable<long> Links(UnityDocument d)
    {
        foreach (var key in new[] { "m_Template", "m_CaptionText", "m_CaptionImage", "m_Placeholder", "m_ItemText", "m_ItemImage" })
            yield return Id(d, key);
    }

    private static IEnumerable<UnityNode> Options(UnityDocument d)
        => d["m_Options"]?["m_Options"] is UnitySeq options ? options.Items : Array.Empty<UnityNode>();

    public static IEnumerable<UnityRef> Pictures(UnityDocument d)
    {
        foreach (var option in Options(d))
            if (option["m_Image"]?.Ref is { Guid.Length: > 0 } picture && !string.Equals(picture.Guid, UnityWorldUi.BuiltinGuid, StringComparison.OrdinalIgnoreCase))
                yield return picture;
    }

    // has to run before anything is built or fetched for the list. list.Parent stays set on
    // purpose, Look needs it for the units
    public static void Cut(UnityWorldNode node, UnityDocument d)
    {
        if (node.UiLinks?.GetValueOrDefault(Id(d, "m_Template")) is not { Parent: { } parent } list)
            return;
        for (var n = node; n != null; n = n.Parent)
            if (ReferenceEquals(n, list))
                return;
        parent.Children.Remove(list);
    }

    public static void Add(UnityWorldNode node, UnityDocument d, Slot slot, Func<UnityRef, Helio.UI.Sprite?> picture)
    {
        // no default look on attach, the graphics from the package are the look
        var dropdown = slot.GetComponent<Helio.UI.Dropdown>() ?? slot.AttachComponent<Helio.UI.Dropdown>(runOnAttachBehavior: false);
        dropdown.HoldsPlace.Value = true;
        // the real hint text is set in Link, but without a Placeholder here the Dropdown picks the first option
        if (Id(d, "m_Placeholder") != 0)
            dropdown.Placeholder.Value = NoWords;
        int at = d["m_Value"]?.Int() ?? 0;
        bool several = (d["m_MultiSelect"]?.Int() ?? 0) != 0;
        var pictures = new List<Helio.UI.Sprite?>();
        foreach (var option in Options(d))
        {
            int index = dropdown.Options.Count;
            var words = option["m_Text"]?.Text ?? string.Empty;
            dropdown.Options.Add(words);
            // multi select stores its value as a bit mask, one bit per option
            if (several)
                dropdown.Ticked.Add(index < 32 && (at >> index & 1) != 0);
            else if (index == at)
                dropdown.Value.Value = words;
            pictures.Add(option["m_Image"]?.Ref is { Guid.Length: > 0 } reference ? picture(reference) : null);
        }
        if (pictures.Exists(p => p != null))
            foreach (var one in pictures)
                dropdown.Pictures.Add(one);
        dropdown.Multiple.Value = several;
        dropdown.Selected.Value = several ? -1 : at;
        dropdown.Interactable.Value = (d["m_Interactable"]?.Int(1) ?? 1) != 0 && UnityWorldUi.Groups(node).Interactable;
        dropdown.Enabled.Value = (d["m_Enabled"]?.Int(1) ?? 1) != 0;
    }

    public static void Link(UnityDocument d, Slot slot, Func<long, UnityWorldNode?> nodeOf)
    {
        if (slot.GetComponent<Helio.UI.Dropdown>() is not { } dropdown)
            return;
        var words = nodeOf(Id(d, "m_CaptionText"))?.Slot?.GetComponent<Helio.UI.Text>();
        if (words != null)
            dropdown.Label.DriveTarget(words.Content);
        // our Dropdown shows the hint in its own label while nothing is picked, so the
        // packages hint object is switched off
        if (nodeOf(Id(d, "m_Placeholder"))?.Slot is { } hint)
        {
            dropdown.Placeholder.Value = hint.GetComponent<Helio.UI.Text>()?.Content.Value is { Length: > 0 } asks ? asks : NoWords;
            hint.ActiveSelf.Value = false;
        }
        // an image seen edge on was disabled on purpose, leave it off
        if (nodeOf(Id(d, "m_CaptionImage"))?.Slot?.GetComponent<Helio.UI.Image>() is { Enabled.Value: true } shown)
        {
            shown.Texture.Target = null!;
            shown.UVRect.Value = Rect.UnitRect;
            shown.NineSlice.Value = false;
            dropdown.Picture.DriveTarget(shown.Sprite);
            dropdown.PictureShown.DriveTarget(shown.Enabled);
        }
        Look(dropdown, slot, words, nodeOf(Id(d, "m_Template")), nodeOf(Id(d, "m_ItemText")), nodeOf(Id(d, "m_ItemImage")));
    }

    private static void Look(Helio.UI.Dropdown dropdown, Slot slot, Helio.UI.Text? caption, UnityWorldNode? list, UnityWorldNode? itemText, UnityWorldNode? itemImage)
    {
        var words = First(itemText, d => UnityWorldUi.IsText(d) || UnityWorldUi.IsRichText(d));
        float size = words != null ? UnityWorldUi.FontSize(words) * UnityWorldUi.UnitsOf(itemText!).y : caption?.Size.Value ?? 0f;
        if (size > 0f && float.IsFinite(size))
        {
            dropdown.TextSize.Value = size;
            dropdown.RowHeight.Value = size * 2f;
        }
        var text = words != null ? UnityWorldUi.Tinted(itemText!, words, UnityWorldUi.TextColour(words)) : caption?.Color.Value ?? DashTheme.Text;
        text = text.WithAlpha(1f);

        var (row, toggle) = Row(list);
        if (row != null)
        {
            float high = UnityWorldUi.Size(row).y * UnityWorldUi.UnitsOf(row).y;
            if (high >= size)
                dropdown.RowHeight.Value = high;
            float all = UnityWorldUi.Size(list!).y * UnityWorldUi.UnitsOf(list!).y;
            if (all > 0f)
                dropdown.RowsShown.Value = System.Math.Clamp((int)(all / dropdown.RowHeight.Value), 3, 20);
        }

        // a row plate is drawn over the list plate, blend both to get the colour behind the words
        color? back = Plate(list, First(list, UnityWorldUi.IsImage));
        if (toggle != null && Named(row!, Id(toggle, "m_TargetGraphic")) is { } plate && Plate(plate.Node, plate.Graphic) is { } over)
            back = back is { } under ? color.Lerp(under, over.WithAlpha(MathF.Max(under.a, over.a)), over.a) : over;
        if (list == null && slot.GetComponent<Helio.UI.Image>() is { } own)
            back = own.Tint.Value;
        // no usable list colour, its a picture, missing or too close to the text colour, so use a plain one
        if (back is not { } shade || shade.a < 0.5f || !Reads(shade, text))
            shade = Light(text) > 0.25f ? DashTheme.Surface : new color(0.9f, 0.9f, 0.9f, 1f);
        dropdown.ListTint.Value = shade;
        dropdown.TextTint.Value = text;

        var pick = text;
        if (toggle != null && Named(row!, Id(toggle, "graphic")) is { } mark && UnityWorldUi.IsImage(mark.Graphic))
        {
            var tint = UnityWorldUi.Inked(mark.Graphic, UnityWorldUi.Colour(mark.Graphic["m_Color"])).WithAlpha(1f);
            if (Reads(shade, tint))
                pick = tint;
        }
        dropdown.PickTint.Value = pick;
        if (First(itemImage, UnityWorldUi.IsImage) is { } picture)
            dropdown.PictureTint.Value = UnityWorldUi.Colour(picture["m_Color"]);
    }

    private static UnityDocument? First(UnityWorldNode? node, Func<UnityDocument, bool> kind)
    {
        if (node?.Components != null)
            foreach (var d in node.Components)
                if (!d.Stripped && kind(d))
                    return d;
        return null;
    }

    private static (UnityWorldNode? Node, UnityDocument? Toggle) Row(UnityWorldNode? list)
    {
        if (list == null)
            return (null, null);
        foreach (var node in UnityWorldScene.All(list.Children))
            if (First(node, UnityWorldUi.IsToggle) is { } toggle)
                return (node, toggle);
        return (null, null);
    }

    private static (UnityWorldNode Node, UnityDocument Graphic)? Named(UnityWorldNode row, long id)
    {
        if (id != 0)
            foreach (var node in UnityWorldScene.All(new List<UnityWorldNode> { row }))
                if (First(node, d => d.FileId == id) is { } graphic)
                    return (node, graphic);
        return null;
    }

    // null where a picture from the package decides the fill
    private static color? Plate(UnityWorldNode? node, UnityDocument? d)
    {
        if (node == null || d == null || !UnityWorldUi.IsImage(d) || (d["m_Enabled"]?.Int(1) ?? 1) == 0)
            return null;
        var tint = UnityWorldUi.Tinted(node, d, UnityWorldUi.Colour(d["m_Color"]));
        bool pictured = d["m_Sprite"]?.Ref is { Guid.Length: > 0 } sprite && !string.Equals(sprite.Guid, UnityWorldUi.BuiltinGuid, StringComparison.OrdinalIgnoreCase);
        return pictured && Light(tint) > 0.25f ? null : tint;
    }

    private static float Light(in color c) => 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;

    private static bool Reads(in color back, in color front)
    {
        float a = Light(back) + 0.05f, b = Light(front) + 0.05f;
        return MathF.Max(a, b) / MathF.Min(a, b) >= 1.7f;
    }
}
