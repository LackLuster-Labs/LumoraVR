// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Assets;
using Lumora.Core.Assets.Interop.Unity;
using Lumora.Core.Components.UI;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Import;

// the clothing step after an avatar comes in. a switch here writes the avatar's own menu switch, so the avatar standing
// there changes as it's pressed -xlinka
public sealed partial class UnityPackageImportPanel
{
    private UnityOutfit? _outfit;

    private const float PieceHeight = 60f;
    private const float PieceInset = 14f;
    private const float ChipHeight = 26f;
    private const float ChipGap = 6f;
    private static float PieceText => PieceInset + ToggleSwitch.TrackWidth + PieceInset;

    private static readonly color MovedFill = Soft(DashTheme.Positive, 0.10f);
    private static readonly color MovedRim = Soft(DashTheme.Positive, 0.5f);
    private static readonly color LinkedRim = Soft(DashTheme.Accent, 0.55f);

    private static color Soft(in color c, float alpha) => new(c.r, c.g, c.b, alpha);

    private void BuildClothing(UIBuilder ui)
    {
        var outfit = _outfit!;
        var section = SetupSection(ui, ClothingImportLocale.Title, backButton: false);
        var body = ScrollContent(section);
        // every folder open, a package's clothing can sit in a folder that shares no shapes with the body
        var groups = outfit.Groups();
        var shown = groups.SelectMany(g => g.Pieces).ToList();

        Line(body, _selected?.Name, 15f, BodyColor);
        Line(body, shown.All(p => p.OnBodySkeleton) ? ClothingImportLocale.IntroSkeleton(shown.Count) : ClothingImportLocale.Intro(shown.Count),
            12f, MutedColor);
        Spacer(body, 2f);
        foreach (var (folder, pieces, _) in groups)
        {
            Heading(body, SwitchedIn(folder), ClothingImportLocale.Pieces(pieces.Count));
            foreach (var piece in pieces)
                PieceRow(body, outfit, piece);
            Spacer(body, 2f);
        }
        var loose = outfit.BodyParts.Where(p => !p.Gone).ToList();
        if (loose.Count > 0)
        {
            Heading(body, ClothingImportLocale.PartOfBody, ClothingImportLocale.Meshes(loose.Count));
            GroupRow(body, Names(loose), ClothingImportLocale.NothingSwitches,
                () => OpenPage(page => BuildPieces(page, ClothingImportLocale.PartOfBody, () => outfit.BodyParts.Where(p => !p.Gone).ToList())));
        }
        if (!_wearStatus.IsEmpty)
            Line(body, _wearStatus, 12f, LossColor);
        else if (FileDialogs == null)
            Line(body, ClothingImportLocale.AddHint, 12f, MutedColor);
        Spacer(body, 4f);
        SetupGrid(section);
        if (FileDialogs != null && _built is { IsDestroyed: false })
            GridButton(section, ClothingImportLocale.AddPackage, AddClothingPackage, icon: "plus");
        GridButton(section, ClothingImportLocale.Done, FinishClothing, primary: true, icon: "check");
    }

    private void FinishClothing()
    {
        _outfit = null;
        OpenPage(OpenRoot);
    }

    private void BuildPieces(UIBuilder ui, LocaleText title, Func<List<UnityOutfitPiece>> pieces)
    {
        var section = SetupSection(ui, title);
        var body = ScrollContent(section);
        foreach (var piece in pieces())
            PieceRow(body, _outfit!, piece);
    }

