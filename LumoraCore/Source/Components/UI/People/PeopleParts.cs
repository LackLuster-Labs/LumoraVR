// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// writes ActiveSelf only on change, a rebind sets every part each time
internal static class PeopleShow
{
    public static void Set(Slot? slot, bool active)
    {
        if (slot == null || slot.IsDestroyed || slot.ActiveSelf.Value == active)
            return;
        slot.ActiveSelf.Value = active;
    }
}

internal sealed class PeoplePictureCache
{
    public const int FaceMaxSize = 512;
    // an animated picture is one sheet with all its frames on it, so they share this between them
    public const int MovingMaxSize = 2048;
    public const int BannerMaxSize = 2048;
    private const int SmallSize = 256;
    // idle pictures kept around so scrolling a list back doesnt load them again
    private const int IdleKept = 64;

    private sealed class Taken
    {
        public ImageProvider Provider = null!;
        public int Users;
        public long LastUse;
    }

    private readonly Dictionary<string, ImageProvider> _byHash = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Hash, int Size), Taken> _taken = new();
    private readonly HashSet<string> _pending = new(StringComparer.Ordinal);
    private readonly List<string> _landed = new();
    private readonly Slot _host;
    private long _uses;

    public PeoplePictureCache(Slot host) => _host = host;

    public int TakenCount => _taken.Count;

    // maxSize only counts on the first call for a hash, which makes the provider
    public ImageProvider? Get(string? hash, int maxSize = 0)
    {
        if (!PeopleFormat.IsHash(hash) || _host == null || _host.IsDestroyed)
            return null;
        if (_byHash.TryGetValue(hash!, out var existing) && existing != null && !existing.IsDestroyed)
            return existing;
        var provider = Make(hash!, maxSize);
        if (provider == null)
            return null;
        _byHash[hash!] = provider;
        _pending.Add(hash!);
        return provider;
    }

    // counted per hash and size, Return it once its off the screen
    // one in use is never dropped, idle ones go oldest first past IdleKept
    public ImageProvider? Take(string? hash, int maxSize)
    {
        if (!PeopleFormat.IsHash(hash) || _host == null || _host.IsDestroyed)
            return null;
        var key = (hash!, maxSize);
        if (!_taken.TryGetValue(key, out var held) || held.Provider.IsDestroyed)
        {
            var provider = Make(hash!, maxSize);
            if (provider == null)
                return null;
            // our own ref loads it now and keeps it while idle, an asset unloads with its last ref - xlinka
            provider.Slot.AttachComponent<AssetHolder<TextureAsset>>().Asset.Target = provider;
            _taken[key] = held = new Taken { Provider = provider };
        }
        held.Users++;
        held.LastUse = ++_uses;
        return held.Provider;
    }

    public void Return(string? hash, int maxSize)
    {
        if (hash == null || !_taken.TryGetValue((hash, maxSize), out var held))
            return;
        held.Users = System.Math.Max(0, held.Users - 1);
        held.LastUse = ++_uses;
        Trim();
    }

    public ImageProvider? Peek(string hash, int maxSize)
        => _taken.TryGetValue((hash, maxSize), out var held) && !held.Provider.IsDestroyed ? held.Provider : null;

    // any size thats already loaded, stands in until the sharper one lands
    public ImageProvider? Loaded(string? hash)
    {
        if (hash == null)
            return null;
        foreach (var (key, held) in _taken)
        {
            if (string.Equals(key.Hash, hash, StringComparison.Ordinal) && Ready(held.Provider))
                return held.Provider;
        }
        return null;
    }

    private void Trim()
    {
        int idle = 0;
        foreach (var held in _taken.Values)
            idle += held.Users == 0 ? 1 : 0;
        while (idle > IdleKept)
        {
            (string Hash, int Size) oldest = default;
            long stamp = long.MaxValue;
            foreach (var (key, held) in _taken)
            {
                if (held.Users == 0 && held.LastUse < stamp)
                    (oldest, stamp) = (key, held.LastUse);
            }
            if (_taken.Remove(oldest, out var gone) && !gone.Provider.IsDestroyed)
                gone.Provider.Slot?.Destroy();
            idle--;
        }
    }

    private ImageProvider? Make(string hash, int maxSize)
    {
        Uri url;
        try
        {
            url = new Uri(Nexus.Cloud.Cdn.ServiceConfig.Current.GetContentUrl(hash));
        }
        catch (UriFormatException)
        {
            return null;
        }
        var provider = _host.AddSlot("Picture").AttachComponent<ImageProvider>();
        provider.URL.Value = url;
        // a face is drawn at a tenth of its size, without mipmaps it samples one texel in ten
        // and comes out speckled - xlinka
        provider.GenerateMipmaps.Value = true;
        if (maxSize > 0)
            provider.MaxSizeOverride.Value = maxSize;
        // block compression saves nothing at this size and smears the colours
        if (maxSize is > 0 and <= SmallSize)
            provider.AllowCompression.Value = false;
        return provider;
    }

    public static bool Ready(IAssetProvider<TextureAsset>? provider)
        => provider is ImageProvider image && !image.IsDestroyed && image.Asset is { Width: > 0, Height: > 0 };

    public bool IsAnimated(string? hash)
        => PeopleFormat.IsHash(hash) && _byHash.TryGetValue(hash!, out var provider) && Ready(provider)
            && provider.Asset!.AnimationFrames > 1;

    // true once per batch of pictures finished since the last call
    public bool Settle()
    {
        if (_pending.Count == 0)
            return false;
        _landed.Clear();
        foreach (var hash in _pending)
        {
            if (!_byHash.TryGetValue(hash, out var provider) || provider == null || provider.IsDestroyed || Ready(provider))
                _landed.Add(hash);
        }
        for (int i = 0; i < _landed.Count; i++)
            _pending.Remove(_landed[i]);
        return _landed.Count > 0;
    }

    public void Clear()
    {
        foreach (var provider in _byHash.Values)
        {
            if (provider != null && !provider.IsDestroyed)
                provider.Slot?.Destroy();
        }
        foreach (var held in _taken.Values)
        {
            if (!held.Provider.IsDestroyed)
                held.Provider.Slot?.Destroy();
        }
        _byHash.Clear();
        _taken.Clear();
        _pending.Clear();
    }
}

