// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core.Components.Files;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI.Feedback;

// from my photos, the inventory picker the people report uses, opened inside the panel. it starts in the photos folder
public sealed partial class FeedbackPanel
{
    private const int PickColumns = 4;
    private const float TileTall = 104f;
    private const float TileShot = 78f;

    private readonly IInventorySource _inventory = new CloudInventorySource();
    private InventoryPicker? _picker;
    private PeoplePictureCache? _pictureCache;

    private InventoryPicker Picker => _picker ??= new InventoryPicker(() => _inventory, () => World, () => _step == Step.Pick,
        () => _relayout = true);

    private PeoplePictureCache PhotoCache => _pictureCache ??= new PeoplePictureCache(Slot);

    private void PickPicture()
    {
        if (_draft.Pictures.Full || _step == Step.Sending)
            return;
        Collect();
        _before = _step;
        _notice = string.Empty;
        _step = Step.Pick;
        Picker.Open(items: false);
        Show();
    }

    private void ShowPick()
    {
        Head("image", DashTheme.IconBlue, ReportLocale.PickTitle.Resolve(), Picker.Path(PeopleLocale.Inventory.Resolve()));
        Body(Pad + HeadTall);
        Note(PeopleLocale.PickPictureHint.Resolve(), DashTheme.TextDim);
        if (Picker.Load == InventoryPicker.LoadState.Loading)
            Note(PeopleLocale.Loading.Resolve(), DashTheme.TextDim);
        else
        {
            if (!string.IsNullOrEmpty(Picker.Problem))
                Note(Picker.Problem!, DashTheme.Warning);
            var tiles = Picker.Tiles(out int choosable);
            if (choosable == 0 && Picker.Load == InventoryPicker.LoadState.Loaded)
                Note(PeopleLocale.PickEmpty.Resolve(), DashTheme.TextDim);
            float wide = (Inner - 8f * (PickColumns - 1)) / PickColumns;
            for (int i = 0; i < tiles.Count; i++)
            {
                int column = i % PickColumns;
                if (i > 0 && column == 0)
                    _y += TileTall + 8f;
                PickTile(tiles[i], Pad + column * (wide + 8f), wide);
            }
            if (tiles.Count > 0)
                _y += TileTall + 12f;
        }
        EndBody();
        Foot(FeedbackLocale.Back, () => Go(_before));
    }

    private void PickTile(PeopleTile tile, float x, float wide)
    {
        var slot = FilePanelKit.Box(_rows!, "Tile " + tile.Name, x, _y, wide, TileTall);
        var plate = SettingsUI.Panel(slot, DashTheme.Surface, DashTheme.Outline, DashTheme.RadiusControl);
        var button = slot.AttachComponent<Button>();
        var tint = button.AddStateTint(plate.Color, DashTheme.Surface, TintBlend.Replace);
        tint.HoverColor.Value = DashTheme.SurfaceHover;
        tint.PushedColor.Value = DashTheme.SurfacePressed;
        button.Interactable.Value = tile.Enabled;
        button.Clicked += (_, _) => Chosen(tile);
        var shot = FilePanelKit.Box(slot, "Shot", 6f, 6f, wide - 12f, TileShot - 6f);
        SettingsUI.Panel(shot, DashTheme.Field, DashTheme.Outline, DashTheme.RadiusChip);
        if (!tile.IsUp && !tile.Entry.IsFolder && PhotoCache.Get(tile.Hash) is { } picture)
        {
            var image = SettingsUI.Fill(shot, "Image").AttachComponent<RawImage>();
            image.Texture.Target = picture;
            image.Cover.Value = true;
            image.CornerRadius.Value = DashTheme.RadiusChip;
        }
        else
            FilePanelKit.Icon(shot, tile.IsUp ? "back" : tile.Entry.IsFolder ? "folder" : "image", 24f, DashTheme.TextDim);
        var name = FilePanelKit.Label(slot, "Name", _strong, DashTheme.FontLabel, DashTheme.Text, 8f, TileShot + 4f, wide - 16f, 18f);
        name.Content.Value = tile.Name;
        name.Ellipsis.Value = true;
    }

    private void Chosen(PeopleTile tile)
    {
        if (_step != Step.Pick || !tile.Enabled)
            return;
        if (Picker.Step(tile))
        {
            Show();
            return;
        }
        Picker.PictureOf(tile, hash =>
        {
            if (IsDestroyed || _step != Step.Pick)
                return;
            Go(_before);
            AddPhoto(hash);
        });
    }
}
