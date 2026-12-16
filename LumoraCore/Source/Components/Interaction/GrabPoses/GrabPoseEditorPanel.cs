// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text;
using Helio.UI;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Components.UI;
using Lumora.Core.Input;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Interaction;

public sealed partial class GrabPoseEditor
{
    private const float PanelWidth = 540f;
    private const float HeaderHeight = 52f;
    private const float ShellPad = 16f;
    private const float Pad = 16f;
    private const float LabelWidth = 92f;
    private const float ChipHeight = 32f;
    private const float RowPitch = 38f;
    private const float Between = 6f;
    private const float WordsHeight = 54f;
    private const float NoteHeight = 34f;
    private const float ButtonHeight = 40f;
    private const float SectionHeight = 36f;
    private const float Arrow = 12f;
    private const float SlowBlend = 0.4f;

    internal enum Section
    {
        Hands,
        Sliding,
        Groups,
        Speed,
    }

    private static readonly Section[] Sections = { Section.Hands, Section.Sliding, Section.Groups, Section.Speed };

    private const string OpenKey = "GrabPose.OpenSections";

    private readonly HashSet<Section> _open = new();
    private PanelShell? _shell;
    private FontProvider? _regular;
    private FontProvider? _strong;
    private ImageProvider? _shut;
    private ImageProvider? _opened;
    private Slot? _rows;
    private string _built = string.Empty;
    private readonly List<(SettingsChip Chip, bool Primary, Func<bool>? On, Func<bool>? Can)> _chips = new();
    private readonly List<(Text Text, Func<string> Says)> _live = new();

    internal PanelShell? Panel => _shell;

    internal bool IsOpen(Section section) => _open.Contains(section);

    private static float Width => PanelWidth - ShellPad - Pad * 2f;

    private void BuildPanel()
    {
        foreach (string name in (Settings.ReadValue(OpenKey, string.Empty) ?? string.Empty).Split(','))
        {
            if (Enum.TryParse(name, out Section section) && Enum.IsDefined(section))
                _open.Add(section);
        }
        var slot = Slot.AddSlot("Panel");
        _shell = slot.AttachComponent<PanelShell>();
        _shell.Title.Value = GrabPoseLocale.Title.Resolve() + ": " + (_item?.Slot?.Name.Value ?? string.Empty);
        _shell.Size.Value = new float2(PanelWidth, 400f);
        _shell.DrawOverWorld();
        _shell.CloseRequested += _ => End();
        var fonts = slot.AddSlot("Fonts");
        _regular = Font(fonts, DashTheme.FontRegular);
        _strong = Font(fonts, DashTheme.FontSemibold);
        _shut = Icon(fonts, "forward");
        _opened = Icon(fonts, "chevron-down");
        _shell.Font.Target = _strong;
        PlacePanel(slot);
        RefreshPanel();
    }

    private static FontProvider Font(Slot slot, Uri url)
    {
        var font = slot.AttachComponent<FontProvider>();
        font.URL.Value = url;
        font.FallbackURLs.Add(DashTheme.FontRegular);
        return font;
    }

    private static ImageProvider Icon(Slot slot, string name)
    {
        var icon = slot.AttachComponent<ImageProvider>();
        icon.URL.Value = new Uri("res://Assets/Textures/Icons/" + name + ".svg");
        return icon;
    }

    // to the left of the item as the builder sees it, never over it
    private void PlacePanel(Slot panel)
    {
        InspectorSpawnPose.PlaceInFront(panel, World!, InspectorUI.PanelScale);
        var head = Me?.HeadSlot;
        if (head is not { IsDestroyed: false } || _item is not { } item)
            return;
        var centre = SlotBoundsHelper.TryComputeWorldBounds(item.Slot, out var bounds) ? bounds.Center : item.Slot.GlobalPosition;
        var up = InspectorSpawnPose.PersonFrame(World!) * float3.Up;
        var toward = centre - head.GlobalPosition;
        toward -= up * float3.Dot(toward, up);
        if (toward.LengthSquared < 1e-4f)
            return;
        float far = MathF.Min(toward.Length, InspectorSpawnPose.PanelDistance * 1.3f * Size);
        far = MathF.Max(far, InspectorSpawnPose.WorkingDistance * Size);
        var aside = floatQ.AxisAngle(up, 0.62f) * toward.Normalized;
        var at = head.GlobalPosition + aside * far - up * (0.12f * Size);
        panel.GlobalPosition = at;
        panel.GlobalRotation = InspectorSpawnPose.Facing(World!, at, panel.GlobalRotation);
    }