internal static class PeopleCrop
{
    public static void Show(RawImage image, Slot imageSlot, Slot box, Slot? placeholder, IAssetProvider<TextureAsset>? provider,
        bool animate = false)
    {
        if (image.Animate.Value != animate)
            image.Animate.Value = animate;
        if (provider != null && !ReferenceEquals(image.Texture.Target, provider))
            image.Texture.Target = provider;
        bool ready = PeoplePictureCache.Ready(provider);
        PeopleShow.Set(imageSlot, ready);
        if (placeholder != null)
            PeopleShow.Set(placeholder, !ready);
        if (!image.Cover.Value)
            image.Cover.Value = true;
        if (image.UVRect.Value != Rect.UnitRect)
            image.UVRect.Value = Rect.UnitRect;
    }
}

internal sealed class PeopleAvatar
{
    private readonly RoundedPanel _ring;
    private readonly Slot _face;
    private readonly RawImage _disc;
    private readonly Text _letters;
    private readonly Slot _imageSlot;
    private readonly RawImage _image;
    private readonly Slot? _dotSlot;
    private readonly RoundedPanel? _dot;

    private PeopleAvatar(RoundedPanel ring, Slot face, RawImage disc, Text letters, Slot imageSlot,
        RawImage image, Slot? dotSlot, RoundedPanel? dot)
    {
        _ring = ring;
        _face = face;
        _disc = disc;
        _letters = letters;
        _imageSlot = imageSlot;
        _image = image;
        _dotSlot = dotSlot;
        _dot = dot;
    }

    public static PeopleAvatar Build(Slot host, IAssetProvider<FontSet>? font, float size, float ring, float dot, float letterSize)
    {
        var ringPanel = SettingsUI.Panel(host, color.Transparent, color.Transparent, size * 0.5f);
        var face = SettingsUI.Child(host, "Face", float2.Zero, float2.One, new float2(ring, ring), new float2(-ring, -ring));
        // rounded with CornerRadius because a stencil only cuts whole pixels and leaves the edge in bloody steps - xlinka
        var disc = SettingsUI.Child(face, "Disc", float2.Zero, float2.One, float2.Zero, float2.Zero).AttachComponent<RawImage>();
        disc.HitTarget.Value = false;
        disc.CornerRadius.Value = size * 0.5f - ring;
        disc.Tint.Value = DashTheme.Field;
        var letters = SettingsUI.FillLabel(face, "Letters", font, letterSize, DashTheme.Text, TextHorizontalAlignment.Center);
        var imageSlot = SettingsUI.Child(face, "Image", float2.Zero, float2.One, float2.Zero, float2.Zero);
        var image = imageSlot.AttachComponent<RawImage>();
        image.HitTarget.Value = false;
        image.CornerRadius.Value = size * 0.5f - ring;
        imageSlot.ActiveSelf.Value = false;

        Slot? dotSlot = null;
        RoundedPanel? dotPanel = null;
        if (dot > 0f)
        {
            dotSlot = SettingsUI.Child(host, "Dot", new float2(1f, 0f), new float2(1f, 0f),
                new float2(-dot + 1f, -1f), new float2(1f, dot - 1f));
            dotPanel = SettingsUI.Panel(dotSlot, DashTheme.TextMuted, DashTheme.Panel, dot * 0.5f);
            dotPanel.OutlineThickness.Value = 2f;
        }
        return new PeopleAvatar(ringPanel, face, disc, letters, imageSlot, image, dotSlot, dotPanel);
    }

