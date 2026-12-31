// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Text.RegularExpressions;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Components.UI;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

internal static class CardFace
{
    private const float Height = 48f;
    private const float StartWidth = 120f;
    private const float WordsLeft = 16f;
    private const float WordsRight = 10f;
    private const float SwatchSpace = 46f;
    private const int MostCharacters = 40;
    private const float PictureHeight = 112f;
    private const float PictureSide = 96f;
    private const float PictureLeft = 16f;
    private const float PointerGap = 24f;

    // a table line shows in each machine's language, a line too long for the card is cut once in English like any name
    public static void Build(Slot slot, color accent, in LocaleText label, color? swatch = null, Lumora.Core.Assets.IAssetProvider<Lumora.Core.Assets.TextureAsset>? picture = null)
    {
        var text = Build(slot, accent, LocaleManager.ResolveEnglish(in label), swatch, picture);
        if (label.IsKey && text.RichText.Value)
            LocaleTextRegistry.Bind(text, in label);
    }

    public static Text Build(Slot slot, color accent, string label, color? swatch = null, Lumora.Core.Assets.IAssetProvider<Lumora.Core.Assets.TextureAsset>? picture = null)
    {
        float height = picture != null ? PictureHeight : Height;
        var rect = slot.AttachComponent<RectTransform>();
        rect.AnchorMin.Value = new float2(0.5f, 0.5f);
        rect.AnchorMax.Value = new float2(0.5f, 0.5f);
        Place(rect, height, carried: false);

        var canvas = slot.AttachComponent<Canvas>();
        canvas.SizeCollider.Value = true;
        // in userspace the dash and its panels draw past the depth buffer over anything world-kind so a card made
        // there
        // has to be an overlay itself or it hides behind the bloody panel it came from -xlinka
        bool overlay = slot.World?.IsUserspace == true;
        if (overlay)
        {
            canvas.Overlay.Value = true;
            canvas.TakesBeamFirst = true;
        }

        if (slot.GetComponent<Grabbable>() is { } grabbable)
        {
            grabbable.OnLocalGrabbed += _ => SetCarried(canvas, rect, height, carried: true);
            grabbable.OnLocalReleased += _ => SetCarried(canvas, rect, height, carried: false);
        }

        slot.GetOrAttachComponent<UITheme>();

        var layout = slot.AttachComponent<LayeredLayout>();
        layout.PaddingLeft.Value = WordsLeft + (picture != null ? PictureLeft + PictureSide : 0f);
        layout.PaddingRight.Value = WordsRight + (swatch.HasValue ? SwatchSpace : 0f);
        layout.HorizontalAlignment.Value = LayoutAlignment.Start;
        var fit = slot.AttachComponent<SizeToContent>();
        fit.Width.Value = ContentFit.Preferred;

        var ui = new UIBuilder(slot);
        InspectorUI.ApplyTheme(ui, slot);

        var backing = ui.Panel(InspectorUI.HeaderColor);
        backing.Slot.AttachComponent<SkipLayout>();
        InspectorUI.FillParent(backing.RectTransform!);
        // the backing writes depth like a panels does so held in front of a panel the rows drawn after it fall behind
        // it
        // instead of painting over it. behind one the panels own backing cuts it -xlinka
        var depth = slot.AttachComponent<Lumora.Core.Assets.UIUnlitMaterial>();
        depth.DepthWrite.Value = Lumora.Core.Assets.ZWrite.On;
        if (overlay)
            depth.DepthTest.Value = Lumora.Core.Assets.ZTest.Always;
        backing.Material.Target = depth;
        // New background to locally render on top of UI without syncing to other players
        var top = ui.Panel(InspectorUI.HeaderColor);
        top.Slot.AttachComponent<SkipLayout>();
        InspectorUI.FillParent(top.RectTransform!);

        var bar = ui.Panel(accent);
        bar.Slot.AttachComponent<SkipLayout>();
        var barRect = bar.RectTransform!;
        barRect.AnchorMin.Value = float2.Zero;
        barRect.AnchorMax.Value = new float2(0f, 1f);
        barRect.OffsetMin.Value = float2.Zero;
        barRect.OffsetMax.Value = new float2(8f, 0f);

        if (picture != null)
        {
            var well = ui.Panel(new color(0.03f, 0.03f, 0.06f, 1f));
            well.Slot.AttachComponent<SkipLayout>();
            var wellRect = well.RectTransform!;
            wellRect.AnchorMin.Value = new float2(0f, 0.5f);
            wellRect.AnchorMax.Value = new float2(0f, 0.5f);
            wellRect.OffsetMin.Value = new float2(PictureLeft, -PictureSide * 0.5f);
            wellRect.OffsetMax.Value = new float2(PictureLeft + PictureSide, PictureSide * 0.5f);
            var thumb = InspectorUI.TextureWell(well.Slot);
            thumb.PreserveAspect.Value = true;
            thumb.Texture.Target = picture;
        }

        if (swatch is { } shown)
        {
            var chip = ui.Panel(shown);
            chip.Slot.AttachComponent<SkipLayout>();
            var chipRect = chip.RectTransform!;
            chipRect.AnchorMin.Value = new float2(1f, 0.5f);
            chipRect.AnchorMax.Value = new float2(1f, 0.5f);
            chipRect.OffsetMin.Value = new float2(-46f, -17f);
            chipRect.OffsetMax.Value = new float2(-12f, 17f);
        }

        var text = ui.Text(label, InspectorUI.FontSize + 2f, InspectorUI.TextColor);
        text.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        text.WordWrap.Value = false;
        text.ClipToRect.Value = true;
        // names and values on a card are user content with inline style tags. past the limit its cut as plain text
        // cos a cut can land inside a tag
        text.RichText.Value = true;
        string plain = Regex.Replace(label, "<[^>]*>", string.Empty);
        if (plain.Length > MostCharacters)
        {
            text.RichText.Value = false;
            text.Content.Value = plain[..(MostCharacters - 3)] + "...";
        }
        return text;
    }

    private static void Place(RectTransform rect, float height, bool carried)
    {
        var corner = carried ? new float2(PointerGap, -PointerGap) : new float2(-StartWidth * 0.5f, height * 0.5f);
        rect.Pivot.Value = carried ? new float2(0f, 1f) : new float2(0.5f, 0.5f);
        rect.OffsetMin.Value = corner - new float2(0f, height);
        rect.OffsetMax.Value = corner + new float2(StartWidth, 0f);
    }

    private static void SetCarried(Canvas canvas, RectTransform rect, float height, bool carried)
    {
        if (canvas.IsDestroyed || canvas.World is not { } world) return;
        // Slot goes to the center of the card upon release
        if (!carried) canvas.Slot.GlobalPosition = canvas.Slot.LocalPointToGlobal(canvas.CanvasToLocal(rect.BoundingRect.Center));
        Place(rect, height, carried);
        if (world.IsUserspace) return;
        // The card renders on top of other UI elements ONLY for the user holding it
        canvas.Exclusive.Target = carried ? world.LocalUser! : null!;
        canvas.Overlay.Value = carried;
    }
}