    // folding Groups while a step is selected goes back to the hold, so nothing hidden is being edited
    internal void Fold(Section section)
    {
        if (section == Section.Groups && Group != null)
        {
            _open.Remove(section);
            BackToHold();
        }
        else if (!_open.Remove(section))
            _open.Add(section);
        var names = new List<string>();
        foreach (var open in Sections)
        {
            if (_open.Contains(open))
                names.Add(open.ToString());
        }
        Settings.WriteValue(OpenKey, string.Join(',', names));
    }

    // a step has no slide or speed of its own. opening a group from the inspector shows Groups even when its folded
    private bool Offers(Section section) => section is Section.Hands or Section.Groups || Group == null;

    private bool Unfolded(Section section) => _open.Contains(section) || section == Section.Groups && Group != null;

    private static LocaleText TitleOf(Section section) => section switch
    {
        Section.Hands => GrabPoseLocale.Hands,
        Section.Sliding => GrabPoseLocale.Sliding,
        Section.Groups => GrabPoseLocale.TriggerAndGroups,
        _ => GrabPoseLocale.Speed,
    };

    internal string Summary(Section section)
    {
        if (Chosen() is not { } pose || _item is not { } item)
            return string.Empty;
        var says = new List<string>();
        switch (section)
        {
            case Section.Hands:
                says.Add((pose.Hand.Value switch { GrabPoseSide.Left => GrabPoseLocale.OnlyLeft, GrabPoseSide.Right => GrabPoseLocale.OnlyRight, _ => GrabPoseLocale.Both }).Resolve());
                if (pose.Hand.Value == GrabPoseSide.Both && pose.PlacesHand.Value)
                    says.Add(GrabPoseLocale.MirroredBy(NameOf(pose.MirrorAcross.Value).Resolve()).Resolve());
                break;
            case Section.Sliding:
                var way = WayOf(pose);
                says.Add((way switch { SlideWay.Up => GrabPoseLocale.SlideUp, SlideWay.Side => GrabPoseLocale.SlideSide, SlideWay.Deep => GrabPoseLocale.SlideDeep, _ => GrabPoseLocale.No }).Resolve());
                if (way == SlideWay.None)
                    break;
                if (pose.TurnMax.Value > pose.TurnMin.Value)
                    says.Add((pose.TurnMax.Value - pose.TurnMin.Value > 359f ? GrabPoseLocale.TurnFull : GrabPoseLocale.TurnHalf).Resolve());
                says.Add(NameOf(pose.SlideWhen.Value).Resolve());
                break;
            case Section.Groups:
                foreach (var group in item.Groups)
                    says.Add(NameOf(group));
                if (says.Count == 0)
                    says.Add(GrabPoseLocale.NoGroups.Resolve());
                break;
            default:
                float time = pose.BlendTime.Value;
                says.Add(time <= 0f ? GrabPoseLocale.SpeedNow.Resolve() : time == GrabPose.DefaultBlendTime ? GrabPoseLocale.SpeedQuick.Resolve()
                    : time == SlowBlend ? GrabPoseLocale.SpeedSlow.Resolve() : time.ToString("0.##") + " s");
                break;
        }
        return string.Join("  ·  ", says);
    }