    // mode null = no presence to show like a stranger or a search hit, so neither ring nor dot. animate = the
    // accounts
    // pictures can play, PublicUserInfo.AnimatedPictures
    public void Bind(PeoplePictureCache? cache, string? hash, string name, in color tint, string? mode, bool animate = false)
    {
        var provider = cache?.Get(hash, animate ? PeoplePictureCache.MovingMaxSize : PeoplePictureCache.FaceMaxSize);
        PeopleCrop.Show(_image, _imageSlot, _face, _letters.Slot, provider, animate);
        var disc = new color(tint.r * 0.42f, tint.g * 0.42f, tint.b * 0.42f, 1f);
        if (_disc.Tint.Value != disc)
            _disc.Tint.Value = disc;
        ListingStyle.SetText(_letters, PeopleFormat.Initials(name));

        bool shown = mode != null;
        var status = PeopleFormat.StatusColor(mode);
        if (_dot == null)
            SettingsUI.SetFill(_ring, shown ? status : color.Transparent);
        if (_dotSlot != null && _dot != null)
        {
            PeopleShow.Set(_dotSlot, shown);
            if (shown)
                SettingsUI.SetFill(_dot, status);
        }
    }
}

// Refresh reads the current profile state, signed out there is no picture
internal sealed class PeopleOwnFace
{
    private readonly PeoplePictureCache _cache;
    private readonly PeopleAvatar _avatar;
    private readonly Slot _picture;
    private readonly Slot _standIn;
    private string? _hash;
    private bool _animate;
    private bool _bound;

    public PeopleOwnFace(Slot disc, Slot standIn, IAssetProvider<FontSet>? font, float size, float inset, float letterSize)
    {
        _standIn = standIn;
        _picture = SettingsUI.Fill(disc, "Picture", inset, inset, inset, inset);
        _avatar = PeopleAvatar.Build(_picture, font, size - inset * 2f, 0f, 0f, letterSize);
        _picture.ActiveSelf.Value = false;
        _cache = new PeoplePictureCache(disc.AddSlot("Pictures"));
    }

    // true when the shown picture changed
    public bool Refresh(string name)
    {
        var social = Engine.Current?.Social;
        string? hash = social?.SelfId != null ? social.OwnAvatarHash : null;
        bool animate = hash != null && social!.OwnAnimatedPictures;
        if (!_cache.Settle() && _bound && hash == _hash && animate == _animate)
            return false;
        _bound = true;
        _hash = hash;
        _animate = animate;
        _avatar.Bind(_cache, hash, name, DashTheme.Accent, null, animate);
        bool ready = PeoplePictureCache.Ready(_cache.Get(hash, PeoplePictureCache.FaceMaxSize));
        PeopleShow.Set(_picture, ready);
        PeopleShow.Set(_standIn, !ready);
        return true;
    }

    public void Clear() => _cache.Clear();
}

internal sealed class PeopleBanner
{
    public readonly Slot Root;
    private readonly Slot _placeholder;
    private readonly GradientPanel _wash;
    private readonly Slot _imageSlot;
    private readonly RawImage _image;

    private PeopleBanner(Slot root, Slot placeholder, GradientPanel wash, Slot imageSlot, RawImage image)
    {
        Root = root;
        _placeholder = placeholder;
        _wash = wash;
        _imageSlot = imageSlot;
        _image = image;
    }

