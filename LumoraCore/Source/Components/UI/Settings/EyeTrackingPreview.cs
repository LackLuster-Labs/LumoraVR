// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Globalization;
using System.Numerics;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Input;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// only ever shows real tracker data, its settings row builds it and attached on its own it stays blank
[ComponentCategory("Hidden")]
public sealed class EyeTrackingPreview : Component
{
    private const float Disc = 64f;
    private const float DiscGap = 12f;
    private const float Radius = Disc * 0.5f;
    private const float PupilSmall = Radius * 0.2f;
    private const float PupilLarge = Radius * 0.46f;
    private const float LidSlit = 8f;
    // gaze this far off centre, about 37 degrees, maps to the disc edge
    private const float FullTravel = 0.6f;
    private const float LetterHeight = 16f;
    private const float EyesWidth = Disc * 2f + DiscGap;
    private const float ReadoutLeft = EyesWidth + 18f;
    private const float LineHeight = 18f;
    private const float LabelWidth = 56f;
    private const float StatusDot = 8f;
    private const double TextEverySeconds = 0.1;

    private static readonly LocaleText LiveLabel = "Settings.General.EyePreview.Live".AsLocale("Tracking");
    private static readonly LocaleText NoneLabel = "Settings.General.EyePreview.None".AsLocale("No eye data");
    private static readonly LocaleText LeftLabel = "Settings.General.EyePreview.Left".AsLocale("Left");
    private static readonly LocaleText RightLabel = "Settings.General.EyePreview.Right".AsLocale("Right");
    private static readonly LocaleText BothLabel = "Settings.General.EyePreview.Both".AsLocale("Both");
    private static readonly LocaleText PupilLabel = "Settings.General.EyePreview.Pupil".AsLocale("Pupil");
    private static readonly LocaleText OpenLabel = "Settings.General.EyePreview.Open".AsLocale("Open");

    private sealed class Eye
    {
        public required RectTransform DiscRect;
        public required RoundedPanel DiscPaint;
        public required Slot PupilSlot;
        public required RectTransform PupilRect;
        public required RoundedPanel PupilPaint;
        public required float Left;
    }

    private Eye? _left, _right;
    private RoundedPanel? _dot;
    private Text? _status, _header, _leftLabel, _rightLabel, _bothLabel, _pupilLabel;
    private Text? _leftValues, _rightValues, _bothValues, _pupilValue;
    private double _nextText;

    internal void Build(SettingsFonts fonts)
    {
        _left = BuildEye("L", 0f, fonts);
        _right = BuildEye("R", Disc + DiscGap, fonts);

        var readout = SettingsUI.Child(Slot, "Readout", float2.Zero, float2.One, new float2(ReadoutLeft, 0f), float2.Zero);
        readout.AttachComponent<DrawBatchRoot>();

        float top = LineHeight * 3f;
        var dot = SettingsUI.Child(readout, "Dot", new float2(0f, 0.5f), new float2(0f, 0.5f),
            new float2(0f, top - LineHeight * 0.5f - StatusDot * 0.5f), new float2(StatusDot, top - LineHeight * 0.5f + StatusDot * 0.5f));
        _dot = SettingsUI.Panel(dot, DashTheme.TextMuted, color.Transparent, StatusDot * 0.5f);
        _status = Line(readout, "Status", fonts.Medium, DashTheme.Text, 0, StatusDot + 8f, 0f);

        var mono = fonts.Mono;
        _header = Line(readout, "Columns", mono, DashTheme.TextMuted, 1, LabelWidth, 0f);
        _leftLabel = Line(readout, "LeftLabel", fonts.Body, DashTheme.TextDim, 2, 0f, LabelWidth);
        _leftValues = Line(readout, "LeftValues", mono, DashTheme.Text, 2, LabelWidth, 0f);
        _rightLabel = Line(readout, "RightLabel", fonts.Body, DashTheme.TextDim, 3, 0f, LabelWidth);
        _rightValues = Line(readout, "RightValues", mono, DashTheme.Text, 3, LabelWidth, 0f);
        _bothLabel = Line(readout, "BothLabel", fonts.Body, DashTheme.TextDim, 4, 0f, LabelWidth);
        _bothValues = Line(readout, "BothValues", mono, DashTheme.Text, 4, LabelWidth, 0f);
        _pupilLabel = Line(readout, "PupilLabel", fonts.Body, DashTheme.TextDim, 5, 0f, LabelWidth);
        _pupilValue = Line(readout, "PupilValue", mono, DashTheme.Text, 5, LabelWidth, 0f);
        ShowEyes(null);
        ShowNumbers(null);
    }