    private static LocaleText NameOf(GrabPoseMirror across) => across switch
    {
        GrabPoseMirror.UpDown => GrabPoseLocale.AcrossUpDown,
        GrabPoseMirror.FrontBack => GrabPoseLocale.AcrossFrontBack,
        _ => GrabPoseLocale.AcrossLeftRight,
    };

    private static LocaleText NameOf(GrabPoseSlide when) => when switch
    {
        GrabPoseSlide.LightSqueeze => GrabPoseLocale.WhenLight,
        GrabPoseSlide.WhenGrabbed => GrabPoseLocale.WhenGrabbed,
        _ => GrabPoseLocale.WhenAlways,
    };

    private string NameOf(GrabPoseGroup group)
    {
        var follows = group.Follows.Value;
        int at = 0, alike = 0, atAlike = 0;
        var groups = _item!.Groups;
        for (int i = 0; i < groups.Count; i++)
        {
            if (groups[i].Follows.Value == follows)
                alike++;
            if (!ReferenceEquals(groups[i], group))
                continue;
            at = i + 1;
            atAlike = alike;
        }
        if (follows == GrabPoseFollow.Nothing)
            return GrabPoseLocale.Group(at).Resolve();
        string name = (follows == GrabPoseFollow.Trigger ? GrabPoseLocale.Trigger : GrabPoseLocale.Grip).Resolve();
        return alike > 1 ? name + " " + atAlike : name;
    }

    // layout key, the rows are laid out again when it changes
    private string Layout()
    {
        var pose = Chosen();
        var text = new StringBuilder();
        foreach (var group in _item!.Groups)
            text.Append((int)group.Follows.Value).Append(ReferenceEquals(group, Group) ? '*' : ' ');
        text.Append('/').Append(Listed()?.Count ?? 0).Append(Group == null ? 'h' : 'g');
        if (pose != null)
            text.Append((int)pose.Hand.Value).Append(pose.PlacesHand.Value ? 'p' : '-').Append(WayOf(pose) == SlideWay.None ? '-' : 's');
        else
            text.Append('e');
        foreach (var section in Sections)
            text.Append(_open.Contains(section) ? '1' : '0');
        return text.Append(LocaleManager.CurrentLocale).ToString();
    }

    private void RefreshPanel()
    {
        if (_shell is not { IsDestroyed: false } || _ending)
            return;
        string layout = Layout();
        if (layout != _built)
        {
            _built = layout;
            BuildRows();
        }
        foreach (var (text, says) in _live)
        {
            string now = says();
            if (text.Content.Value != now)
                text.Content.Value = now;
        }
        foreach (var (chip, primary, on, can) in _chips)
            Paint(chip, primary, on?.Invoke() == true, can?.Invoke() != false);
    }

    private static void Paint(SettingsChip chip, bool primary, bool on, bool can)
    {
        chip.SetInteractable(can);
        if (primary)
            chip.SetPaint(DashTheme.Accent, DashTheme.AccentHover, DashTheme.Outline, DashTheme.OnAccent);
        else if (on)
            chip.SetPaint(DashTheme.AccentSoft, DashTheme.AccentSoft, DashTheme.Accent, DashTheme.Text, 1.5f);
        else
            chip.SetPaint(DashTheme.Surface, DashTheme.SurfaceHover, DashTheme.Outline, can ? DashTheme.TextDim : DashTheme.TextMuted);
    }

    private void BuildRows()
    {
        _chips.Clear();
        _live.Clear();
        _peek = null;
        if (_rows is { IsDestroyed: false })
            _rows.Destroy();
        _rows = SettingsUI.Fill(_shell!.ContentSlot!, "Rows");
        float y = 12f;
        _live.Add((Lines("Words", DashTheme.FontBody, DashTheme.Text, WordsHeight, ref y), () => Words));
        y += 8f;

        var pose = Chosen();
        if (pose != null)
            BuildPose(pose, ref y);
        else if (Group == null)
        {
            Button(GrabPoseLocale.First, AddPose, Pad, y, Width, primary: true);
            y += ButtonHeight;
        }

        y += 10f;
        float half = (Width - Between) * 0.5f;
        Button(GrabPoseLocale.Undo, Undo, Pad, y, half, can: () => CanUndo);
        Button(GrabPoseLocale.Done, End, Pad + half + Between, y, half, primary: pose != null);
        y += ButtonHeight + 14f;

        var size = new float2(PanelWidth, HeaderHeight + ShellPad + y);
        if (_shell.Size.Value != size)
            _shell.Size.Value = size;
    }

