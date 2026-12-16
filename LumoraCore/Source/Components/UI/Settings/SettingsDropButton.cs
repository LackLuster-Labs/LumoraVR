// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed class SettingsDropButton
{
    private static readonly Uri ArrowIcon = new("res://Assets/Textures/Icons/chevron-down.svg");

    private readonly SettingsChip _chip;
    private readonly Image _arrow;

    public Slot Slot => _chip.Slot;
    public string Shown => _chip.Text.Content.Value;

    private SettingsDropButton(SettingsChip chip, Image arrow)
    {
        _chip = chip;
        _arrow = arrow;
    }

    public static SettingsDropButton Build(Slot host, IAssetProvider<FontSet>? font, Action press)
    {
        var chip = SettingsChip.Build(host, font, SettingsMetrics.LabelSize, SettingsMetrics.ControlRadius);
        chip.Text.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        SettingsUI.SetOffsets(SettingsUI.Rect(chip.Text.Slot), new float2(12f, 0f), new float2(-32f, 0f));
        // fonts have no arrow glyph, so the chevron is an icon -xlinka
        var arrow = SettingsUI.Child(host, "Arrow", new float2(1f, 0.5f), new float2(1f, 0.5f), new float2(-24f, -6f), new float2(-12f, 6f));
        var picture = arrow.AttachComponent<ImageProvider>();
        picture.GenerateMipmaps.Value = false;
        picture.URL.Value = ArrowIcon;
        var image = arrow.AttachComponent<Image>();
        image.Texture.Target = picture;
        image.Tint.Value = DashTheme.TextDim;
        image.HitTarget.Value = false;
        chip.Button.ActOnRelease.Value = true;
        chip.Button.Clicked += (_, _) => press();
        return new SettingsDropButton(chip, image);
    }

    public static Slot Host(Slot control)
        => SettingsUI.Band(control, "Dropdown", SettingsMetrics.ControlHeight, 0f, 0f);

    public void Show(ListingChoice choice)
    {
        int selected = choice.Read();
        Show(selected >= 0 && selected < choice.Options.Count ? choice.Options[selected] : "-", choice.Interactable && choice.Options.Count > 0);
    }

    public void Show(string words, bool interactable)
    {
        ListingStyle.SetText(_chip.Text, words);
        _chip.SetInteractable(interactable);
        _chip.SetPaint(DashTheme.Field, DashTheme.Surface, BigPaint.CardRim, interactable ? DashTheme.Text : DashTheme.TextMuted);
        SettingsUI.SetTint(_arrow, interactable ? DashTheme.TextDim : DashTheme.TextMuted);
    }

    // captures the write with this option snapshot, a device refresh mustnt remap an open-list index to another device and
    // a recycled row cant change the target
    public static void Open(ListingView view, Slot from, ListingChoice choice)
    {
        if (!choice.Interactable || choice.Options.Count == 0)
            return;
        var write = choice.Write;
        var dropdown = choice as ListingDropdown;
        var request = new ModalRequest
        {
            Title = choice.LabelText,
            Message = dropdown?.ListHint ?? LocaleText.Empty,
            SelectedChoice = choice.Read(),
            SearchChoices = true,
            CloseOnChoice = true,
            Invoker = from,
            ChoiceChanged = index =>
            {
                write(index);
                if (!view.IsDestroyed)
                    view.RefreshValues();
            },
        };
        for (int i = 0; i < choice.Options.Count; i++)
            request.AddChoice(choice.Options[i], dropdown != null && i < dropdown.OptionDetails.Count ? dropdown.OptionDetails[i] : string.Empty);
        request.AddOption("Modal.Cancel".AsLocale("Cancel"));
        ModalHost.For(from)?.Open(request);
    }
}