    private Eye BuildEye(string letter, float left, SettingsFonts fonts)
    {
        var slot = SettingsUI.Child(Slot, letter + " Eye", new float2(0f, 0.5f), new float2(0f, 0.5f),
            new float2(left, LetterHeight * 0.5f - Radius), new float2(left + Disc, LetterHeight * 0.5f + Radius));
        slot.AttachComponent<DrawBatchRoot>();
        var paint = SettingsUI.Panel(slot, DashTheme.Field, DashTheme.OutlineStrong, Radius);
        var pupil = SettingsUI.Child(slot, "Pupil", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f), float2.Zero, float2.Zero);
        var pupilPaint = SettingsUI.Panel(pupil, DashTheme.TextMuted, color.Transparent, PupilSmall);
        SettingsUI.Label(Slot, letter + " Letter", fonts.Body, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Center,
            new float2(0f, 0.5f), new float2(0f, 0.5f),
            new float2(left, LetterHeight * 0.5f - Radius - LetterHeight), new float2(left + Disc, LetterHeight * 0.5f - Radius)).Content.Value = letter;
        return new Eye
        {
            DiscRect = SettingsUI.Rect(slot),
            DiscPaint = paint,
            PupilSlot = pupil,
            PupilRect = SettingsUI.Rect(pupil),
            PupilPaint = pupilPaint,
            Left = left,
        };
    }

    // line 0 = top of a six-line block centred in the row
    private static Text Line(Slot parent, string name, IAssetProvider<FontSet>? font, in color tint, int line, float left, float width)
    {
        float top = LineHeight * (3f - line);
        var min = new float2(left, top - LineHeight);
        return width > 0f
            ? SettingsUI.Label(parent, name, font, DashTheme.FontSmall, tint, TextHorizontalAlignment.Left,
                new float2(0f, 0.5f), new float2(0f, 0.5f), min, new float2(left + width, top), shrinkToFit: true)
            : SettingsUI.Label(parent, name, font, DashTheme.FontSmall, tint, TextHorizontalAlignment.Left,
                new float2(0f, 0.5f), new float2(1f, 0.5f), min, new float2(0f, top), shrinkToFit: true);
    }

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        if (_left == null || !Slot.IsActive)
            return;
        var head = Engine.Current?.InputInterface?.HeadDevice;
        var live = head is { HasEyeTracking: true } ? head : null;
        ShowEyes(live);
        double now = World.Time.TotalTime;
        if (now < _nextText)
            return;
        _nextText = now + TextEverySeconds;
        ShowNumbers(live);
    }

    private void ShowEyes(HeadDevice? head)
    {
        if (head == null)
        {
            Place(_left!, default, 1f, 0f, false);
            Place(_right!, default, 1f, 0f, false);
            return;
        }
        Place(_left!, Gaze(head.LeftEyeGazeDirection, head), head.LeftEyeOpenness, head.PupilDilation, true);
        Place(_right!, Gaze(head.RightEyeGazeDirection, head), head.RightEyeOpenness, head.PupilDilation, true);
    }

    // a source with one combined ray leaves the per-eye fields empty
    private static Vector3 Gaze(in Vector3 eye, HeadDevice head)
        => eye.LengthSquared() > 1e-6f ? eye : head.CombinedEyeGazeDirection;

    private static void Place(Eye eye, in Vector3 gaze, float openness, float dilation, bool live)
    {
        float open = Unit(openness);
        float height = LidSlit + (Disc - LidSlit) * open;
        float middle = LetterHeight * 0.5f;
        SettingsUI.SetOffsets(eye.DiscRect, new float2(eye.Left, middle - height * 0.5f), new float2(eye.Left + Disc, middle + height * 0.5f));
        float corner = height * 0.5f;
        if (eye.DiscPaint.CornerRadius.Value != corner)
            eye.DiscPaint.CornerRadius.Value = corner;

        float pupil = PupilSmall + (PupilLarge - PupilSmall) * Unit(dilation);
        bool shows = height * 0.5f > pupil;
        ListingStyle.SetActive(eye.PupilSlot, shows);
        if (!shows)
            return;

        var aim = new float2(gaze.X, gaze.Y) / FullTravel;
        float reach = aim.Length;
        if (reach > 1f)
            aim /= reach;
        float x = aim.x * (Radius - pupil - 2f);
        float y = aim.y * MathF.Max(0f, height * 0.5f - pupil - 2f);
        SettingsUI.SetOffsets(eye.PupilRect, new float2(x - pupil, y - pupil), new float2(x + pupil, y + pupil));
        if (eye.PupilPaint.CornerRadius.Value != pupil)
            eye.PupilPaint.CornerRadius.Value = pupil;
        SettingsUI.SetFill(eye.PupilPaint, live ? DashTheme.Accent : DashTheme.TextMuted);
    }

    private static float Unit(float value) => float.IsNaN(value) ? 0f : System.Math.Clamp(value, 0f, 1f);

    private void ShowNumbers(HeadDevice? head)
    {
        ListingStyle.SetText(_status!, (head != null ? LiveLabel : NoneLabel).Resolve());
        ListingStyle.SetTextColor(_status!, head != null ? DashTheme.Text : DashTheme.TextDim);
        SettingsUI.SetFill(_dot!, head != null ? DashTheme.Positive : DashTheme.TextMuted);
        ListingStyle.SetText(_header!, "  X     Y     Z    " + OpenLabel.Resolve());
        ListingStyle.SetText(_leftLabel!, LeftLabel.Resolve());
        ListingStyle.SetText(_rightLabel!, RightLabel.Resolve());
        ListingStyle.SetText(_bothLabel!, BothLabel.Resolve());
        ListingStyle.SetText(_pupilLabel!, PupilLabel.Resolve());
        if (head == null)
        {
            const string nothing = "  --    --    --    --";
            ListingStyle.SetText(_leftValues!, nothing);
            ListingStyle.SetText(_rightValues!, nothing);
            ListingStyle.SetText(_bothValues!, nothing);
            ListingStyle.SetText(_pupilValue!, "  --");
            return;
        }
        ListingStyle.SetText(_leftValues!, Row(Gaze(head.LeftEyeGazeDirection, head), head.LeftEyeOpenness));
        ListingStyle.SetText(_rightValues!, Row(Gaze(head.RightEyeGazeDirection, head), head.RightEyeOpenness));
        ListingStyle.SetText(_bothValues!, Row(head.CombinedEyeGazeDirection, (head.LeftEyeOpenness + head.RightEyeOpenness) * 0.5f));
        ListingStyle.SetText(_pupilValue!, " " + Number(head.PupilDilation));
    }

    private static string Row(in Vector3 gaze, float open)
        => Signed(gaze.X) + " " + Signed(gaze.Y) + " " + Signed(gaze.Z) + "  " + Number(open);

    private static string Signed(float value) => value.ToString("+0.00;-0.00;+0.00", CultureInfo.InvariantCulture);

    private static string Number(float value) => value.ToString("0.00", CultureInfo.InvariantCulture);
}