    private void BuildPose(GrabPose pose, ref float y)
    {
        float third = (Width - Between * 2f) / 3f;
        Button(GrabPoseLocale.Close, CloseFingers, Pad, y, third, primary: true);
        Button(GrabPoseLocale.Open, OpenHand, Pad + third + Between, y, third);
        Button(GrabPoseLocale.CopyMine, CopyMine, Pad + (third + Between) * 2f, y, third, on: () => Copying);
        y += ButtonHeight + 8f;

        var shown = Row(GrabPoseLocale.Showing, ref y);
        shown.Add(GrabPoseLocale.Left, () => ShowSide(Chirality.Left), () => _side == Chirality.Left, () => Chosen()?.Fits(Chirality.Left) == true);
        shown.Add(GrabPoseLocale.Right, () => ShowSide(Chirality.Right), () => _side == Chirality.Right, () => Chosen()?.Fits(Chirality.Right) == true);
        shown.Lay();

        var moves = Row(GrabPoseLocale.Moves, ref y);
        moves.Add(GrabPoseLocale.Hand, ToggleHand, () => Chosen()?.PlacesHand.Value == true);
        foreach (var type in HandPoseHelper.Fingers)
            moves.Add(NameOf(type), () => ToggleFinger(type), () => Chosen()?.Finger(type).Posed.Value == true);
        moves.Lay();

        if (Group == null)
        {
            int count = Listed()?.Count ?? 0;
            if (count > 1)
                Numbers(GrabPoseLocale.Pose, count, ref y);
            else
            {
                Chip(GrabPoseLocale.Another.Resolve(), AddPose, Pad, y, Width);
                y += RowPitch;
            }
        }

        y += 6f;
        foreach (var section in Sections)
        {
            if (!Offers(section))
                continue;
            bool open = Unfolded(section);
            Header(section, open, ref y);
            if (!open)
                continue;
            y += 4f;
            switch (section)
            {
                case Section.Hands: BuildHands(pose, ref y); break;
                case Section.Sliding: BuildSliding(pose, ref y); break;
                case Section.Groups: BuildGroups(ref y); break;
                default: BuildSpeed(ref y); break;
            }
            y += 6f;
        }
    }

    private void BuildHands(GrabPose pose, ref float y)
    {
        var made = Row(GrabPoseLocale.For, ref y);
        made.Add(GrabPoseLocale.Both, () => MakeFor(GrabPoseSide.Both), () => Chosen()?.Hand.Value == GrabPoseSide.Both);
        made.Add(GrabPoseLocale.Left, () => MakeFor(GrabPoseSide.Left), () => Chosen()?.Hand.Value == GrabPoseSide.Left);
        made.Add(GrabPoseLocale.Right, () => MakeFor(GrabPoseSide.Right), () => Chosen()?.Hand.Value == GrabPoseSide.Right);
        made.Lay();
        if (pose.Hand.Value != GrabPoseSide.Both || !pose.PlacesHand.Value)
            return;
        var across = Row(GrabPoseLocale.Mirrored, ref y);
        foreach (var way in new[] { GrabPoseMirror.LeftRight, GrabPoseMirror.UpDown, GrabPoseMirror.FrontBack })
            across.Add(NameOf(way), () => MirrorBy(way), () => Chosen()?.MirrorAcross.Value == way, pointed: on => Peek(way, on));
        across.Lay();
        Note(GrabPoseLocale.MirrorNote, ref y);
    }

    private void Peek(GrabPoseMirror way, bool on)
    {
        if (on)
            _peek = way;
        else if (_peek == way)
            _peek = null;
    }

