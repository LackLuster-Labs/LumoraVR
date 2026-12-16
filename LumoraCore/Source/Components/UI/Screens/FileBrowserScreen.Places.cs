// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Helio.UI;
using Lumora.Core.Files;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// what is known stays on show while its asked again, a drive that stopped answering says so and the rest go on
// working
public sealed partial class FileBrowserScreen
{
    private const float DriveRow = 46f;
    private const float FolderRow = 36f;
    private const float RowGap = 3f;
    private const float HeadingRow = 26f;
    private const float RowSide = 10f;
    private const float RowGlyph = 17f;

    private readonly List<FilePlace> _places = new();
    private bool _placesBusy;
    private double _placesAge = PlacesEverySeconds;
    private Slot? _railContent;
    private RectTransform? _railRect;
    private string _railSignature = string.Empty;

    private void BuildRail(Slot side)
    {
        var viewport = SettingsUI.Fill(side, "Viewport", 0f, 10f, 0f, 10f);
        viewport.AttachComponent<Mask>().ShowShape.Value = false;
        var scroll = viewport.AttachComponent<ScrollRect>();
        scroll.ScrollSensitivity.Value = new float2(1f, 1f);
        scroll.RowsActOnRelease.Value = true;
        _railContent = SettingsUI.Child(viewport, "Rows", new float2(0f, 1f), float2.One, new float2(0f, -FolderRow), float2.Zero);
        _railRect = SettingsUI.Rect(_railContent);
        if (Canvas.ScrollRenderOffset)
            _railContent.AttachComponent<DrawBatchRoot>().ScrollContent = true;
        scroll.Content.Target = _railRect;
    }

    public override void SwapLines(Dictionary<string, string> keys)
    {
        _laid = float2.Zero;
        if (_railContent == null || _railContent.IsDestroyed)
            return;
        foreach (var place in _places)
            place.Label = LocaleLines.Swap(place.Label, keys);
        _railSignature = string.Empty;
        RebuildRail();
        if (_currentPath.Length == 0 && _pending == null)
            ListPlacesInGrid();
        int picked = _selectedName == null ? -1 : _entries.FindIndex(e => e.Name == _selectedName);
        if (picked >= 0)
            ShowSelected(_entries[picked]);
    }

    private void RebuildRail()
    {
        if (_railContent == null || _railRect == null || _railContent.IsDestroyed)
            return;

        var signature = new StringBuilder();
        foreach (var place in _places)
            signature.Append(place.Path).Append('|').Append(place.Label).Append('|').Append(place.State).Append('|').Append(place.Free / (1 << 30)).Append('\n');
        signature.Append(_currentPath);
        if (signature.ToString() == _railSignature)
            return;
        _railSignature = signature.ToString();

        foreach (var child in new List<Slot>(_railContent.Children))
            child.Destroy();

        float top = 0f;
        Heading(DrivesHeading, ref top);
        bool headed = false;
        foreach (var place in _places)
        {
            if (place.Kind == PlaceKind.Folder && !headed)
            {
                top += 8f;
                Heading(FoldersHeading, ref top);
                headed = true;
            }
            Row(place, ref top);
        }
        SettingsUI.SetOffsets(_railRect, new float2(0f, -top), float2.Zero);
    }

    private void Heading(in LocaleText words, ref float top)
    {
        var text = SettingsUI.Label(_railContent!, "Heading", _dashboard?.FontSemibold.Target ?? _font, DashTheme.FontSmall, DashTheme.TextDim,
            TextHorizontalAlignment.Left, new float2(0f, 1f), float2.One, new float2(RowSide + 4f, -(top + HeadingRow)), new float2(-RowSide, -top));
        text.HitTarget.Value = false;
        LocaleTextRegistry.Bind(text, words);
        top += HeadingRow;
    }

