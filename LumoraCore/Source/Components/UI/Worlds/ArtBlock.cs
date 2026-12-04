// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core.Assets;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI.Worlds;

internal sealed class ArtBlock
{
    private const float WholeInset = 6f;

    public readonly Slot Root;

    private readonly Slot _placeholder;
    private readonly GradientPanel _placeholderFill;
    private readonly Text _placeholderLetter;
    private readonly Slot _imageSlot;
    private readonly RawImage _image;

    private IAssetProvider<TextureAsset>? _texture;

    public bool ShowsLetter = true;

    public ArtBlock(BrowserParts parts, Slot parent, float radius, float letterSize, float inset)
    {
        Root = parent.AddSlot("Art");
        // inset by exactly the frame outline thickness so the picture sits on the inner fill and the outline stays a visible ring
        BrowserParts.Inset(Root.AttachComponent<RectTransform>(), inset);
        BrowserParts.Panel(Root, color.White, radius);
        var mask = Root.AttachComponent<Mask>();
        mask.StencilMasking.Value = true;
        mask.ShowShape.Value = false;

        _placeholder = BrowserParts.Child(Root, "Placeholder");
        _placeholderFill = _placeholder.AttachComponent<GradientPanel>();
        _placeholderLetter = parts.Label(_placeholder, string.Empty, letterSize, DashTheme.TextMuted,
            BrowserParts.Weight.Bold, TextHorizontalAlignment.Center);

        _imageSlot = BrowserParts.Child(Root, "Image");
        _image = _imageSlot.AttachComponent<RawImage>();
        _imageSlot.ActiveSelf.Value = false;
    }

    public void SetPlaceholder(WorldMode? mode, string displayName)
    {
        var top = mode.HasValue ? DashTheme.ModeTint(mode.Value) : DashTheme.Surface;
        // knocked down to 42%, a full mode tint behind a name reads as a warning banner
        var tinted = new color(top.r * 0.42f, top.g * 0.42f, top.b * 0.42f, 1f);
        BrowserParts.SetColor(_placeholderFill.TopLeft, tinted);
        BrowserParts.SetColor(_placeholderFill.TopRight, tinted);
        BrowserParts.SetColor(_placeholderFill.BottomLeft, DashTheme.Field);
        BrowserParts.SetColor(_placeholderFill.BottomRight, DashTheme.Field);
        BrowserParts.SetText(_placeholderLetter, InitialOf(displayName));
    }

    public bool SetTexture(IAssetProvider<TextureAsset>? texture, bool whole = false)
    {
        if (!ReferenceEquals(texture, _texture))
        {
            _texture = texture;
            _image.Texture.Target = texture!;
        }
        var asset = _image.Texture.Asset;
        bool hasArt = texture != null && asset != null && asset.Width > 0 && asset.Height > 0;
        BrowserParts.SetActive(_imageSlot, hasArt);
        BrowserParts.SetActive(_placeholder, !hasArt || whole);
        BrowserParts.SetActive(_placeholderLetter.Slot, !hasArt && ShowsLetter);
        if (!hasArt)
            return texture == null;

        if (_image.PreserveAspect.Value != whole)
            _image.PreserveAspect.Value = whole;
        // a cropped picture is cropped by the image itself, for the box it has at every layout
        if (_image.Cover.Value == whole)
            _image.Cover.Value = !whole;
        if (_image.UVRect.Value != Rect.UnitRect)
            _image.UVRect.Value = Rect.UnitRect;
        float inset = whole ? WholeInset : 0f;
        var imageRect = _imageSlot.GetComponent<RectTransform>()!;
        if (imageRect.OffsetMin.Value.y != inset)
            BrowserParts.Inset(imageRect, inset);
        return true;
    }

    private static string InitialOf(string name)
    {
        for (int i = 0; i < name.Length; i++)
        {
            if (!char.IsWhiteSpace(name[i]))
                return System.Globalization.StringInfo.GetNextTextElement(name, i).ToUpperInvariant();
        }
        return "?";
    }
}