    private void BuildSliding(GrabPose pose, ref float y)
    {
        if (!pose.PlacesHand.Value)
        {
            Note(GrabPoseLocale.SlideNeedsHand, ref y);
            return;
        }
        var slides = Row(GrabPoseLocale.Slides, ref y);
        slides.Add(GrabPoseLocale.No, () => SlideAlong(SlideWay.None), () => Is(SlideWay.None), weight: 0.7f);
        slides.Add(GrabPoseLocale.SlideUp, () => SlideAlong(SlideWay.Up), () => Is(SlideWay.Up));
        slides.Add(GrabPoseLocale.SlideSide, () => SlideAlong(SlideWay.Side), () => Is(SlideWay.Side));
        slides.Add(GrabPoseLocale.SlideDeep, () => SlideAlong(SlideWay.Deep), () => Is(SlideWay.Deep));
        slides.Lay();
        if (WayOf(pose) == SlideWay.None)
        {
            Note(GrabPoseLocale.SlideNote, ref y);
            return;
        }
        var turns = Row(GrabPoseLocale.Turns, ref y);
        turns.Add(GrabPoseLocale.No, () => TurnRound(0f), () => Chosen()?.TurnMax.Value == 0f, weight: 0.7f);
        turns.Add(GrabPoseLocale.TurnHalf, () => TurnRound(90f), () => Chosen()?.TurnMax.Value == 90f);
        turns.Add(GrabPoseLocale.TurnFull, () => TurnRound(180f), () => Chosen()?.TurnMax.Value == 180f);
        turns.Lay();
        var when = Row(GrabPoseLocale.When, ref y);
        foreach (var way in new[] { GrabPoseSlide.Always, GrabPoseSlide.LightSqueeze, GrabPoseSlide.WhenGrabbed })
            when.Add(NameOf(way), () => SlideIn(way), () => Chosen()?.SlideWhen.Value == way);
        when.Lay();
    }

    private void BuildGroups(ref float y)
    {
        var groups = _item!.Groups;
        if (groups.Count == 0)
        {
            var make = Row(GrabPoseLocale.Make, ref y);
            make.Add(GrabPoseLocale.TriggerFinger, () => AddGroup(GrabPoseFollow.Trigger));
            make.Add(GrabPoseLocale.AddGroup, () => AddGroup(GrabPoseFollow.Nothing));
            make.Lay();
            Note(GrabPoseLocale.GroupNote, ref y);
            return;
        }
        var row = Row(GrabPoseLocale.Working, ref y);
        row.Add(GrabPoseLocale.Hold, BackToHold, () => Group == null, weight: 1.2f);
        foreach (var group in groups)
            row.Add(NameOf(group), () => Select(group, 0), () => ReferenceEquals(Group, group));
        row.Add(GrabPoseLocale.AddGroup, () => AddGroup(GrabPoseFollow.Nothing), weight: 1.2f);
        row.Lay();
        if (Group == null)
            return;
        Numbers(GrabPoseLocale.Step, Listed()?.Count ?? 0, ref y);
        var follows = Row(GrabPoseLocale.Follows, ref y);
        follows.Add(GrabPoseLocale.Nothing, () => Follow(GrabPoseFollow.Nothing), () => Group?.Follows.Value == GrabPoseFollow.Nothing);
        follows.Add(GrabPoseLocale.Trigger, () => Follow(GrabPoseFollow.Trigger), () => Group?.Follows.Value == GrabPoseFollow.Trigger);
        follows.Add(GrabPoseLocale.Grip, () => Follow(GrabPoseFollow.Grip), () => Group?.Follows.Value == GrabPoseFollow.Grip);
        follows.Lay();
    }