    private void Row(FilePlace place, ref float top)
    {
        string detail = RailDetail(place);
        float height = place.Kind == PlaceKind.Folder && detail.Length == 0 ? FolderRow : DriveRow;
        var slot = SettingsUI.Child(_railContent!, "Place", new float2(0f, 1f), float2.One, new float2(RowSide, -(top + height)), new float2(-RowSide, -top));
        top += height + RowGap;

        bool here = IsInside(_currentPath, place.Path);
        bool dead = place.State == PlaceState.Unavailable;
        var plate = SettingsUI.Panel(slot, here ? BigPaint.On(Hue) : color.Transparent, here ? BigPaint.OnRim(Hue) : color.Transparent, 9f);
        var left = new float2(0f, 0.5f);
        var glyph = SettingsUI.Child(slot, "Glyph", left, left, new float2(12f, -RowGlyph * 0.5f), new float2(12f + RowGlyph, RowGlyph * 0.5f)).AttachComponent<Image>();
        glyph.Texture.Target = _dashboard?.IconProvider(IconOf(place))!;
        glyph.PreserveAspect.Value = true;
        glyph.HitTarget.Value = false;
        glyph.Tint.Value = dead ? DashTheme.TextMuted : here ? Hue : BigPaint.RowGlyph;

        string letter = place.Kind != PlaceKind.Folder && place.Badge.EndsWith(':') ? place.Badge : string.Empty;
        float words = 12f + RowGlyph + 10f;
        bool two = detail.Length > 0;
        var name = SettingsUI.Label(slot, "Name", _dashboard?.FontSemibold.Target ?? _font, 14f, dead ? DashTheme.TextMuted : here ? DashTheme.Text : BigPaint.RowWord,
            TextHorizontalAlignment.Left, new float2(0f, two ? 0.5f : 0f), float2.One, new float2(words, two ? -2f : 0f), new float2(letter.Length > 0 ? -36f : -8f, two ? -4f : 0f)).Shrinks();
        name.HitTarget.Value = false;
        name.Content.Value = place.Label;
        if (letter.Length > 0)
        {
            var side = SettingsUI.Label(slot, "Letter", _font, DashTheme.FontLabel, DashTheme.TextMuted, TextHorizontalAlignment.Right,
                new float2(1f, two ? 0.5f : 0f), float2.One, new float2(-36f, two ? -2f : 0f), new float2(-12f, two ? -4f : 0f));
            side.HitTarget.Value = false;
            side.Content.Value = letter;
        }
        if (two)
        {
            var line = SettingsUI.Label(slot, "Detail", _font, DashTheme.FontLabel, dead ? DashTheme.Warning : DashTheme.TextMuted, TextHorizontalAlignment.Left,
                float2.Zero, new float2(1f, 0.5f), new float2(words, 4f), new float2(-8f, 1f)).Shrinks();
            line.HitTarget.Value = false;
            line.Content.Value = detail;
        }

        var button = slot.AttachComponent<RoundedButton>();
        button.CornerRadius.Value = 9f;
        string path = place.Path;
        button.Clicked += (_, _) => GoTo(path, serverOnly: false);
        button.HoverEntered += _ => SettingsUI.SetFill(plate, here ? BigPaint.On(Hue, true) : DashTheme.Surface);
        button.HoverExited += _ => SettingsUI.SetFill(plate, here ? BigPaint.On(Hue) : color.Transparent);
    }

    private static string IconOf(FilePlace place) => place.Icon.Length > 0 ? place.Icon : place.Kind switch
    {
        PlaceKind.Network => "drive-network",
        PlaceKind.Removable => "drive-usb",
        PlaceKind.Optical => "drive-disc",
        PlaceKind.Card => "drive-card",
        PlaceKind.Folder => "files",
        _ => "drive",
    };

    private static string RailDetail(FilePlace place)
    {
        if (place.State == PlaceState.Unavailable)
            return Unavailable.Resolve();
        if (place.Target.Length > 0)
            return place.Target;
        if (place.State == PlaceState.Checking)
            return place.Kind == PlaceKind.Folder ? string.Empty : Checking.Resolve();
        return place.Free >= 0 ? FreeLine.WithArgs(FileNames.FormatBytes(place.Free)).Resolve() : string.Empty;
    }

    private static bool IsInside(string path, string root)
    {
        if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(root))
            return false;
        return string.Equals(path.TrimEnd('\\', '/'), root.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
    }

    private void RefreshPlaces()
    {
        if (_placesBusy)
            return;
        _placesBusy = true;
        _placesAge = 0.0;
        var source = FileSources.Current;
        _ = Task.Run(async () =>
        {
            var listed = await BlockingCall.Run("drive list", FileSources.AnswerTimeout, source.ListPlaces).ConfigureAwait(false);
            _fromWorkers.Enqueue(() =>
            {
                _placesBusy = false;
                if (listed.Value != null)
                    AdoptPlaces(listed.Value, source);
            });
        });
    }

    private void AdoptPlaces(List<FilePlace> listed, IFileSource source)
    {
        // what's known stays on show until the new check lands, so the rail doesn't blink through Checking
        var known = new Dictionary<string, FilePlace>(StringComparer.OrdinalIgnoreCase);
        foreach (var place in _places)
            known[place.Path] = place;

        _places.Clear();
        foreach (var place in listed)
        {
            if (known.TryGetValue(place.Path, out var old) && place.State == PlaceState.Checking)
            {
                place.State = old.State;
                place.Free = old.Free;
                place.Total = old.Total;
                if (old.Kind != PlaceKind.Folder && old.Label.Length > 0)
                    place.Label = old.Label;
            }
            _places.Add(place);
            ProbeInBackground(place, source);
        }
        RebuildRail();
        if (_currentPath.Length == 0 && _pending == null)
            ListPlacesInGrid();
    }

    private void ProbeInBackground(FilePlace place, IFileSource source)
    {
        string root = PathInput.RootOf(place.Path);
        if (BlockingCall.StuckAt(root) > 0)
            return;
        var probing = new FilePlace { Path = place.Path, Label = place.Label, Target = place.Target, Badge = place.Badge, Icon = place.Icon, Kind = place.Kind, State = place.State };
        _ = Task.Run(async () =>
        {
            var outcome = await BlockingCall.Run(root, FileSources.AnswerTimeout, () =>
            {
                source.Probe(probing);
                return true;
            }).ConfigureAwait(false);
            if (!outcome.Answered || outcome.Error != null)
                probing.State = PlaceState.Unavailable;
            _fromWorkers.Enqueue(() =>
            {
                foreach (var place2 in _places)
                {
                    if (!string.Equals(place2.Path, probing.Path, StringComparison.OrdinalIgnoreCase))
                        continue;
                    place2.State = probing.State;
                    place2.Free = probing.Free;
                    place2.Total = probing.Total;
                    place2.Label = probing.Label;
                    break;
                }
                RebuildRail();
                if (_currentPath.Length == 0 && _pending == null)
                    ListPlacesInGrid();
            });
        });
    }
}
