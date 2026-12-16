// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Networking.Web;

namespace Lumora.Core.Components.UI;

internal sealed class WebAccessRowTemplate : SettingsRowTemplate
{
    private static readonly LocaleText AllowedLabel = "Settings.General.WebAccessAllowed".AsLocale("Allowed");
    private static readonly LocaleText DeniedLabel = "Settings.General.WebAccessDenied".AsLocale("Denied");
    private static readonly LocaleText RemoveLabel = "Settings.General.WebAccessRemove".AsLocale("Remove");

    private readonly SettingsScreen _screen;

    public WebAccessRowTemplate(SettingsFonts fonts, SettingsScreen screen) : base(fonts) => _screen = screen;

    private const float RemoveWidth = 92f;

    private bool TwoLines(ListingItem item)
        => Room.Plan(Fonts, item, 0f).Control < SettingsSegments.PillMin * 3f + RemoveWidth + DashTheme.Gap;

    protected override float ControlHeight(ListingItem item)
        => TwoLines(item) ? SettingsMetrics.ControlHeight * 2f + DashTheme.Gap : SettingsMetrics.ControlHeight;

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        var shell = BuildShell(row, clickable: false);

        var strip = SettingsUI.Child(shell.Control, "Segments", float2.Zero, float2.Zero, float2.Zero, float2.Zero);
        var buttonHost = SettingsUI.Child(shell.Control, "Remove", float2.Zero, float2.Zero, float2.Zero, float2.Zero);
        var remove = SettingsChip.Build(buttonHost, Fonts.Medium, DashTheme.FontSmall, SettingsMetrics.ControlRadius);

        var listingRow = new HostRow
        {
            Shell = shell,
            Segments = new SettingsSegments(strip, Fonts),
            Remove = remove,
            Screen = _screen,
            Template = this,
            StripRect = SettingsUI.Rect(strip),
            RemoveRect = SettingsUI.Rect(buttonHost),
        };
        listingRow.Segments.Grow(2, index => listingRow.Pick(index));
        remove.Button.Clicked += (_, _) => listingRow.Forget();
        return listingRow;
    }

    private sealed class HostRow : ListingRow
    {
        public required SettingsRowShell Shell;
        public required SettingsSegments Segments;
        public required SettingsChip Remove;
        public required SettingsScreen Screen;
        public required RectTransform StripRect;
        public required RectTransform RemoveRect;
        public required WebAccessRowTemplate Template;

        // one line = strip ends where the button starts so they cant overlap. two lines = strip on top, button under
        // its right end
        private void Arrange(ListingItem item)
        {
            float band = SettingsMetrics.ControlHeight;
            if (!Template.TwoLines(item))
            {
                float half = band * 0.5f;
                SettingsUI.SetAnchors(StripRect, new float2(0f, 0.5f), new float2(1f, 0.5f));
                SettingsUI.SetOffsets(StripRect, new float2(0f, -half),
                    new float2(-(RemoveWidth + DashTheme.Gap), half));
                SettingsUI.SetAnchors(RemoveRect, new float2(1f, 0.5f), new float2(1f, 0.5f));
                SettingsUI.SetOffsets(RemoveRect, new float2(-RemoveWidth, -half), new float2(0f, half));
                return;
            }
            SettingsUI.SetAnchors(StripRect, new float2(0f, 1f), float2.One);
            SettingsUI.SetOffsets(StripRect, new float2(0f, -band), float2.Zero);
            SettingsUI.SetAnchors(RemoveRect, new float2(1f, 0f), new float2(1f, 0f));
            SettingsUI.SetOffsets(RemoveRect, new float2(-RemoveWidth, 0f), new float2(0f, band));
        }

        // read the current item, not the one it was built for, rows are recycled
        public void Pick(int index)
        {
            if (Item is not { Interactable: true, Tag: string host })
                return;
            Screen.SetWebAccess(host, allowed: index == 0);
            Bind(Item);
        }

        public void Forget()
        {
            if (Item is { Interactable: true, Tag: string host })
                Screen.ForgetWebAccess(host);
        }

        public override void Bind(ListingItem item)
        {
            Shell.Bind(item, useDetailAsHint: true);
            Arrange(item);

            bool allowed = false;
            bool decided = item.Tag is string host && WebAccess.Shared.TryGetDecision(host, out allowed);
            Segments.Layout(2);
            Segments.Paint(0, AllowedLabel.Resolve(), decided && allowed, item.Interactable);
            Segments.Paint(1, DeniedLabel.Resolve(), decided && !allowed, item.Interactable);

            ListingStyle.SetText(Remove.Text, RemoveLabel.Resolve());
            // styled like a destructive action row, neutral chrome and the word carries the warning
            Remove.SetPaint(DashTheme.SurfaceHover, DashTheme.SurfacePressed, BigPaint.CardRim,
                item.Interactable ? DashTheme.Negative : DashTheme.TextMuted);
            Remove.SetInteractable(item.Interactable);
        }

        public override void Unbind() => Shell.Unbind();
    }
}