    private void BuildSpeed(ref float y)
    {
        var speed = Row(GrabPoseLocale.Closes, ref y);
        speed.Add(GrabPoseLocale.SpeedNow, () => CloseIn(0f), () => Chosen()?.BlendTime.Value == 0f);
        speed.Add(GrabPoseLocale.SpeedQuick, () => CloseIn(GrabPose.DefaultBlendTime), () => Chosen()?.BlendTime.Value == GrabPose.DefaultBlendTime);
        speed.Add(GrabPoseLocale.SpeedSlow, () => CloseIn(SlowBlend), () => Chosen()?.BlendTime.Value == SlowBlend);
        speed.Lay();
    }

    private void Numbers(LocaleText label, int count, ref float y)
    {
        var row = Row(label, ref y);
        for (int i = 0; i < count; i++)
        {
            int at = i;
            row.Add((i + 1).ToString(), () => Select(_group, at), () => _at == at && !_playing, weight: 0.5f);
        }
        row.Add(GrabPoseLocale.New, AddPose);
        if (Group != null)
            row.Add(GrabPoseLocale.Play, Play, () => _playing, () => Listed()?.Count > 1);
        row.Add(GrabPoseLocale.Delete, Group != null && count <= 1 ? DeleteGroup : DeletePose);
        row.Lay();
    }

    private bool Is(SlideWay way) => Chosen() is { } pose && WayOf(pose) == way;

    private static LocaleText NameOf(FingerType type) => type switch
    {
        FingerType.Thumb => GrabPoseLocale.Thumb,
        FingerType.Index => GrabPoseLocale.Index,
        FingerType.Middle => GrabPoseLocale.Middle,
        FingerType.Ring => GrabPoseLocale.Ring,
        _ => GrabPoseLocale.Little,
    };

    private Text Lines(string name, float size, in color tint, float height, ref float y)
    {
        var slot = SettingsUI.Child(_rows!, name, new float2(0f, 1f), new float2(0f, 1f), new float2(Pad, -(y + height)), new float2(Pad + Width, -y));
        var text = slot.AttachComponent<Text>();
        text.Font.Target = _regular!;
        text.Size.Value = size;
        text.Color.Value = tint;
        text.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        text.VerticalAlignment.Value = TextVerticalAlignment.Top;
        text.WordWrap.Value = true;
        y += height;
        return text;
    }

    private void Note(LocaleText words, ref float y)
    {
        y += 2f;
        Lines("Note", DashTheme.FontSmall, DashTheme.TextDim, NoteHeight, ref y).Content.Value = words.Resolve();
    }

    private void Header(Section section, bool open, ref float y)
    {
        var slot = SettingsUI.Child(_rows!, section.ToString(), new float2(0f, 1f), new float2(0f, 1f),
            new float2(Pad, -(y + SectionHeight)), new float2(Pad + Width, -y));
        var panel = SettingsUI.Panel(slot, DashTheme.GlassCard, open ? DashTheme.OutlineStrong : DashTheme.Outline, DashTheme.RadiusControl);
        var button = slot.AttachComponent<Button>();
        button.HoverEntered += _ => SettingsUI.SetFill(panel, DashTheme.GlassCardHover);
        button.HoverExited += _ => SettingsUI.SetFill(panel, DashTheme.GlassCard);
        button.Clicked += (_, _) => Press(() => Fold(section));

        const float inset = 12f;
        var arrow = SettingsUI.Child(slot, "Arrow", new float2(0f, 0.5f), new float2(0f, 0.5f),
            new float2(inset, -Arrow * 0.5f), new float2(inset + Arrow, Arrow * 0.5f)).AttachComponent<Image>();
        arrow.PreserveAspect.Value = true;
        arrow.HitTarget.Value = false;
        arrow.Texture.Target = (open ? _opened : _shut)!;
        arrow.Tint.Value = open ? DashTheme.Accent : DashTheme.TextDim;
        const float nameLeft = inset + Arrow + 10f;
        float nameWidth = open ? Width - nameLeft - inset : 160f;
        var name = SettingsUI.Label(slot, "Name", _strong, DashTheme.FontBody, DashTheme.Text, TextHorizontalAlignment.Left,
            float2.Zero, new float2(0f, 1f), new float2(nameLeft, 0f), new float2(nameLeft + nameWidth, 0f), shrinkToFit: true);
        name.HitTarget.Value = false;
        name.Content.Value = TitleOf(section).Resolve();
        y += SectionHeight + 4f;
        if (open)
            return;
        var set = SettingsUI.Label(slot, "Set", _regular, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Right,
            float2.Zero, float2.One, new float2(nameLeft + nameWidth + 8f, 0f), new float2(-inset, 0f), shrinkToFit: true);
        set.HitTarget.Value = false;
        _live.Add((set, () => Summary(section)));
    }

