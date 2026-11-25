// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core.Components.UI;
using Lumora.Core.Files;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Files;

[ComponentCategory("Assets/Files")]
public sealed class FileCard : CarriedFile
{
    private const float Pad = 16f;
    private const float TileSize = 92f;
    private const float ButtonHeight = 40f;

    protected override float2 CanvasSize => new float2(460f, 208f);
    protected override float PanelWidth => 0.3f;

    private RoundedPanel? _tile;
    private Text? _badge, _name, _meta, _from, _warning, _status;
    private Slot? _warningRow, _openSlot;

    protected override void BuildFace(Slot content)
    {
        var tile = Box(content, "Tile", Pad, Pad, TileSize, TileSize);
        _tile = SettingsUI.Panel(tile, DashTheme.Field, color.Transparent, DashTheme.RadiusCard);
        _badge = SettingsUI.FillLabel(tile, "Badge", StrongFont, DashTheme.FontDisplay, DashTheme.Backdrop, TextHorizontalAlignment.Center, shrinkToFit: true);

        float x = Pad + TileSize + 14f;
        float width = CanvasSize.x - x - Pad;
        _name = SettingsUI.Label(content, "Name", StrongFont, DashTheme.FontHeading, DashTheme.Text, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(0f, 1f), new float2(x, -(Pad + 46f)), new float2(x + width, -Pad));
        _name.WordWrap.Value = true;
        _name.VerticalAlignment.Value = TextVerticalAlignment.Top;
        _meta = SettingsUI.Label(content, "Meta", RegularFont, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(0f, 1f), new float2(x, -(Pad + 68f)), new float2(x + width, -(Pad + 48f)));
        _from = SettingsUI.Label(content, "From", RegularFont, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(0f, 1f), new float2(x, -(Pad + 90f)), new float2(x + width, -(Pad + 70f)));

        _warningRow = Box(content, "Warning", Pad, Pad + TileSize + 6f, CanvasSize.x - Pad * 2f, 20f);
        _warning = SettingsUI.FillLabel(_warningRow, "Text", StrongFont, DashTheme.FontLabel, DashTheme.Negative, TextHorizontalAlignment.Left, shrinkToFit: true);

        float buttonWidth = (CanvasSize.x - Pad * 2f - 10f) * 0.5f;
        var save = BoxFromBottom(content, "Save", Pad, 14f, buttonWidth, ButtonHeight);
        ActionButton(save, SaveLabel, PressSave, primary: true);
        _openSlot = BoxFromBottom(content, "Open", Pad + buttonWidth + 10f, 14f, buttonWidth, ButtonHeight);
        ActionButton(_openSlot, ImportLabel, PressOpenHere);
        _status = SettingsUI.Label(content, "Status", RegularFont, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Center,
            new float2(0f, 0f), new float2(0f, 0f), new float2(Pad + buttonWidth + 10f, 14f), new float2(Pad + buttonWidth * 2f + 10f, 14f + ButtonHeight));
    }

    protected override void Repaint()
    {
        var name = SafeName;
        var tint = RunsPrograms ? DashTheme.Negative : FileTints.For(name) ?? DashTheme.TextDim;
        SettingsUI.SetFill(_tile!, tint.WithAlpha(0.9f));
        SetText(_badge, FileNames.Badge(name));
        SetText(_name, name);
        SetText(_meta, $"{SizeLabel}  ·  {KindLabel}");
        SetText(_from, FromLine);
        SetActive(_warningRow, RunsPrograms);
        SetText(_warning, RunsWarning.Resolve());
        SetActive(_openSlot, CanOpenHere && !RunsPrograms);
    }

    protected override void ReportFetch(long done, long total)
    {
        int percent = total > 0 ? (int)(done * 100 / total) : -1;
        World?.RunSynchronously(() =>
        {
            SetActive(_openSlot, false);
            SetText(_status, percent >= 0 ? Fetching.WithArgs(percent).Resolve() : FetchingPlain.Resolve());
        });
    }

    protected override void ReportFetchDone()
    {
        SetText(_status, string.Empty);
        Repaint();
    }
}
