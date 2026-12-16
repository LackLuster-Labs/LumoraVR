// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// a search result, it only points at the real row and a press goes there
internal sealed class SettingsFoundTemplate : SettingsRowTemplate
{
    private const float Arrow = 12f;

    private readonly Action<SettingsFind> _go;
    private readonly Func<string, IAssetProvider<TextureAsset>?> _icons;

    public SettingsFoundTemplate(SettingsFonts fonts, Action<SettingsFind> go, Func<string, IAssetProvider<TextureAsset>?> icons) : base(fonts)
    {
        _go = go;
        _icons = icons;
    }

    protected override float Own(ListingItem item) => Arrow;

    protected override float ControlHeight(ListingItem item) => Arrow;

    protected override string HintOf(ListingItem item) => (item.Tag as SettingsFind)?.Hint ?? string.Empty;

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        var shell = BuildShell(row, clickable: true);
        shell.Own = Arrow;
        var glyph = SettingsUI.Band(shell.Control, "Arrow", Arrow, 0f, 0f).AttachComponent<Image>();
        glyph.PreserveAspect.Value = true;
        glyph.HitTarget.Value = false;
        glyph.Tint.Value = BigPaint.RowGlyph;
        glyph.Texture.Target = _icons("forward")!;
        var made = new FoundRow { Template = this, Shell = shell };
        shell.Click!.Clicked += (_, _) =>
        {
            if (made.Item?.Tag is SettingsFind find)
                _go(find);
        };
        return made;
    }

    private sealed class FoundRow : ListingRow
    {
        public required SettingsFoundTemplate Template;
        public required SettingsRowShell Shell;

        public override void Bind(ListingItem item) => Shell.Bind(item, Template.HintOf(item));

        public override void Unbind() => Shell.Unbind();
    }
}