    private void BuildPiece(UIBuilder ui, UnityOutfitPiece piece)
    {
        var outfit = _outfit!;
        var section = SetupSection(ui, LocaleText.Plain(piece.Name));
        var body = ScrollContent(section);
        var mesh = piece.Mesh?.Slot.SlotName.Value ?? piece.Slot.SlotName.Value ?? "";
        var avatarName = outfit.Avatar.SlotName.Value ?? "";
        if (outfit.Set.Length > 0)
        {
            Line(body, piece.OnBody > 0 ? ClothingImportLocale.WentOnto(piece.OnBody, avatarName) : ClothingImportLocale.NoneOnto(avatarName),
                12f, piece.OnBody > 0 || piece.Mesh == null ? GoodColor : LossColor);
            if (piece.Riders.Count > 0)
            {
                Spacer(body, 2f);
                Heading(body, ClothingImportLocale.Bones, ClothingImportLocale.BonesOnBody(piece.OnBody));
                Line(body, ClothingImportLocale.RideAlong, 12f, MutedColor);
                Chips(body, piece.Riders.Take(12).Select(w => (w, DashTheme.Field, DashTheme.OutlineStrong, DashTheme.TextDim)));
            }
            if (piece.Missing.Count > 0)
            {
                Spacer(body, 2f);
                Line(body, outfit.BodyName.Length > 0 ? ClothingImportLocale.NotOnThisBody(outfit.BodyName) : ClothingImportLocale.NotOnThisBodyAny, 12f, MutedColor);
                Chips(body, piece.Missing.Select(w => (w, Soft(LossColor, 0.10f), Soft(LossColor, 0.6f), LossColor)));
            }
        }
        else if (piece.Mesh == null)
            Line(body, ClothingImportLocale.Rigid(piece.Slot.Parent?.SlotName.Value ?? ""), 12f, MutedColor);
        else if (piece.OnBodySkeleton)
            Line(body, ClothingImportLocale.OnBodySkeleton(mesh), 12f, GoodColor);
        else
            Line(body, ClothingImportLocale.OwnSkeleton(mesh), 12f, MutedColor);
        Spacer(body, 2f);

        int shared = piece.Moved.Count + piece.Linked.Count + piece.Loose.Count;
        var name = outfit.BodyName;
        if (shared > 0)
        {
            Heading(body, ClothingImportLocale.FollowsBody, ClothingImportLocale.Shapes(shared));
            var words = new List<string>();
            if (piece.Moved.Count > 0)
                words.Add(ClothingImportLocale.Moved(name).Resolve());
            if (piece.Linked.Count > 0)
                words.Add(ClothingImportLocale.Linked(name).Resolve());
            if (piece.Loose.Count > 0)
                words.Add(ClothingImportLocale.Loose(name).Resolve());
            Line(body, LocaleText.Plain(string.Join(" ", words)), 12f, MutedColor);
            Chips(body, piece.Moved.Select(w => (w, MovedFill, MovedRim, BodyColor))
                .Concat(piece.Linked.Select(w => (w, DashTheme.AccentSoft, LinkedRim, BodyColor)))
                .Concat(piece.Loose.Select(w => (w, DashTheme.Field, DashTheme.OutlineStrong, DashTheme.TextDim))));
        }
        else
        {
            Line(body, ClothingImportLocale.SharesNone, 12f, MutedColor);
        }
        if (piece.Own.Count > 0)
        {
            Spacer(body, 2f);
            Heading(body, ClothingImportLocale.OwnShapes, LocaleText.Plain(piece.Own.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            Chips(body, piece.Own.Select(w => (w, DashTheme.Field, DashTheme.OutlineStrong, DashTheme.TextDim)));
        }
        Spacer(body, 2f);
        Heading(body, ClothingImportLocale.Menu, default);
        LocaleText where = piece.ComesWith != null ? ClothingImportLocale.ComesWith(piece.ComesWith.Name)
            : piece.Switch is { IsDestroyed: false } own ? ClothingImportLocale.ItsSwitch(string.Join(" / ", own.Folders.Append(own.Label)))
            : ClothingImportLocale.GetsSwitch;
        StartsOnRow(body, outfit, piece, where);
        Spacer(body, 4f);
        SetupGrid(section);
        GridButton(section, ClothingImportLocale.LeaveOut, () =>
        {
            outfit.LeaveOut(piece);
            if (outfit.IsEmpty)
                FinishClothing();
            else
                OpenPage(BuildClothing);
        }, DashTheme.Negative, icon: "trash");
        GridButton(section, ClothingImportLocale.Done, () => OpenPage(BuildClothing), icon: "check");
    }

    private static LocaleText SwitchedIn(string folder)
        => folder.Length > 0 ? ClothingImportLocale.SwitchedIn(folder) : ClothingImportLocale.SwitchedInMenu;

    private static LocaleText Names(List<UnityOutfitPiece> pieces)
    {
        const int Shown = 3;
        var names = string.Join(", ", pieces.Take(Shown).Select(p => p.Name));
        return LocaleText.Plain(pieces.Count > Shown ? $"{names} +{pieces.Count - Shown}" : names);
    }

    private static LocaleText Sub(UnityOutfit outfit, UnityOutfitPiece piece)
    {
        if (outfit.Set.Length > 0)
            return LocaleText.Plain((piece.Mesh == null ? ClothingImportLocale.Rides : piece.OnBody > 0 ? ClothingImportLocale.BonesOnBody(piece.OnBody)
                : ClothingImportLocale.NotOnBody).Resolve() + " · " + Shapes(piece).Resolve());
        LocaleText switched = piece.ComesWith != null ? ClothingImportLocale.ComesWith(piece.ComesWith.Name)
            : piece.Switch is not { IsDestroyed: false } ? ClothingImportLocale.NoSwitch
            : ClothingImportLocale.OwnSwitch;
        return LocaleText.Plain(switched.Resolve() + " · " + Shapes(piece).Resolve());
    }

    private static LocaleText Shapes(UnityOutfitPiece piece)
    {
        int follows = piece.Follows;
        return piece.Loose.Count > 0 ? ClothingImportLocale.FollowsOf(follows, follows + piece.Loose.Count)
            : follows > 0 ? ClothingImportLocale.FollowsShapes(follows)
            : ClothingImportLocale.NoShapes;
    }

    // what didnt go on cleanly, one line in amber under the row
    private static LocaleText Problem(UnityOutfit outfit, UnityOutfitPiece piece)
    {
        if (outfit.Set.Length == 0)
            return default;
        if (piece.Missing.Count > 0)
            return ClothingImportLocale.ShapeMissing(piece.Missing[0], piece.Missing.Count - 1);
        if (piece.Mesh != null && piece.OnBody == 0)
            return ClothingImportLocale.NoBodyBones;
        return default;
    }

    private static Slot FixedRow(UIBuilder ui, string name, float height)
    {
        var slot = ui.Next(name);
        var le = slot.GetComponent<LayoutElement>() ?? slot.AttachComponent<LayoutElement>();
        le.AllowZero.Value = true;
        le.MinHeight.Value = height;
        le.PreferredHeight.Value = height;
        le.FlexibleHeight.Value = 0f;
        return slot;
    }

    private static Text RowLabel(Slot row, string name, IAssetProvider<FontSet>? font, in LocaleText text, float size, color tint,
        float left, float top, float height, float right)
    {
        var label = SettingsUI.Label(row, name, font, size, tint, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(left, -(top + height)), new float2(-right, -top));
        LocaleTextRegistry.Bind(label, text);
        label.HitTarget.Value = false;
        return label;
    }

    private static void Heading(UIBuilder ui, in LocaleText left, in LocaleText right)
    {
        var font = ui.Style.Font;
        var row = FixedRow(ui, "Heading", 24f);
        var title = SettingsUI.Label(row, "Text", font, 12f, DashTheme.TextMuted, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, new float2(2f, 0f), new float2(right.IsEmpty ? 0f : -150f, 0f));
        title.Content.Value = left.Resolve().ToUpperInvariant();
        title.HitTarget.Value = false;
        if (right.IsEmpty)
            return;
        var count = SettingsUI.Label(row, "Count", font, 12f, DashTheme.TextMuted, TextHorizontalAlignment.Right,
            new float2(1f, 0f), new float2(1f, 1f), new float2(-150f, 0f), float2.Zero);
        LocaleTextRegistry.Bind(count, right);
        count.HitTarget.Value = false;
    }

    // the switch has its own press area in the left column every row starts with, the rest of the row opens the piece
    private void PieceRow(UIBuilder ui, UnityOutfit outfit, UnityOutfitPiece piece)
    {
        var font = ui.Style.Font;
        var problem = Problem(outfit, piece);
        var row = FixedRow(ui, piece.Name, problem.IsEmpty ? PieceHeight : PieceHeight + 18f);
        var panel = SettingsUI.Panel(row, DashTheme.Surface, problem.IsEmpty ? DashTheme.Outline : Soft(LossColor, 0.55f), DashTheme.RadiusControl);
        float text = PieceText;
        var flip = SettingsUI.Child(row, "Flip", float2.Zero, new float2(0f, 1f), float2.Zero, new float2(text - PieceInset * 0.5f, 0f));
        var host = SettingsUI.Child(flip, "Track", new float2(0f, 1f), new float2(0f, 1f), new float2(PieceInset, -PieceHeight), new float2(PieceInset + ToggleSwitch.TrackWidth, 0f));
        var toggle = ToggleSwitch.Build(host, font, worded: false);
        toggle.SetValue(piece.Worn, !piece.Locked);
        var open = SettingsUI.Child(row, "Open", float2.Zero, float2.One, new float2(text - PieceInset * 0.5f, 0f), float2.Zero);
        RowLabel(row, "Name", font, LocaleText.Plain(piece.Name), DashTheme.FontBody, BodyColor, text, 10f, 22f, 40f);
        RowLabel(row, "Links", font, Sub(outfit, piece), 12f, MutedColor, text, 32f, 18f, 40f);
        if (!problem.IsEmpty)
            RowLabel(row, "Problem", font, problem, 12f, LossColor, text, 51f, 18f, 40f);
        var go = SettingsUI.Child(row, "Go", new float2(1f, 0.5f), new float2(1f, 0.5f), new float2(-34f, -10f), new float2(-14f, 10f));
        var window = PaneIcons.WindowOf(row);
        if (window != null)
            PaneIcons.Glyph(go, PaneIcons.Provider(window, "chevron-right"), DashTheme.TextDim, 0f, 20f).HitTarget.Value = false;

        var press = flip.AttachComponent<RoundedButton>();
        press.CornerRadius.Value = DashTheme.RadiusControl;
        press.Clicked += (_, _) =>
        {
            if (!CanInteract || piece.Gone || piece.Locked)
                return;
            outfit.SetWorn(piece, !piece.Worn);
            toggle.SetValue(piece.Worn, !piece.Locked);
        };
        var details = open.AttachComponent<RoundedButton>();
        details.CornerRadius.Value = DashTheme.RadiusControl;
        details.Clicked += (_, _) =>
        {
            if (CanInteract && !piece.Gone)
                OpenPage(page => BuildPiece(page, piece));
        };
        details.HoverEntered += _ => SettingsUI.SetFill(panel, DashTheme.SurfaceHover);
        details.HoverExited += _ => SettingsUI.SetFill(panel, DashTheme.Surface);
    }

    // a folder of pieces in one row, the icon sits in the switch column so the words start where the rows' do
    private void GroupRow(UIBuilder ui, in LocaleText title, in LocaleText sub, Action open)
    {
        var font = ui.Style.Font;
        var row = FixedRow(ui, "Group", PieceHeight);
        var panel = SettingsUI.Panel(row, DashTheme.Surface, DashTheme.Outline, DashTheme.RadiusControl);
        var window = PaneIcons.WindowOf(row);
        if (window != null)
            PaneIcons.Glyph(row, PaneIcons.Provider(window, "body"), DashTheme.TextDim,
                PieceInset + ToggleSwitch.TrackWidth * 0.5f - PaneIcons.Size * 0.5f).HitTarget.Value = false;
        RowLabel(row, "Title", font, title, DashTheme.FontBody, BodyColor, PieceText, 10f, 22f, 16f);
        RowLabel(row, "Sub", font, sub, 12f, MutedColor, PieceText, 32f, 18f, 16f);
        var button = row.AttachComponent<RoundedButton>();
        button.CornerRadius.Value = DashTheme.RadiusControl;
        button.Clicked += (_, _) =>
        {
            if (CanInteract)
                open();
        };
        button.HoverEntered += _ => SettingsUI.SetFill(panel, DashTheme.SurfaceHover);
        button.HoverExited += _ => SettingsUI.SetFill(panel, DashTheme.Surface);
    }

    private void StartsOnRow(UIBuilder ui, UnityOutfit outfit, UnityOutfitPiece piece, in LocaleText where)
    {
        var font = ui.Style.Font;
        var row = FixedRow(ui, "Starts on", 58f);
        SettingsUI.Panel(row, DashTheme.Field, DashTheme.Outline, DashTheme.RadiusControl);
        RowLabel(row, "Label", font, ClothingImportLocale.StartsOn, 14f, BodyColor, PieceInset, 9f, 22f, 80f);
        RowLabel(row, "Sub", font, where, 12f, MutedColor, PieceInset, 31f, 18f, 80f);
        var host = SettingsUI.Child(row, "Switch", new float2(1f, 0f), new float2(1f, 1f),
            new float2(-PieceInset - ToggleSwitch.TrackWidth, 0f), new float2(-PieceInset, 0f));
        var toggle = ToggleSwitch.Build(host, font, worded: false);
        toggle.SetValue(piece.Worn, !piece.Locked);
        var press = row.AttachComponent<RoundedButton>();
        press.CornerRadius.Value = DashTheme.RadiusControl;
        press.Clicked += (_, _) =>
        {
            if (!CanInteract || piece.Gone || piece.Locked)
                return;
            outfit.SetWorn(piece, !piece.Worn);
            toggle.SetValue(piece.Worn, !piece.Locked);
        };
    }

    private static float ChipWidth(string word) => MathF.Ceiling(word.Length * 12f * 0.56f + 22f);

    // the rows the wrap lays out are counted here too, a wrap inside a list reports no height of its own
    private static void Chips(UIBuilder ui, IEnumerable<(string Word, color Fill, color Rim, color Ink)> words)
    {
        const float Room = 400f;
        var font = ui.Style.Font;
        var list = words.ToList();
        float x = 0f;
        int rows = 1;
        foreach (var (word, _, _, _) in list)
        {
            float w = ChipWidth(word);
            if (x > 0f && x + w > Room)
            {
                rows++;
                x = 0f;
            }
            x += w + ChipGap;
        }
        var box = FixedRow(ui, "Chips", rows * ChipHeight + (rows - 1) * ChipGap);
        var wrap = box.AttachComponent<WrapLayout>();
        wrap.Spacing.Value = ChipGap;
        wrap.LineSpacing.Value = ChipGap;
        foreach (var (word, fill, rim, ink) in list)
        {
            var chip = box.AddSlot(word);
            chip.AttachComponent<RectTransform>();
            var le = chip.AttachComponent<LayoutElement>();
            float w = ChipWidth(word);
            le.MinWidth.Value = w;
            le.PreferredWidth.Value = w;
            le.MinHeight.Value = ChipHeight;
            le.PreferredHeight.Value = ChipHeight;
            SettingsUI.Panel(chip, fill, rim, DashTheme.RadiusChip);
            var label = SettingsUI.FillLabel(chip, "Word", font, 12f, ink);
            label.Content.Value = word;
            label.HitTarget.Value = false;
        }
    }
}
