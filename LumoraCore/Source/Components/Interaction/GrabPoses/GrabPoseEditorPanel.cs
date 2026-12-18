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
    private const float IconSize = 15f;
    private const float SlideStep = 0.01f;
    private const float TurnStep = 15f;
    private const float TimeStep = 0.05f;

    internal enum Section
    {
        Hands,
        Sliding,
        Copies,
        Groups,
        Speed,
    }

    private static readonly Section[] Sections = { Section.Hands, Section.Sliding, Section.Copies, Section.Groups, Section.Speed };

    private const string OpenKey = "GrabPose.OpenSections";

    private readonly HashSet<Section> _open = new();
    private PanelShell? _shell;
    private FontProvider? _regular;
    private FontProvider? _strong;
    private ImageProvider? _shut;
    private ImageProvider? _opened;
    private ImageProvider? _playIcon;
    private Slot? _rows;
    private string _built = string.Empty;
    private readonly List<(SettingsChip Chip, bool Primary, bool Danger, Image? Icon, Func<bool>? On, Func<bool>? Can)> _chips = new();
    private readonly List<(Text Text, Func<string> Says)> _live = new();

    // the slide and turn arrows over the item, only while the builder has this ticked. not kept, every editor starts with
    // them off so they never show by themselves - xlinka
    private bool _showAxes;
    // the pose "Your own" was pressed for, its two ends marked with the ghost hand
    private GrabPose? _ownFor;
    private float3? _oneEnd;
    private bool _mirrorLeftRight = true, _mirrorUpDown, _mirrorFrontBack;
    private SlideWay _roundWay = SlideWay.Up;
    private int _roundCount = 3;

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
        // the backing every inspector window has, solid from behind. drawn over the world it showed its rows through
        // the back - xlinka
        slot.GetOrAttachComponent<UITheme>().ApplyTo(_shell);
        _shell.CloseRequested += _ => End();
        var fonts = slot.AddSlot("Fonts");
        _regular = Font(fonts, DashTheme.FontRegular);
        _strong = Font(fonts, DashTheme.FontSemibold);
        _shut = Icon(fonts, "forward");
        _opened = Icon(fonts, "chevron-down");
        _playIcon = Icon(fonts, "media-play");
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
        Section.Copies => GrabPoseLocale.Copies,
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
                says.Add((Own(pose) ? GrabPoseLocale.SlideOwn : way switch { SlideWay.Up => GrabPoseLocale.SlideUp, SlideWay.Side => GrabPoseLocale.SlideSide, SlideWay.Deep => GrabPoseLocale.SlideDeep, _ => GrabPoseLocale.No }).Resolve());
                if (pose.TurnsRound)
                    says.Add(TurnText());
                if (!pose.Slides)
                    break;
                says.Add(NameOf(pose.SlideWhen.Value).Resolve());
                break;
            case Section.Copies:
                says.Add(GrabPoseLocale.PoseCount(Listed()?.Count ?? 0).Resolve());
                break;
            case Section.Groups:
                foreach (var group in item.Groups)
                    says.Add(NameOf(group));
                if (says.Count == 0)
                    says.Add(GrabPoseLocale.NoGroups.Resolve());
                break;
            default:
                float time = pose.BlendTime.Value;
                if (time <= 0f || time == GrabPose.DefaultBlendTime || time == SlowBlend)
                    says.Add((time <= 0f ? GrabPoseLocale.SpeedNow : time == GrabPose.DefaultBlendTime ? GrabPoseLocale.SpeedQuick : GrabPoseLocale.SpeedSlow).Resolve());
                if (time > 0f)
                    says.Add(TimeText());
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

    private static LocaleText NameOfAxis(SlideWay way) => way switch
    {
        SlideWay.Side => GrabPoseLocale.AxisSide,
        SlideWay.Deep => GrabPoseLocale.AxisDeep,
        _ => GrabPoseLocale.AxisUp,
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
            text.Append((int)pose.Hand.Value).Append(pose.PlacesHand.Value ? 'p' : '-').Append(pose.SlidesAlong ? 's' : '-')
                .Append(pose.TurnsRound ? 't' : '-').Append(Own(pose) ? 'o' : '-');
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
        foreach (var (chip, primary, danger, icon, on, can) in _chips)
            Paint(chip, icon, primary, danger, on?.Invoke() == true, can?.Invoke() != false);
    }

    private static void Paint(SettingsChip chip, Image? icon, bool primary, bool danger, bool on, bool can)
    {
        chip.SetInteractable(can);
        color ink;
        if (primary)
            chip.SetPaint(DashTheme.Accent, DashTheme.AccentHover, DashTheme.Outline, ink = DashTheme.OnAccent);
        else if (danger)
            chip.SetPaint(DashTheme.Negative.WithAlpha(0.14f), DashTheme.Negative.WithAlpha(0.26f), DashTheme.Negative.WithAlpha(0.45f), ink = can ? DashTheme.NegativeHover : DashTheme.TextMuted);
        else if (on)
            chip.SetPaint(DashTheme.AccentSoft, DashTheme.AccentSoft, DashTheme.Accent, ink = DashTheme.Text, 1.5f);
        else
            chip.SetPaint(DashTheme.Surface, DashTheme.SurfaceHover, DashTheme.Outline, ink = can ? DashTheme.TextDim : DashTheme.TextMuted);
        if (icon != null && icon.Tint.Value != ink)
            icon.Tint.Value = ink;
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

        // what is being worked on comes first, so a step is never edited thinking it is the hold
        if (_item!.Groups.Count > 0)
            BuildPicker(ref y);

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

    private void BuildPicker(ref float y)
    {
        var row = Row(GrabPoseLocale.Working, ref y);
        row.Add(GrabPoseLocale.Hold, BackToHold, () => Group == null, weight: 1.2f);
        foreach (var group in _item!.Groups)
            row.Add(NameOf(group), () => Select(group, 0), () => ReferenceEquals(Group, group));
        row.Add(GrabPoseLocale.AddGroup, () => AddGroup(GrabPoseFollow.Nothing), weight: 1.2f);
        row.Lay();
        y += 4f;
    }

    private void BuildPose(GrabPose pose, ref float y)
    {
        var shown = Row(GrabPoseLocale.Showing, ref y);
        shown.Add(GrabPoseLocale.Left, () => ShowSide(Chirality.Left), () => _side == Chirality.Left, () => Chosen()?.Fits(Chirality.Left) == true);
        shown.Add(GrabPoseLocale.Right, () => ShowSide(Chirality.Right), () => _side == Chirality.Right, () => Chosen()?.Fits(Chirality.Right) == true);
        shown.Lay();

        var moves = Row(GrabPoseLocale.Moves, ref y);
        moves.Add(GrabPoseLocale.Hand, ToggleHand, () => Chosen()?.PlacesHand.Value == true);
        foreach (var type in HandPoseHelper.Fingers)
            moves.Add(NameOf(type), () => ToggleFinger(type), () => Chosen()?.Finger(type).Posed.Value == true);
        moves.Lay();

        // the presets act on the fingers ticked just above, so they sit under them and say what they are
        var presets = Row(GrabPoseLocale.Presets, ref y);
        // a preset that asked lights up till it is pressed again or the ask runs out
        presets.Add(GrabPoseLocale.Close, CloseFingers, () => Armed(nameof(CloseFingers)));
        presets.Add(GrabPoseLocale.Open, OpenHand, () => Armed(nameof(OpenHand)));
        presets.Add(GrabPoseLocale.CopyMine, CopyMine, () => Copying);
        presets.Lay();

        int count = Listed()?.Count ?? 0;
        if (Group != null)
            Numbers(GrabPoseLocale.Step, count, ref y);
        else if (count > 1)
            Numbers(GrabPoseLocale.Pose, count, ref y);
        else
        {
            Chip(GrabPoseLocale.Another.Resolve(), AddPose, Pad, y, Width);
            y += RowPitch;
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
                case Section.Copies: BuildCopies(ref y); break;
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

    private static bool Cardinal(float3 axis)
    {
        float x = MathF.Abs(axis.x), y = MathF.Abs(axis.y), z = MathF.Abs(axis.z), most = MathF.Max(x, MathF.Max(y, z));
        return most >= 0.999f * MathF.Sqrt(axis.LengthSquared);
    }

    private bool Own(GrabPose pose) => ReferenceEquals(_ownFor, pose) || pose.SlidesAlong && !Cardinal(pose.SlideAxis.Value);

    private void BuildSliding(GrabPose pose, ref float y)
    {
        if (!pose.PlacesHand.Value)
        {
            Note(GrabPoseLocale.SlideNeedsHand, ref y);
            return;
        }
        var slides = Row(GrabPoseLocale.Slides, ref y);
        slides.Add(GrabPoseLocale.No, () => { _ownFor = null; SlideAlong(SlideWay.None); }, () => Chosen() is { } p && !Own(p) && Is(SlideWay.None), weight: 0.6f);
        foreach (var way in new[] { SlideWay.Up, SlideWay.Side, SlideWay.Deep })
            slides.Add(way switch { SlideWay.Up => GrabPoseLocale.SlideUp, SlideWay.Side => GrabPoseLocale.SlideSide, _ => GrabPoseLocale.SlideDeep },
                () => { _ownFor = null; SlideAlong(way); }, () => Chosen() is { } p && !Own(p) && Is(way));
        slides.Add(GrabPoseLocale.SlideOwn, OwnSlide, () => Chosen() is { } p && Own(p), weight: 0.85f);
        slides.Lay();
        if (Own(pose))
        {
            var ends = Row(GrabPoseLocale.Ends, ref y);
            ends.Add(GrabPoseLocale.OneEnd, () => MarkEnd(true), () => _oneEnd != null && ReferenceEquals(_ownFor, Chosen()));
            ends.Add(GrabPoseLocale.OtherEnd, () => MarkEnd(false), can: () => _oneEnd != null && ReferenceEquals(_ownFor, Chosen()));
            ends.Lay();
        }
        if (pose.SlidesAlong)
        {
            var reach = Row(GrabPoseLocale.Reaches, ref y);
            reach.Add("−", () => Reach(-SlideStep), weight: 0.45f);
            reach.Value(ReachText, 1.1f);
            reach.Add("+", () => Reach(SlideStep), weight: 0.45f);
            reach.Add(GrabPoseLocale.Whole, () => SlideAlong(WayOf(Chosen()!)), can: () => Chosen() is { } p && !Own(p), weight: 1.2f);
            reach.Lay();
        }
        // turning goes on and off by itself, with or without a slide - xlinka
        var turns = Row(GrabPoseLocale.Turns, ref y);
        turns.Add(GrabPoseLocale.No, () => TurnRound(0f), () => Chosen()?.TurnsRound == false, weight: 0.6f);
        turns.Add(GrabPoseLocale.TurnHalf, () => TurnRound(90f), () => Chosen()?.TurnMax.Value == 90f);
        turns.Add(GrabPoseLocale.TurnFull, () => TurnRound(180f), () => Chosen()?.TurnMax.Value == 180f);
        turns.Add("−", () => TurnBy(-TurnStep), can: () => Chosen()?.TurnsRound == true, weight: 0.45f);
        turns.Value(TurnText, 0.75f);
        turns.Add("+", () => TurnBy(TurnStep), weight: 0.45f);
        turns.Lay();
        if (pose.TurnsRound)
        {
            var about = Row(GrabPoseLocale.TurnAxis, ref y);
            about.Add(GrabPoseLocale.SlideLine, () => { if (Chosen() is { SlidesAlong: true } p) SetTurn(p.SlideAxis.Value, p.TurnMin.Value, p.TurnMax.Value); },
                () => Chosen() is { } p && p.SlidesAlong && TurnsAlongSlide(p), () => Chosen()?.SlidesAlong == true);
            foreach (var way in new[] { SlideWay.Up, SlideWay.Side, SlideWay.Deep })
                about.Add(NameOfAxis(way), () => TurnAbout(way), () => Chosen() is { } p && !(p.SlidesAlong && TurnsAlongSlide(p)) && TurnWayOf(p) == way);
            about.Lay();
        }
        if (pose.Slides)
        {
            var when = Row(GrabPoseLocale.When, ref y);
            foreach (var way in new[] { GrabPoseSlide.Always, GrabPoseSlide.LightSqueeze, GrabPoseSlide.WhenGrabbed })
                when.Add(NameOf(way), () => SlideIn(way), () => Chosen()?.SlideWhen.Value == way);
            when.Lay();
        }
        var axes = Row(GrabPoseLocale.Axes, ref y);
        axes.Add(GrabPoseLocale.ShowAxes, ToggleAxes, () => _showAxes);
        axes.Lay();
        if (!pose.Slides)
            Note(GrabPoseLocale.SlideNote, ref y);
    }

    private static bool TurnsAlongSlide(GrabPose pose)
    {
        var turn = pose.TurnAxis.Value;
        if (turn.LengthSquared < 1e-10f)
            return true;
        var slide = pose.SlideAxis.Value;
        return slide.LengthSquared > 1e-10f && MathF.Abs(float3.Dot(turn.Normalized, slide.Normalized)) > 0.999f;
    }

    private void ToggleAxes() => _showAxes = !_showAxes;

    private void OwnSlide()
    {
        _ownFor = Chosen();
        _oneEnd = null;
    }

    // move the ghost hand to one end and mark it, then to the other. the line between is the slide, and it reaches
    // from the first mark to where the hand sits now. both in the items space, as the pose keeps its hand - xlinka
    private void MarkEnd(bool first)
    {
        if (Chosen() is not { } pose || !ReferenceEquals(_ownFor, pose))
            return;
        var at = pose.Position.Value;
        if (first || _oneEnd == null)
        {
            _oneEnd = at;
            Say(GrabPoseLocale.OneEndMarked);
            return;
        }
        var line = at - _oneEnd.Value;
        if (line.LengthSquared < 1e-6f)
            return;
        var along = line.Normalized;
        float from = float3.Dot(_oneEnd.Value - at, along);
        _oneEnd = null;
        SetSlide(along, MathF.Min(from, 0f), MathF.Max(from, 0f));
        Say(GrabPoseLocale.EndsMarked);
    }

    private void Reach(float by)
    {
        if (Chosen() is not { SlidesAlong: true } pose)
            return;
        float mid = (pose.SlideMax.Value + pose.SlideMin.Value) * 0.5f;
        float half = MathF.Max(SlideStep, (pose.SlideMax.Value - pose.SlideMin.Value) * 0.5f + by);
        SetSlide(pose.SlideAxis.Value, mid - half, mid + half);
    }

    private string ReachText()
    {
        if (Chosen() is not { SlidesAlong: true } pose)
            return string.Empty;
        float min = pose.SlideMin.Value * 100f, max = pose.SlideMax.Value * 100f;
        return MathF.Abs(min + max) < 0.05f ? "±" + max.ToString("0.#") + " cm" : GrabPoseLocale.ReachBetween(min.ToString("0.#"), max.ToString("0.#")).Resolve();
    }

    private void TurnBy(float by)
    {
        float now = Chosen() is { TurnsRound: true } pose ? pose.TurnMax.Value : 0f;
        TurnRound(System.Math.Clamp(now + by, 0f, 180f));
    }

    private string TurnText() => Chosen() is { TurnsRound: true } pose ? "±" + pose.TurnMax.Value.ToString("0") + "°" : "0°";

    private void TimeBy(float by)
    {
        if (Chosen() is { } pose)
            CloseIn(System.Math.Clamp(MathF.Round((pose.BlendTime.Value + by) / TimeStep) * TimeStep, 0f, 2f));
    }

    private string TimeText() => Chosen() is { } pose ? pose.BlendTime.Value.ToString("0.00") + " s" : string.Empty;

    private void BuildCopies(ref float y)
    {
        var mirror = Row(GrabPoseLocale.MirrorAcross, ref y);
        mirror.Add(GrabPoseLocale.AcrossLeftRight, () => _mirrorLeftRight = !_mirrorLeftRight, () => _mirrorLeftRight);
        mirror.Add(GrabPoseLocale.AcrossUpDown, () => _mirrorUpDown = !_mirrorUpDown, () => _mirrorUpDown);
        mirror.Add(GrabPoseLocale.AcrossFrontBack, () => _mirrorFrontBack = !_mirrorFrontBack, () => _mirrorFrontBack);
        mirror.Add(GrabPoseLocale.CopyGo, () => CopyMirrored(_mirrorLeftRight, _mirrorUpDown, _mirrorFrontBack),
            can: () => _mirrorLeftRight || _mirrorUpDown || _mirrorFrontBack, weight: 0.7f);
        mirror.Lay();
        var round = Row(GrabPoseLocale.TurnedRound, ref y);
        foreach (var way in new[] { SlideWay.Up, SlideWay.Side, SlideWay.Deep })
            round.Add(NameOfAxis(way), () => _roundWay = way, () => _roundWay == way);
        round.Lay();
        var many = Row(GrabPoseLocale.HowMany, ref y);
        many.Add("−", () => _roundCount = System.Math.Max(1, _roundCount - 1), weight: 0.45f);
        many.Value(() => _roundCount + " × " + (360f / (_roundCount + 1)).ToString("0.#") + "°", 1.3f);
        many.Add("+", () => _roundCount = System.Math.Min(MostCopies, _roundCount + 1), weight: 0.45f);
        many.Add(GrabPoseLocale.CopyGo, () => CopyOffset(float3.Zero, floatQ.AxisAngle(AxisOf(_roundWay), MathF.PI * 2f / (_roundCount + 1)), _roundCount), weight: 0.7f);
        many.Lay();
        Note(GrabPoseLocale.CopiesNote, ref y);
    }

    private void BuildGroups(ref float y)
    {
        var groups = _item!.Groups;
        if (Group == null)
        {
            var make = Row(GrabPoseLocale.Make, ref y);
            make.Add(GrabPoseLocale.TriggerFinger, () => AddGroup(GrabPoseFollow.Trigger));
            make.Add(GrabPoseLocale.AddGroup, () => AddGroup(GrabPoseFollow.Nothing));
            make.Lay();
            if (groups.Count == 0)
                Note(GrabPoseLocale.GroupNote, ref y);
            return;
        }
        var follows = Row(GrabPoseLocale.Follows, ref y);
        follows.Add(GrabPoseLocale.Nothing, () => Follow(GrabPoseFollow.Nothing), () => Group?.Follows.Value == GrabPoseFollow.Nothing);
        follows.Add(GrabPoseLocale.Trigger, () => Follow(GrabPoseFollow.Trigger), () => Group?.Follows.Value == GrabPoseFollow.Trigger);
        follows.Add(GrabPoseLocale.Grip, () => Follow(GrabPoseFollow.Grip), () => Group?.Follows.Value == GrabPoseFollow.Grip);
        follows.Lay();
        Chip(GrabPoseLocale.DeleteGroup.Resolve(), DeleteGroup, Pad + LabelWidth, y, Width - LabelWidth, danger: true);
        y += RowPitch;
    }

    private void BuildSpeed(ref float y)
    {
        var speed = Row(GrabPoseLocale.Closes, ref y);
        speed.Add(GrabPoseLocale.SpeedNow, () => CloseIn(0f), () => Chosen()?.BlendTime.Value == 0f);
        speed.Add(GrabPoseLocale.SpeedQuick, () => CloseIn(GrabPose.DefaultBlendTime), () => Chosen()?.BlendTime.Value == GrabPose.DefaultBlendTime);
        speed.Add(GrabPoseLocale.SpeedSlow, () => CloseIn(SlowBlend), () => Chosen()?.BlendTime.Value == SlowBlend);
        speed.Add("−", () => TimeBy(-TimeStep), can: () => Chosen()?.BlendTime.Value > 0f, weight: 0.45f);
        speed.Value(TimeText, 0.75f);
        speed.Add("+", () => TimeBy(TimeStep), weight: 0.45f);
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
            row.Icon(_playIcon!, Play, () => _playing, () => Listed()?.Count > 1);
        row.Add(GrabPoseLocale.Delete, Group != null && count <= 1 ? DeleteGroup : DeletePose, danger: true);
        row.Lay();
    }

    private bool Armed(string preset) => _asked == preset && Now <= _askedUntil;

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
        _chips.Add((chip, primary, false, null, on, can));
    }

    private SettingsChip Chip(string words, Action press, float x, float y, float width, Func<bool>? on = null, Func<bool>? can = null,
        bool danger = false, ImageProvider? glyph = null)
    {
        var slot = SettingsUI.Child(_rows!, words.Length > 0 ? words : "Icon", new float2(0f, 1f), new float2(0f, 1f), new float2(x, -(y + ChipHeight)), new float2(x + width, -y));
        var chip = SettingsChip.Build(slot, _regular, DashTheme.FontSmall, DashTheme.RadiusControl);
        chip.Text.Content.Value = words;
        Image? icon = null;
        if (glyph != null)
        {
            icon = SettingsUI.Child(slot, "Glyph", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f),
                new float2(-IconSize * 0.5f, -IconSize * 0.5f), new float2(IconSize * 0.5f, IconSize * 0.5f)).AttachComponent<Image>();
            icon.PreserveAspect.Value = true;
            icon.HitTarget.Value = false;
            icon.Texture.Target = glyph;
        }
        chip.Button.Clicked += (_, _) => Press(press);
        _chips.Add((chip, false, danger, icon, on, can));
        return chip;
    }

    private Text ValueText(Func<string> says, float x, float y, float width)
    {
        var text = SettingsUI.Label(_rows!, "Value", _strong, DashTheme.FontSmall, DashTheme.Text, TextHorizontalAlignment.Center,
            new float2(0f, 1f), new float2(0f, 1f), new float2(x, -(y + ChipHeight)), new float2(x + width, -y), shrinkToFit: true);
        text.Content.Value = says();
        _live.Add((text, says));
        return text;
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
        private readonly List<(string Words, Action? Press, Func<bool>? On, Func<bool>? Can, float Weight, float Fixed, Action<bool>? Pointed,
            bool Danger, ImageProvider? Glyph, Func<string>? Says)> _cells = new();

        public RowMaker(GrabPoseEditor editor, float y)
        {
            _editor = editor;
            _y = y;
        }

        public void Add(LocaleText words, Action press, Func<bool>? on = null, Func<bool>? can = null, float weight = 1f, Action<bool>? pointed = null, bool danger = false)
            => Add(words.Resolve(), press, on, can, weight, pointed, danger);

        public void Add(string words, Action press, Func<bool>? on = null, Func<bool>? can = null, float weight = 1f, Action<bool>? pointed = null, bool danger = false)
            => _cells.Add((words, press, on, can, weight, 0f, pointed, danger, null, null));

        // a square chip with a glyph and no words
        public void Icon(ImageProvider glyph, Action press, Func<bool>? on = null, Func<bool>? can = null)
            => _cells.Add((string.Empty, press, on, can, 0f, ChipHeight + 4f, null, false, glyph, null));

        // words that change, between a minus and a plus
        public void Value(Func<string> says, float weight)
            => _cells.Add((string.Empty, null, null, null, weight, 0f, null, false, null, says));

        public void Lay()
        {
            float left = Pad + LabelWidth;
            float width = PanelWidth - ShellPad - Pad - left - Between * (_cells.Count - 1);
            float sum = 0f;
            foreach (var cell in _cells)
            {
                sum += cell.Weight;
                width -= cell.Fixed;
            }
            foreach (var cell in _cells)
            {
                float own = cell.Fixed > 0f ? cell.Fixed : width * cell.Weight / sum;
                if (cell.Says is { } says)
                    _editor.ValueText(says, left, _y, own);
                else
                {
                    var chip = _editor.Chip(cell.Words, cell.Press!, left, _y, own, cell.On, cell.Can, cell.Danger, cell.Glyph);
                    if (cell.Pointed is { } pointed)
                    {
                        chip.Button.HoverEntered += _ => pointed(true);
                        chip.Button.HoverExited += _ => pointed(false);
                    }
                }
                left += own + Between;
            }
        }
    }
}