    // round = stencil clip to rounded corners. the profile header passes false, its face overlaps the banner and
    // overlapping stencil masks let each others pictures through and square off the face, ffs
    // a rect clip there costs the banner its corners -xlinka
    public static PeopleBanner Build(Slot host, float radius, bool round = true)
    {
        SettingsUI.Panel(host, color.White, color.Transparent, radius);
        var mask = host.AttachComponent<Mask>();
        mask.StencilMasking.Value = round;
        mask.ShowShape.Value = false;
        var placeholder = SettingsUI.Child(host, "Wash", float2.Zero, float2.One, float2.Zero, float2.Zero);
        var wash = placeholder.AttachComponent<GradientPanel>();
        var imageSlot = SettingsUI.Child(host, "Image", float2.Zero, float2.One, float2.Zero, float2.Zero);
        var image = imageSlot.AttachComponent<RawImage>();
        image.HitTarget.Value = false;
        imageSlot.ActiveSelf.Value = false;
        return new PeopleBanner(host, placeholder, wash, imageSlot, image);
    }

    public void Bind(PeoplePictureCache? cache, string? hash, in color tint, bool animate = false)
    {
        PeopleCrop.Show(_image, _imageSlot, Root, _placeholder, cache?.Get(hash, PeoplePictureCache.BannerMaxSize), animate);
        var top = new color(tint.r * 0.55f, tint.g * 0.55f, tint.b * 0.55f, 1f);
        var side = new color(tint.r * 0.25f, tint.g * 0.25f, tint.b * 0.25f, 1f);
        SetColor(_wash.TopLeft, top);
        SetColor(_wash.TopRight, side);
        SetColor(_wash.BottomLeft, DashTheme.Surface);
        SetColor(_wash.BottomRight, DashTheme.Field);
    }

    private static void SetColor(Sync<color> field, in color value)
    {
        if (field.Value != value)
            field.Value = value;
    }
}

internal sealed class PeopleThumb
{
    public readonly Slot Root;
    private readonly RoundedPanel _panel;
    private readonly Text _letters;
    private readonly Slot _imageSlot;
    private readonly RawImage _image;
    private readonly Slot? _glyphSlot;
    private readonly Image? _glyph;

    private PeopleThumb(Slot root, RoundedPanel panel, Text letters, Slot imageSlot, RawImage image, Slot? glyphSlot, Image? glyph)
    {
        Root = root;
        _panel = panel;
        _letters = letters;
        _imageSlot = imageSlot;
        _image = image;
        _glyphSlot = glyphSlot;
        _glyph = glyph;
    }

    public static PeopleThumb Build(Slot host, IAssetProvider<FontSet>? font, float radius, float letterSize, bool glyph = false)
    {
        SettingsUI.Panel(host, color.White, color.Transparent, radius);
        var mask = host.AttachComponent<Mask>();
        mask.StencilMasking.Value = true;
        mask.ShowShape.Value = false;
        var fill = SettingsUI.Child(host, "Fill", float2.Zero, float2.One, float2.Zero, float2.Zero);
        var panel = SettingsUI.Panel(fill, DashTheme.Field, color.Transparent, radius);
        var letters = SettingsUI.FillLabel(host, "Letters", font, letterSize, DashTheme.Text, TextHorizontalAlignment.Center, true);
        Slot? glyphSlot = null;
        Image? icon = null;
        if (glyph)
        {
            glyphSlot = SettingsUI.Child(host, "Glyph", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f),
                new float2(-14f, -14f), new float2(14f, 14f));
            icon = glyphSlot.AttachComponent<Image>();
            icon.PreserveAspect.Value = true;
            icon.HitTarget.Value = false;
            icon.Tint.Value = DashTheme.TextDim;
            glyphSlot.ActiveSelf.Value = false;
        }
        var imageSlot = SettingsUI.Child(host, "Image", float2.Zero, float2.One, float2.Zero, float2.Zero);
        var image = imageSlot.AttachComponent<RawImage>();
        image.HitTarget.Value = false;
        imageSlot.ActiveSelf.Value = false;
        return new PeopleThumb(host, panel, letters, imageSlot, image, glyphSlot, icon);
    }

    public void Bind(PeoplePictureCache? cache, string? hash, string name, in color tint)
    {
        ShowGlyph(null);
        PeopleCrop.Show(_image, _imageSlot, Root, _letters.Slot, cache?.Get(hash));
        SettingsUI.SetFill(_panel, new color(tint.r * 0.4f, tint.g * 0.4f, tint.b * 0.4f, 1f));
        ListingStyle.SetText(_letters, PeopleFormat.Initials(name));
    }

    // thumbnail, or the kind icon while there is none, not made, loading or never coming. no glyph = the letters
    public void Bind(PeoplePictureCache? cache, string? hash, string name, in color tint, IAssetProvider<TextureAsset>? glyph)
    {
        if (_glyphSlot == null || _glyph == null || glyph == null)
        {
            Bind(cache, hash, name, tint);
            return;
        }
        PeopleShow.Set(_letters.Slot, false);
        SettingsUI.SetFill(_panel, DashTheme.Field);
        if (!ReferenceEquals(_glyph.Texture.Target, glyph))
            _glyph.Texture.Target = glyph;
        PeopleCrop.Show(_image, _imageSlot, Root, _glyphSlot, cache?.Get(hash));
    }

    // icon on a plain well in place of a picture, folder or go up
    public void BindGlyph(IAssetProvider<TextureAsset>? icon)
    {
        PeopleShow.Set(_imageSlot, false);
        PeopleShow.Set(_letters.Slot, false);
        SettingsUI.SetFill(_panel, DashTheme.Field);
        ShowGlyph(icon);
    }

    private void ShowGlyph(IAssetProvider<TextureAsset>? icon)
    {
        if (_glyphSlot == null || _glyph == null)
            return;
        PeopleShow.Set(_glyphSlot, icon != null);
        if (icon != null && !ReferenceEquals(_glyph.Texture.Target, icon))
            _glyph.Texture.Target = icon;
    }
}