    private void Button(LocaleText label, Action press, float x, float y, float width, bool primary = false, Func<bool>? on = null, Func<bool>? can = null)
    {
        var slot = SettingsUI.Child(_rows!, label.Fallback ?? "Button", new float2(0f, 1f), new float2(0f, 1f), new float2(x, -(y + ButtonHeight)), new float2(x + width, -y));
        var chip = SettingsChip.Build(slot, _strong, DashTheme.FontBody, DashTheme.RadiusControl);
        chip.Text.Content.Value = label.Resolve();
        chip.Button.Clicked += (_, _) => Press(press);
        _chips.Add((chip, primary, on, can));
    }

    private SettingsChip Chip(string words, Action press, float x, float y, float width, Func<bool>? on = null, Func<bool>? can = null)
    {
        var slot = SettingsUI.Child(_rows!, words, new float2(0f, 1f), new float2(0f, 1f), new float2(x, -(y + ChipHeight)), new float2(x + width, -y));
        var chip = SettingsChip.Build(slot, _regular, DashTheme.FontSmall, DashTheme.RadiusControl);
        chip.Text.Content.Value = words;
        chip.Button.Clicked += (_, _) => Press(press);
        _chips.Add((chip, false, on, can));
        return chip;
    }

    private void Press(Action act)
    {
        if (!_ending && !IsDestroyed)
            act();
    }

    private RowMaker Row(LocaleText label, ref float y)
    {
        var name = SettingsUI.Label(_rows!, label.Fallback ?? "Row", _regular, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(0f, 1f), new float2(Pad, -(y + ChipHeight)), new float2(Pad + LabelWidth - 8f, -y), shrinkToFit: true);
        name.Content.Value = label.Resolve();
        var row = new RowMaker(this, y);
        y += RowPitch;
        return row;
    }

    private sealed class RowMaker
    {
        private readonly GrabPoseEditor _editor;
        private readonly float _y;
        private readonly List<(string Words, Action Press, Func<bool>? On, Func<bool>? Can, float Weight, Action<bool>? Pointed)> _cells = new();

        public RowMaker(GrabPoseEditor editor, float y)
        {
            _editor = editor;
            _y = y;
        }

        public void Add(LocaleText words, Action press, Func<bool>? on = null, Func<bool>? can = null, float weight = 1f, Action<bool>? pointed = null)
            => Add(words.Resolve(), press, on, can, weight, pointed);

        public void Add(string words, Action press, Func<bool>? on = null, Func<bool>? can = null, float weight = 1f, Action<bool>? pointed = null)
            => _cells.Add((words, press, on, can, weight, pointed));

        public void Lay()
        {
            float left = Pad + LabelWidth;
            float width = PanelWidth - ShellPad - Pad - left - Between * (_cells.Count - 1);
            float sum = 0f;
            foreach (var cell in _cells)
                sum += cell.Weight;
            foreach (var cell in _cells)
            {
                float own = width * cell.Weight / sum;
                var chip = _editor.Chip(cell.Words, cell.Press, left, _y, own, cell.On, cell.Can);
                if (cell.Pointed is { } pointed)
                {
                    chip.Button.HoverEntered += _ => pointed(true);
                    chip.Button.HoverExited += _ => pointed(false);
                }
                left += own + Between;
            }
        }
    }
}
