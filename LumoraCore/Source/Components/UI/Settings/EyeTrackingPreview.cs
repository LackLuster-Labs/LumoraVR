// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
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
    private const float Disc = 58f;
    private const float Radius = Disc * 0.5f;
    private const float DiscGap = 16f;
    private const float Inset = 18f;
    private const float WordsGap = 16f;
    private const float PupilSmall = 7.5f;
    private const float PupilLarge = 13f;
    private const float LidSlit = 8f;
    // gaze this far off centre, about 37 degrees, maps to the disc edge
    private const float FullTravel = 0.6f;
    private const float StatusDot = 8f;
    private const double TextEverySeconds = 0.1;
    private const float MouthWide = 34f;

    // under OneLine the text goes below the eyes
    private const float Band = 86f;
    private const float Under = 52f;
    private const float OneLine = 620f;
    private const float NumberLine = 20f;
    private const int EyeLines = 5;
    private const float ValueWidth = 54f;
    private const float NameWidth = 92f;

    private static readonly LocaleText LeftLabel = "Settings.General.EyePreview.Left".AsLocale("Left");
    private static readonly LocaleText RightLabel = "Settings.General.EyePreview.Right".AsLocale("Right");
    private static readonly LocaleText BothLabel = "Settings.General.EyePreview.Both".AsLocale("Both");
    private static readonly LocaleText PupilLabel = "Settings.General.EyePreview.Pupil".AsLocale("Pupil");
    private static readonly LocaleText OpenLabel = "Settings.General.EyePreview.Open".AsLocale("Open");

    private static readonly (LocaleText Name, MouthShape First, MouthShape Second)[] MouthValues =
    {
        ("Settings.Devices.Face.Jaw".AsLocale("Jaw"), MouthShape.JawOpen, MouthShape.JawOpen),
        ("Settings.Devices.Face.Smile".AsLocale("Smile"), MouthShape.SmileLeft, MouthShape.SmileRight),
        ("Settings.Devices.Face.Frown".AsLocale("Frown"), MouthShape.FrownLeft, MouthShape.FrownRight),
        ("Settings.Devices.Face.Pucker".AsLocale("Pucker"), MouthShape.MouthPucker, MouthShape.MouthPucker),
        ("Settings.Devices.Face.Cheeks".AsLocale("Cheeks"), MouthShape.CheekPuff, MouthShape.CheekPuff),
        ("Settings.Devices.Face.Tongue".AsLocale("Tongue"), MouthShape.TongueOut, MouthShape.TongueOut),
    };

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
    private Slot? _mouth, _words, _numbers, _mouthNumbers;
    private RectTransform? _lipsRect, _wordsRect;
    private RoundedPanel? _dot, _lips;
    private Text? _status, _from, _hint;
    private readonly List<Text> _eyeNames = new(), _columns = new();
    private readonly Text[,] _eyeValues = new Text[3, 4];
    private Text? _pupilValue;
    private readonly List<Text> _mouthNames = new(), _mouthShown = new();
    private SettingsRowFit? _fit;
    private SettingsFonts? _fonts;
    private double _nextText;
    private bool _open;
    private float _button;
    private float _laidFor;
    private bool _laidMouth;

    internal static float TopFor(float width) => width < OneLine ? Band + Under : Band;

    internal static float HeightFor(float width, bool open, bool mouth)
        => TopFor(width) + (open ? 8f + (EyeLines + (mouth ? MouthLines(width) : 0)) * NumberLine + (mouth ? 18f : 12f) : 0f);

    private static int Abreast(float width) => width < 660f ? 2 : 3;

    private static int MouthLines(float width) => (MouthValues.Length + Abreast(width) - 1) / Abreast(width);

    internal const float Middle = Band * 0.5f;

    internal static bool MouthThere => Engine.Current?.InputInterface?.MouthDevice is { IsTracking: true };

    // host is the card, right is what its button takes at the right edge
    internal void Build(SettingsFonts fonts, SettingsRowFit fit, float right)
    {
        _fonts = fonts;
        _fit = fit;
        _button = right;
        _left = BuildEye("L", Inset);
        _right = BuildEye("R", Inset + Disc + DiscGap);

        _mouth = SettingsUI.Child(Slot, "Mouth", new float2(0f, 1f), new float2(0f, 1f), float2.Zero, float2.Zero);
        SettingsUI.Place(_mouth, Inset + (Disc + DiscGap) * 2f, (Band - Disc) * 0.5f, Disc, Disc);
        _mouth.AttachComponent<DrawBatchRoot>();
        SettingsUI.Panel(_mouth, DashTheme.Field, BigPaint.CardRim, Radius);
        var lips = SettingsUI.Child(_mouth, "Lips", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f), float2.Zero, float2.Zero);
        _lips = SettingsUI.Panel(lips, DashTheme.Field, ActionColour.Of(6), 4f);
        _lips.OutlineThickness.Value = 3f;
        _lipsRect = SettingsUI.Rect(lips);

        _words = SettingsUI.Child(Slot, "Words", new float2(0f, 1f), new float2(0f, 1f), float2.Zero, float2.Zero);
        _words.AttachComponent<DrawBatchRoot>();
        _wordsRect = SettingsUI.Rect(_words);
        var corner = new float2(0f, 1f);
        var dot = SettingsUI.Child(_words, "Dot", corner, corner, float2.Zero, float2.Zero);
        SettingsUI.Place(dot, 0f, 11f - StatusDot * 0.5f, StatusDot, StatusDot);
        _dot = SettingsUI.Panel(dot, DashTheme.TextMuted, color.Transparent, StatusDot * 0.5f);
        _status = SettingsUI.Label(_words, "Status", fonts.Strong, SettingsMetrics.LabelSize, DashTheme.Text, TextHorizontalAlignment.Left, corner, float2.One, float2.Zero, float2.Zero);
        _from = SettingsUI.Label(_words, "From", fonts.Body, SettingsMetrics.LabelSize, BigPaint.RowGlyph, TextHorizontalAlignment.Left, corner, float2.One, float2.Zero, float2.Zero);
        _hint = SettingsUI.Label(_words, "Hint", fonts.Body, SettingsMetrics.HintSize, BigPaint.RowGlyph, TextHorizontalAlignment.Left,
            corner, float2.One, new float2(0f, -56f), new float2(0f, -23f));
        _hint.WordWrap.Value = true;
        _hint.VerticalAlignment.Value = TextVerticalAlignment.Top;
        BuildNumbers(fonts);
        Show(open: false);
    }

    private void BuildNumbers(SettingsFonts fonts)
    {
        _numbers = SettingsUI.Child(Slot, "Numbers", new float2(0f, 1f), float2.One, float2.Zero, float2.Zero);
        _numbers.AttachComponent<DrawBatchRoot>();
        foreach (string name in new[] { "X", "Y", "Z", "Open" })
            _columns.Add(Number(_numbers, name, fonts.Body, BigPaint.RowGlyph, NameWidth + _columns.Count * ValueWidth, 0, ValueWidth, TextHorizontalAlignment.Right));
        for (int line = 0; line < 4; line++)
        {
            _eyeNames.Add(Number(_numbers, "Name " + line, fonts.Body, DashTheme.TextDim, 0f, line + 1, NameWidth, TextHorizontalAlignment.Left));
            if (line == 3)
            {
                _pupilValue = Number(_numbers, "Pupil", fonts.Mono, DashTheme.Text, NameWidth + 3 * ValueWidth, line + 1, ValueWidth, TextHorizontalAlignment.Right);
                continue;
            }
            for (int column = 0; column < 4; column++)
                _eyeValues[line, column] = Number(_numbers, "Value " + line + column, fonts.Mono, DashTheme.Text, NameWidth + column * ValueWidth, line + 1, ValueWidth, TextHorizontalAlignment.Right);
        }
        _mouthNumbers = SettingsUI.Child(Slot, "Mouth numbers", new float2(0f, 1f), float2.One, float2.Zero, float2.Zero);
        _mouthNumbers.AttachComponent<DrawBatchRoot>();
        for (int i = 0; i < MouthValues.Length; i++)
        {
            _mouthNames.Add(Number(_mouthNumbers, "Name " + i, fonts.Body, DashTheme.TextDim, 0f, 0, NameWidth, TextHorizontalAlignment.Left));
            _mouthShown.Add(Number(_mouthNumbers, "Value " + i, fonts.Mono, DashTheme.Text, 0f, 0, ValueWidth, TextHorizontalAlignment.Left));
        }
    }

    private static Text Number(Slot parent, string name, IAssetProvider<FontSet>? font, in color tint, float left, int line, float width, TextHorizontalAlignment align)
        => SettingsUI.Label(parent, name, font, 12.5f, tint, align, new float2(0f, 1f), new float2(0f, 1f),
            new float2(left, -(line + 1) * NumberLine), new float2(left + width, -line * NumberLine), shrinkToFit: true);

    private Eye BuildEye(string letter, float left)
    {
        var slot = SettingsUI.Child(Slot, letter + " Eye", new float2(0f, 1f), new float2(0f, 1f), float2.Zero, float2.Zero);
        slot.AttachComponent<DrawBatchRoot>();
        var paint = SettingsUI.Panel(slot, DashTheme.Field, BigPaint.CardRim, Radius);
        var pupil = SettingsUI.Child(slot, "Pupil", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f), float2.Zero, float2.Zero);
        var pupilPaint = SettingsUI.Panel(pupil, DashTheme.TextMuted, color.Transparent, PupilSmall);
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

    internal void Show(bool open)
    {
        _open = open;
        ListingStyle.SetActive(_numbers!, open);
        ListingStyle.SetActive(_mouthNumbers!, open && MouthThere);
        _nextText = 0d;
        Read();
    }

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        if (_left != null && Slot.IsActive)
            Read();
    }

    private void Read()
    {
        var input = Engine.Current?.InputInterface;
        var head = input?.HeadDevice is { HasEyeTracking: true } eyes ? eyes : null;
        var mouth = input?.MouthDevice is { IsTracking: true } lips ? lips : null;
        ShowEyes(head);
        ShowMouth(mouth);
        double now = World.Time.TotalTime;
        if (now < _nextText)
            return;
        _nextText = now + TextEverySeconds;
        ShowWords(head, mouth);
        if (_open)
            ShowNumbers(head, mouth);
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
        const float middle = -Band * 0.5f;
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
        SettingsUI.SetFill(eye.PupilPaint, live ? ActionColour.Of(6) : DashTheme.TextMuted);
    }

    private void ShowMouth(MouthDevice? mouth)
    {
        ListingStyle.SetActive(_mouth!, mouth != null);
        Lay(mouth != null);
        if (mouth == null)
            return;
        float smile = (mouth.GetWeight(MouthShape.SmileLeft) + mouth.GetWeight(MouthShape.SmileRight)) * 0.5f;
        float wide = MouthWide * (1f + 0.25f * Unit(smile) + 0.2f * Unit(mouth.GetWeight(MouthShape.MouthWide)) - 0.55f * Unit(mouth.GetWeight(MouthShape.MouthPucker)));
        float tall = 6f + 26f * Unit(mouth.GetWeight(MouthShape.JawOpen) - mouth.GetWeight(MouthShape.MouthClosed));
        SettingsUI.SetOffsets(_lipsRect!, new float2(-wide * 0.5f, -tall * 0.5f), new float2(wide * 0.5f, tall * 0.5f));
        float corner = MathF.Min(wide, tall) * 0.5f;
        if (_lips!.CornerRadius.Value != corner)
            _lips.CornerRadius.Value = corner;
    }

    private void Lay(bool mouth)
    {
        float width = _fit!.Width;
        if (_laidFor == width && _laidMouth == mouth)
            return;
        _laidFor = width;
        _laidMouth = mouth;
        _nextText = 0d;
        bool under = width < OneLine;
        float left = under ? Inset : Inset + (Disc + DiscGap) * (mouth ? 3f : 2f) - DiscGap + WordsGap;
        float right = width - (under ? Inset : _button);
        SettingsUI.Place(_words!, left, under ? Band - 4f : Band * 0.5f - 22f, MathF.Max(40f, right - left), 56f);
        float top = TopFor(width) + 8f;
        SettingsUI.Place(_numbers!, Inset, top, width - Inset * 2f, EyeLines * NumberLine);
        SettingsUI.Place(_mouthNumbers!, Inset, top + EyeLines * NumberLine + 6f, width - Inset * 2f, MouthLines(width) * NumberLine);
        float share = MathF.Min(NameWidth + ValueWidth * 2f, (width - Inset * 2f) / Abreast(width));
        for (int i = 0; i < MouthValues.Length; i++)
        {
            float from = i % Abreast(width) * share, line = i / Abreast(width) * NumberLine;
            SettingsUI.Place(_mouthNames[i].Slot, from, line, NameWidth - 8f, NumberLine);
            SettingsUI.Place(_mouthShown[i].Slot, from + NameWidth - 8f, line, share - NameWidth, NumberLine);
        }
    }

    private static float Unit(float value) => float.IsNaN(value) ? 0f : System.Math.Clamp(value, 0f, 1f);

    private void ShowWords(HeadDevice? head, MouthDevice? mouth)
    {
        bool any = head != null || mouth != null;
        string status = (head != null && mouth != null ? "Settings.Devices.Face.BothLive".AsLocale("Eyes and mouth are coming in")
            : head != null ? "Settings.Devices.Face.EyesLive".AsLocale("Eyes are coming in")
            : mouth != null ? "Settings.Devices.Face.MouthLive".AsLocale("Your mouth is coming in")
            : "Settings.Devices.Face.Nothing".AsLocale("Nothing is coming in")).Resolve();
        string from = string.Empty;
        string eyes = (head?.EyeOwner as IFaceSource) is { } first ? FaceWords.NameOf(first.Kind) : string.Empty;
        string lips = (mouth?.Owner as IFaceSource) is { } second ? FaceWords.NameOf(second.Kind) : string.Empty;
        if (eyes.Length > 0 && lips.Length > 0 && eyes != lips)
            from = "Settings.Devices.Face.FromTwo".AsLocale("from {0} and {1}", eyes, lips).Resolve();
        else if (eyes.Length + lips.Length > 0)
            from = "Settings.Devices.Face.From".AsLocale("from {0}", eyes.Length > 0 ? eyes : lips).Resolve();
        ListingStyle.SetText(_status!, status);
        ListingStyle.SetText(_from!, from);
        SettingsUI.SetFill(_dot!, any ? DashTheme.Positive : DashTheme.TextMuted);
        float left = StatusDot + 8f;
        float width = _fit!.MeasureWidth(_fonts!.Strong, status, SettingsMetrics.LabelSize);
        SettingsUI.SetOffsets(SettingsUI.Rect(_status!.Slot), new float2(left, -22f), float2.Zero);
        float room = _wordsRect!.ArrangedRect.width;
        bool fits = left + width + 8f + _fit.MeasureWidth(_fonts.Body, from, SettingsMetrics.LabelSize) <= room;
        ListingStyle.SetActive(_from!.Slot, fits && from.Length > 0);
        SettingsUI.SetOffsets(SettingsUI.Rect(_from.Slot), new float2(left + width + 8f, -22f), float2.Zero);
        ListingStyle.SetText(_hint!, (any ? "Settings.Devices.Face.Follows".AsLocale("Look around and blink, this follows you")
            : "Settings.Devices.Face.NothingHint".AsLocale("Switch your tracker on below. Until then your avatar's eyes move on their own")).Resolve());
    }

    private void ShowNumbers(HeadDevice? head, MouthDevice? mouth)
    {
        ListingStyle.SetText(_columns[0], "X");
        ListingStyle.SetText(_columns[1], "Y");
        ListingStyle.SetText(_columns[2], "Z");
        ListingStyle.SetText(_columns[3], OpenLabel.Resolve());
        ListingStyle.SetText(_eyeNames[0], LeftLabel.Resolve());
        ListingStyle.SetText(_eyeNames[1], RightLabel.Resolve());
        ListingStyle.SetText(_eyeNames[2], BothLabel.Resolve());
        ListingStyle.SetText(_eyeNames[3], PupilLabel.Resolve());
        Row(0, head != null ? Gaze(head.LeftEyeGazeDirection, head) : null, head?.LeftEyeOpenness ?? 0f);
        Row(1, head != null ? Gaze(head.RightEyeGazeDirection, head) : null, head?.RightEyeOpenness ?? 0f);
        Row(2, head?.CombinedEyeGazeDirection, head == null ? 0f : (head.LeftEyeOpenness + head.RightEyeOpenness) * 0.5f);
        ListingStyle.SetText(_pupilValue!, head == null ? "--" : Plain(head.PupilDilation));

        ListingStyle.SetActive(_mouthNumbers!, mouth != null);
        if (mouth == null)
            return;
        for (int i = 0; i < MouthValues.Length; i++)
        {
            var (name, first, second) = MouthValues[i];
            ListingStyle.SetText(_mouthNames[i], name.Resolve());
            ListingStyle.SetText(_mouthShown[i], first == second ? Plain(mouth.GetWeight(first)) : Plain(mouth.GetWeight(first)) + " " + Plain(mouth.GetWeight(second)));
        }
    }

    private void Row(int line, Vector3? gaze, float open)
    {
        ListingStyle.SetText(_eyeValues[line, 0], gaze is { } x ? Signed(x.X) : "--");
        ListingStyle.SetText(_eyeValues[line, 1], gaze is { } y ? Signed(y.Y) : "--");
        ListingStyle.SetText(_eyeValues[line, 2], gaze is { } z ? Signed(z.Z) : "--");
        ListingStyle.SetText(_eyeValues[line, 3], gaze != null ? Plain(open) : "--");
    }

    private static string Signed(float value) => value.ToString("+0.00;-0.00;+0.00", CultureInfo.InvariantCulture);

    private static string Plain(float value) => value.ToString("0.00", CultureInfo.InvariantCulture);
}