internal static class PeopleKindIcon
{
    // the service has no sound kind yet, saved sounds are objects until it does
    private const string AudioKind = "Audio";

    public static string Of(in InventoryEntry entry)
        => Of(entry.Kind == InventoryEntryKind.World ? Inventory.WorldKind : entry.ItemKind.Length > 0 ? entry.ItemKind : Inventory.ObjectKind);

    public static string Of(string? kind)
        => Is(kind, Inventory.AvatarKind) ? "avatar"
            : Is(kind, Inventory.WorldKind) ? "worlds"
            : Is(kind, Inventory.ImageKind) ? "image"
            : Is(kind, Inventory.ObjectKind) ? "package"
            : Is(kind, AudioKind) ? "stream-audio"
            : "inventory";

    private static bool Is(string? kind, string name) => string.Equals(kind, name, StringComparison.OrdinalIgnoreCase);
}

internal sealed class PeopleTag
{
    public readonly Slot Root;
    private readonly RectTransform _rect;
    private readonly RoundedPanel _panel;
    private readonly Text _text;

    private PeopleTag(Slot root, RectTransform rect, RoundedPanel panel, Text text)
    {
        Root = root;
        _rect = rect;
        _panel = panel;
        _text = text;
    }

    public static PeopleTag Build(Slot parent, string name, IAssetProvider<FontSet>? font, float height)
    {
        var slot = SettingsUI.Child(parent, name, new float2(0f, 1f), new float2(0f, 1f), float2.Zero, new float2(10f, height));
        var panel = SettingsUI.Panel(slot, DashTheme.Field, color.Transparent, DashTheme.RadiusChip);
        var text = SettingsUI.FillLabel(slot, "Text", font, DashTheme.FontLabel, DashTheme.Text, TextHorizontalAlignment.Center);
        text.Ellipsis.Value = false;
        slot.ActiveSelf.Value = false;
        return new PeopleTag(slot, SettingsUI.Rect(slot), panel, text);
    }

    // a tag only says something, so it sits quieter than the action pills, a dim fill and muted letters in its colour
    // our own tags (staff, moderator, bot, a checked age) carry a bright ring so they read
    // before anyone's flair - xlinka
    private const float FillAlpha = 0.1f;
    private const float RingAlpha = 0.6f;
    private const float Ring = 1.25f;

    // top-left at (x, -top) in the parent, returns width so the next one can follow
    public float Place(string label, in color tint, float x, float top, float height, bool system = false)
    {
        bool on = label.Length > 0;
        PeopleShow.Set(Root, on);
        if (!on)
            return 0f;
        float width = Width(label);
        SettingsUI.SetOffsets(_rect, new float2(x, -(top + height)), new float2(x + width, -top));
        SettingsUI.SetPaint(_panel, new color(tint.r, tint.g, tint.b, FillAlpha),
            system ? DashTheme.Text.WithAlpha(RingAlpha) : color.Transparent, Ring);
        ListingStyle.SetText(_text, label);
        ListingStyle.SetTextColor(_text, Mute(tint));
        return width;
    }

    public static float Width(string label) => 16f + BigAction.Letters(label) * 0.93f;

    private static color Mute(in color c)
    {
        var dim = color.Lerp(c, DashTheme.TextDim, 0.45f);
        return new color(dim.r, dim.g, dim.b, 1f);
    }
}
