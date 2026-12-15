// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading.Tasks;
using Helio.UI;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.UI;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Networking.Session;
using Lumora.Core.Scripting;
using Lumora.Script;
using Lumora.Script.LoomSharp;
using TextDiagnostic = Lumora.Script.LoomSharp.LoomDiagnostic;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components.Scripting;

// sync the shared draft but keep caret, selection and scrolling local
// full-text updates repair missed splices and all edits use normal graph permissions
// draw only the visible line window - xlinka
[ComponentCategory("Hidden")]
public sealed class ScriptTextPanel : Component
{
    public const float Scale = InspectorUI.PanelScale;
    public static readonly float2 PanelSize = new(1000f, 1120f);
    public static readonly float2 SmallestSize = new(560f, 420f);

    private const float StatusHeight = 46f;
    private const float ToolsHeight = 40f;
    private const float FooterHeight = 48f;
    private const float Gap = 8f;
    private const float ProblemRow = 26f;
    private const int MaxProblemRows = 5;
    private const float CodeInset = 10f;
    private const float TopPad = 8f;
    private const float BottomPad = 24f;
    private const float EdgeGrip = 12f;
    private const float CornerGrip = 34f;
    private const int WindowMargin = 24;
    private const double PollSeconds = 0.25;
    private const double CheckDelaySeconds = 0.4;
    private const double NoticeSeconds = 4.0;
    // a splice at most this often while someone types, the whole text once they stop or this long into a burst
    private const double StepSeconds = 0.1;
    private const double SettleSeconds = 0.5;
    private const double FullSeconds = 3.0;
    // someone typing holds the text this long after their last key
    private const double LeaseSeconds = 3.0;
    private const double ReflowSeconds = 0.3;

    private static readonly color Well = new(0.045f, 0.045f, 0.07f, 1f);
    private static readonly color GutterShade = new(0.07f, 0.07f, 0.1f, 1f);
    private static readonly color Selection = new(ScriptEditorStyle.Flow.r, ScriptEditorStyle.Flow.g, ScriptEditorStyle.Flow.b, 0.35f);
    private static readonly color NoCaret = new(0f, 0f, 0f, 0f);
    private static readonly color EdgeLit = new(ScriptEditorStyle.Flow.r, ScriptEditorStyle.Flow.g, ScriptEditorStyle.Flow.b, 0.55f);

    private static readonly LocaleText Title = LocaleText.Keyed("Loom.Text.Title", "Loom text: {0}");
    private static readonly LocaleText WorldName = LocaleText.Keyed("Loom.Text.WorldHome", "the world");
    private static readonly LocaleText InStep = LocaleText.Keyed("Loom.Text.InStep", "In step");
    private static readonly LocaleText Edited = LocaleText.Keyed("Loom.Text.Edited", "Edited");
    private static readonly LocaleText Behind = LocaleText.Keyed("Loom.Text.Behind", "Nodes changed");
    private static readonly LocaleText GoneState = LocaleText.Keyed("Loom.Text.GoneState", "Gone");
    private static readonly LocaleText Locked = LocaleText.Keyed("Loom.Text.Locked", "Not yours");
    private static readonly LocaleText TypingState = LocaleText.Keyed("Loom.Text.TypingState", "Typing");
    private static readonly LocaleText ReadingState = LocaleText.Keyed("Loom.Text.ReadingState", "Read only");
    private static readonly LocaleText Following = LocaleText.Keyed("Loom.Text.Following",
        "{0, plural, one {# node} other {# nodes}}, {1}. Untouched text follows the nodes as they change.");
    private static readonly LocaleText Pending = LocaleText.Keyed("Loom.Text.Pending",
        "Apply adds {0}, changes {1}, moves {2} and removes {3}.");
    private static readonly LocaleText PendingNothing = LocaleText.Keyed("Loom.Text.PendingNothing", "Nothing to apply yet.");
    private static readonly LocaleText Checking = LocaleText.Keyed("Loom.Text.Checking", "Checking...");
    private static readonly LocaleText Reading = LocaleText.Keyed("Loom.Text.Reading", "Reading the nodes...");
    private static readonly LocaleText BehindText = LocaleText.Keyed("Loom.Text.BehindText",
        "The nodes changed while you were typing. Apply puts your text in, Revert takes theirs.");
    private static readonly LocaleText GoneText = LocaleText.Keyed("Loom.Text.GoneText", "These nodes are gone. The text stays so you can copy it.");
    private static readonly LocaleText NoText = LocaleText.Keyed("Loom.Text.NoText", "This graph has no text form: {0}");
    private static readonly LocaleText Applied = LocaleText.Keyed("Loom.Text.Applied",
        "Applied: {0} added, {1} changed, {2} moved, {3} removed.");
    private static readonly LocaleText Unchanged = LocaleText.Keyed("Loom.Text.Unchanged", "Nothing to change, the text already matches the nodes.");
    private static readonly LocaleText NotApplied = LocaleText.Keyed("Loom.Text.NotApplied",
        "{0, plural, one {# problem} other {# problems}}, nothing was changed.");
    private static readonly LocaleText Split = LocaleText.Keyed("Loom.Text.Split",
        "These nodes are no longer all wired together, so they run as separate groups. This panel shows the one you opened.");
    private static readonly LocaleText Failed = LocaleText.Keyed("Loom.Text.Failed", "That did not apply: {0}");
    private static readonly LocaleText Problems = LocaleText.Keyed("Loom.Text.Problems", "{0, plural, one {# problem} other {# problems}}");
    private static readonly LocaleText More = LocaleText.Keyed("Loom.Text.More", "and {0} more");
    private static readonly LocaleText At = LocaleText.Keyed("Loom.Text.At", "{0}:{1}");
    private static readonly LocaleText CaretLine = LocaleText.Keyed("Loom.Text.Caret", "Ln {0}, Col {1} of {2}");
    private static readonly LocaleText LineTotal = LocaleText.Keyed("Loom.Text.Lines", "{0, plural, one {# line} other {# lines}}");
    private static readonly LocaleText ApplyLabel = LocaleText.Keyed("Loom.Text.Apply", "Apply");
    private static readonly LocaleText RevertLabel = LocaleText.Keyed("Loom.Text.Revert", "Revert");
    private static readonly LocaleText CloseLabel = LocaleText.Keyed("Loom.Text.Close", "Close");
    private static readonly LocaleText TypingBy = LocaleText.Keyed("Loom.Text.TypingBy",
        "{0} is typing here. You can type once they stop for a moment.");
    private static readonly LocaleText LeftBy = LocaleText.Keyed("Loom.Text.LeftBy",
        "{0} changed this text and has not applied it. Apply puts it in, Revert takes the nodes'.");
    private static readonly LocaleText ReadOnlyText = LocaleText.Keyed("Loom.Text.ReadOnly",
        "You can read and copy this text, but changing these nodes is not allowed for you here.");
    private static readonly LocaleText Folded = LocaleText.Keyed("Loom.Text.Folded",
        "#layout and #order, {0, plural, one {# line} other {# lines}} folded away. They stay in the text for copy and apply.");
    private static readonly LocaleText ShowTables = LocaleText.Keyed("Loom.Text.ShowTables", "Show tables");
    private static readonly LocaleText HideTables = LocaleText.Keyed("Loom.Text.HideTables", "Hide tables");
    private static readonly LocaleText Smaller = LocaleText.Keyed("Loom.Text.Smaller", "A-");
    private static readonly LocaleText Larger = LocaleText.Keyed("Loom.Text.Larger", "A+");
    private static readonly LocaleText TextSize = LocaleText.Keyed("Loom.Text.TextSize", "Text {0}");
    private static readonly LocaleText ResizeTip = LocaleText.Keyed("Loom.Text.ResizeTip", "Drag to resize");
    private static readonly LocaleText OpenedBy = LocaleText.Keyed("Loom.Text.OpenedBy", "Opened by {0}");

    public readonly SyncRef<User> Opener = new();
    public readonly SyncRef<ScriptGraphNode> Anchor = new();
    // the draft everyone sees while someone has typed into it, the whole text at DraftRevision plus the newest splice
    public readonly Sync<bool> Drafting = new();
    public readonly Sync<string> Draft = new();
    public readonly Sync<int> DraftRevision = new();
    public readonly Sync<string> DraftStep = new();
    public readonly SyncRef<User> Typist = new();

    private readonly record struct Problem(int Line, int Column, string Message, bool Error);

    private readonly record struct Printed(string Text, Dictionary<string, int> Lines, int Width);

    private readonly record struct Checked(string Text, ScriptGraphTextCounts? Counts, List<Problem> Problems);

    private ScriptNodeGroup? _group;
    private readonly List<ScriptGraphNode> _known = new();
    private ScriptGraphTextSnapshot? _snapshot;
    private Dictionary<string, int> _lines = new(StringComparer.Ordinal);
    private string _base = string.Empty;
    private string? _latest;
    private bool _gone;
    private string? _noForm;
    private int _revision;
    private int _printingRevision;
    private Task<Printed>? _printing;
    // the print in flight replaces the text whatever was typed, a Revert or an apply asked for it
    private bool _forced;
    private ScriptGraphTextSnapshot? _printingSnapshot;
    private double _polledAt = double.NegativeInfinity;
    private int _boardChecks = -1;
    private int _printedWidth;
    private int _wantedWidth = 100;
    private double _widthAt = double.NegativeInfinity;

    private Task<Checked>? _checking;
    private string? _checkedText;
    private ScriptGraphTextCounts? _checkedCounts;
    private string? _typedText;
    private double _typedAt;

    // the shared draft as this machine has it
    private string? _draft;
    private int _draftRev;
    private bool _draftGap;
    private int _seenFullRev = -1;
    private double _remoteAt = double.NegativeInfinity;
    private readonly Queue<string> _steps = new();
    // what the field held when this panel last looked, a difference is a key pressed here
    private string? _expected;
    private string _published = string.Empty;
    private int _publishedRev;
    private double _stepAt = double.NegativeInfinity;
    private double _fullAt = double.NegativeInfinity;
    private double _keyAt = double.NegativeInfinity;

    private readonly List<Problem> _problems = new();
    // the groups own check is shown while the text is untouched, a check of the typed text once it isnt
    private bool _problemsFromBoard;
    private string? _notice;
    private color _noticeTint;
    private double _noticeUntil;
    private User? _askPerson;

    private PanelShell? _shell;
    private Slot? _view;
    private FontProvider? _mono, _regular, _strong;
    private TextInput? _input;
    private Text? _code, _gutter, _message, _pill, _caretInfo, _fold, _sizeLabel, _tablesLabel, _openerLabel;
    private RoundedPanel? _pillPlate;
    private ScrollRect? _scroll;
    private RectTransform? _viewport, _content, _codeRect, _gutterRect, _gutterBack, _wellRect, _problemsRect, _foldRect;
    private DashScrollbar? _bar;
    private Slot? _problemsSlot, _askSlot, _closeSlot, _foldSlot;
    private Text? _askText;
    private readonly List<(Slot Row, Text Text)> _rows = new();
    private readonly List<Problem> _rowProblems = new();

    // the text as lines, rebuilt when it changes
    private string? _indexed;
    private readonly List<int> _lineStarts = new();
    private int _widest;
    private int _windowStart = -1, _windowEnd = -1, _windowFrom, _windowTo;
    private float _fontSize = ScriptTextPanelPrefs.DefaultFont;
    private float _gutterWidth = 64f;
    private float _lineAdvance = ScriptTextPanelPrefs.DefaultFont * 1.25f;
    private float _charAdvance = ScriptTextPanelPrefs.DefaultFont * 0.6f;
    private int _lastCaret = -1, _lastAnchor = -1;
    private bool _lastFocused;
    private bool _skipFollow;
    private int _pressIndex;
    // first line of the #layout and #order tables and where it starts, past the end when there are none
    private int _tableLine;
    private int _tableStart;
    private bool _showTables;
    private HashSet<string> _refs = new(StringComparer.Ordinal);
    private readonly List<LoomTintSpan> _spans = new();
    private int _windowProblems;

    // resizing by an edge or corner: which way each axis grows, and where it started
    private float2 _resizeSides;
    private float2 _resizeSize;
    private float3 _resizePoint, _resizePosition, _resizeScale;
    private floatQ _resizeRotation;
    private readonly PanelResizeFrame _outline = new();

    public ScriptNodeGroup? Group => _group;

    public string CurrentText => _input?.Text.Value ?? string.Empty;

    // the text last taken from the nodes
    public string BaseText => _base;

    public bool IsEdited => !string.Equals(CurrentText, _base, StringComparison.Ordinal);

    // edits pending and the nodes moved on since they were taken
    public bool IsBehind => _latest != null && IsEdited;

    public bool IsGone => _gone;

    public string? Notice => _notice;

    public string StateLabel => _pill?.Content.Value ?? string.Empty;

    public string StatusText => _message?.Content.Value ?? string.Empty;

    public int ProblemCount => _problems.Count;

    public IEnumerable<string> ProblemLines
    {
        get
        {
            foreach (var problem in _problems)
                yield return problem.Line > 0 ? $"{problem.Line}:{problem.Column} {problem.Message}" : problem.Message;
        }
    }

    public User? AskPerson => _askPerson;

    public ScriptGraphTextResult? LastResult { get; private set; }

    public bool Printing => _printing != null;

    // lines drawn right now, first and last plus one
    public (int From, int To) DrawnLines => (_windowStart, _windowEnd);

    public bool IsBuilt => _input != null;

    public bool IsMine => World?.LocalUser is { } local && (ReferenceEquals(Opener.Target, local) || Slot.IsLocalElement);

    public bool IsShared => !Slot.IsLocalElement;

    // this machine is the one typing into the shared draft
    public bool IsTyping => Drafting.Value && World?.LocalUser is { } local && ReferenceEquals(Typist.Target, local);

    public bool MayType => _input != null && !_input.ReadOnly.Value;

    public float FontSize => _fontSize;

    // characters across the code well at this text size, what a print breaks its long statements to
    public int PrintWidth => _printedWidth;

    public bool TablesShown => _showTables;

    public int CodeLines => _tableLine;

    public string DrawnCode => _code?.Content.Value ?? string.Empty;

    public string FoldText => _foldSlot is { IsDestroyed: false, ActiveSelf.Value: true } ? _fold?.Content.Value ?? string.Empty : string.Empty;

    public float2 Size => _shell?.Size.Value ?? PanelSize;

    public static ScriptTextPanel? Open(ScriptGraphNode? node)
    {
        var world = node?.World;
        if (node == null || node.IsDestroyed || world?.RootSlot == null || node.Group is not { } group)
            return null;
        // one panel per person per group, everyone sees all of them
        if (Find(group, mineOnly: true) is { } open)
        {
            if (open.Slot.ActiveUserRoot == null || open.Slot.IsUnderLocalUser)
            {
                if (InspectorSpawnPose.TryInFront(world, InspectorSpawnPose.PanelDistance, out var position, out var rotation, open.Slot))
                {
                    open.Slot.GlobalPosition = position;
                    open.Slot.GlobalRotation = rotation;
                }
            }
            return open;
        }
        Slot slot;
        try
        {
            slot = world.AddSpawnSlot(world.RootSlot, "Loom Text");
        }
        catch (UnauthorizedAccessException)
        {
            // a world that wont take a spawn still lets a person read the text on their own machine
            slot = world.RootSlot.AddLocalSlot("Loom Text");
        }
        slot.Persistent.Value = false;
        InspectorSpawnPose.PlaceInFront(slot, world, Scale);
        var panel = slot.AttachComponent<ScriptTextPanel>();
        panel.Begin(node, group);
        return panel;
    }

    public static ScriptTextPanel? Find(ScriptNodeGroup? group) => Find(group, mineOnly: false);

    // this person's own panel on the group first, else anyone's
    public static ScriptTextPanel? Find(ScriptNodeGroup? group, bool mineOnly)
    {
        if (group?.World?.RootSlot is not { } root)
            return null;
        ScriptTextPanel? theirs = null;
        foreach (var list in new[] { root.LocalChildren, root.Children })
        {
            foreach (var child in list)
            {
                if (child.GetComponent<ScriptTextPanel>() is not { IsDestroyed: false } open || !open.Shows(group))
                    continue;
                if (open.IsMine)
                    return open;
                theirs ??= open;
            }
        }
        return mineOnly ? null : theirs;
    }

    private bool Shows(ScriptNodeGroup group)
    {
        if (ReferenceEquals(FindGroup(), group))
            return true;
        return _group == null && Anchor.Target is { IsDestroyed: false } anchor && ReferenceEquals(anchor.Group, group);
    }

    public override void OnAwake()
    {
        base.OnAwake();
        Drafting.MarkUiState();
        Draft.MarkUiState();
        DraftRevision.MarkUiState();
        DraftStep.MarkUiState();
        Typist.MarkUiState();
        Anchor.MarkUiState();
        DraftStep.OnChanged += step =>
        {
            if (!string.IsNullOrEmpty(step))
                _steps.Enqueue(step);
        };
    }

    // the maker's half: who opened it, what it shows, and the shell everyone shares. the inside is built on every
    // machine by EnsureView
    private void Begin(ScriptGraphNode node, ScriptNodeGroup group)
    {
        Opener.Target = World!.LocalUser!;
        Anchor.Target = node;
        _group = group;
        var theme = Slot.GetOrAttachComponent<UITheme>();
        var shell = Slot.GetOrAttachComponent<PanelShell>();
        shell.Size.Value = ScriptTextPanelPrefs.Size;
        shell.Scalable.Value = true;
        theme.ApplyTo(shell);
        shell.HeaderColor.Value = ScriptEditorStyle.HeaderTint("Flow");
        shell.BorderColor.Value = ScriptEditorStyle.CardOutline;
        // the shared parts go out before any peer builds its own inside
        _ = shell.ContentSlot;
        _shell = shell;
        EnsureView();
    }

    public override void OnStart()
    {
        base.OnStart();
        EnsureView();
    }

    // BUILD

    private void EnsureView()
    {
        if (_view is { IsDestroyed: false })
            return;
        _shell ??= Slot.GetComponent<PanelShell>();
        if (_shell?.ContentSlot is not { } content)
            return;
        _fontSize = ScriptTextPanelPrefs.Font;
        _lineAdvance = _fontSize * 1.25f;
        _charAdvance = _fontSize * 0.6f;
        _view = content.AddLocalSlot("Text View");
        InspectorUI.FillParent(_view.AttachComponent<RectTransform>());
        var fonts = _view.AddSlot("Fonts");
        _mono = Font(fonts, DashTheme.FontMono);
        _regular = Font(fonts, DashTheme.FontRegular);
        _strong = Font(fonts, DashTheme.FontSemibold);

        BuildStatus(_view);
        BuildTools(_view);
        BuildWell(_view);
        BuildProblems(_view);
        BuildFooter(_view);
        BuildEdges();
        Layout();
        ApplyFont();

        if (_group == null && Anchor.Target is { IsDestroyed: false } anchor && anchor.Group is { } group)
        {
            _group = group;
            _known.AddRange(group.Members);
        }
        if (Drafting.Value)
        {
            _draft = Draft.Value ?? string.Empty;
            _draftRev = DraftRevision.Value;
            _seenFullRev = DraftRevision.Value;
        }
        Reload();
        SetTitle();
    }

    private static FontProvider Font(Slot slot, Uri url)
    {
        var font = slot.AttachComponent<FontProvider>();
        font.URL.Value = url;
        font.FallbackURLs.Add(DashTheme.FontRegular);
        return font;
    }

    private void BuildStatus(Slot root)
    {
        var bar = SettingsUI.Child(root, "Status", new float2(0f, 1f), new float2(1f, 1f), new float2(0f, -StatusHeight), float2.Zero);
        SettingsUI.Panel(bar, DashTheme.Field, DashTheme.Outline, DashTheme.RadiusControl);
        var pill = SettingsUI.Child(bar, "State", float2.Zero, new float2(0f, 1f), new float2(7f, 8f), new float2(7f + 150f, -8f));
        _pillPlate = SettingsUI.Panel(pill, DashTheme.Positive, color.Transparent, DashTheme.RadiusChip);
        _pill = SettingsUI.FillLabel(pill, "Label", _strong, DashTheme.FontSmall, DashTheme.OnAccent, TextHorizontalAlignment.Center, shrinkToFit: true);
        _message = SettingsUI.Label(bar, "Message", _regular, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, new float2(7f + 150f + 12f, 2f), new float2(-10f, -2f));
        _message.WordWrap.Value = true;
        _message.Ellipsis.Value = true;
    }

    // text size and the tables, right under the status
    private void BuildTools(Slot root)
    {
        var tools = SettingsUI.Child(root, "Tools", new float2(0f, 1f), new float2(1f, 1f),
            new float2(0f, -(StatusHeight + Gap + ToolsHeight)), new float2(0f, -(StatusHeight + Gap)));
        float left = 0f;
        Tool(tools, "Smaller", Smaller, ref left, 64f, () => SetFontSize(_fontSize - 1f));
        var size = SettingsUI.Child(tools, "Size", float2.Zero, new float2(0f, 1f), new float2(left, 0f), new float2(left + 96f, 0f));
        _sizeLabel = SettingsUI.FillLabel(size, "Text", _mono, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Center);
        left += 96f + Gap;
        Tool(tools, "Larger", Larger, ref left, 64f, () => SetFontSize(_fontSize + 1f));
        left += Gap * 2f;
        var tables = Tool(tools, "Tables", ShowTables, ref left, 190f, () => SetTablesShown(!_showTables));
        _tablesLabel = tables.GetComponentInChildren<Text>();
        var opener = SettingsUI.Child(tools, "Opener", float2.Zero, float2.One, new float2(left + Gap, 0f), new float2(-8f, 0f));
        _openerLabel = SettingsUI.FillLabel(opener, "Text", _regular, DashTheme.FontSmall, DashTheme.TextMuted, TextHorizontalAlignment.Right);
        _openerLabel.Ellipsis.Value = true;
    }

    private Slot Tool(Slot root, string name, LocaleText label, ref float left, float width, Action pressed)
    {
        var slot = SettingsUI.Child(root, name, float2.Zero, new float2(0f, 1f), new float2(left, 2f), new float2(left + width, -2f));
        left += width + Gap;
        var plate = SettingsUI.Panel(slot, DashTheme.Surface, DashTheme.Outline, DashTheme.RadiusControl);
        var button = slot.AttachComponent<Button>();
        button.Clicked += (_, context) =>
        {
            if (Mine(context))
                pressed();
        };
        var driver = button.AddStateTint(plate.Color, DashTheme.Surface, TintBlend.Replace);
        driver.HoverColor.Value = DashTheme.SurfaceHover;
        driver.PushedColor.Value = DashTheme.SurfacePressed;
        var text = SettingsUI.FillLabel(slot, "Label", _strong, DashTheme.FontSmall, DashTheme.Text, TextHorizontalAlignment.Center, shrinkToFit: true);
        LocaleTextRegistry.Bind(text, in label);
        return slot;
    }

    private void BuildWell(Slot root)
    {
        var well = SettingsUI.Child(root, "Well", float2.Zero, float2.One, new float2(0f, FooterHeight + Gap),
            new float2(0f, -(StatusHeight + Gap + ToolsHeight + Gap)));
        _wellRect = well.GetComponent<RectTransform>();
        SettingsUI.Panel(well, Well, ScriptEditorStyle.CardOutline, DashTheme.RadiusCard);

        var viewportSlot = SettingsUI.Child(well, "Viewport", float2.Zero, float2.One, new float2(4f, 4f), new float2(-(DashScrollbar.Width + 10f), -4f));
        _viewport = viewportSlot.GetComponent<RectTransform>();
        viewportSlot.AttachComponent<Helio.UI.Mask>();
        _scroll = viewportSlot.AttachComponent<ScrollRect>();
        _scroll.ScrollSensitivity.Value = new float2(1f, 1f);
        _scroll.ScrollChanged += (_, _) => _bar?.Refresh();
        viewportSlot.AttachComponent<Image>().Tint.Value = new color(0f, 0f, 0f, 0f);

        var contentSlot = viewportSlot.AddSlot("Content");
        _content = contentSlot.AttachComponent<RectTransform>();
        _content.AnchorMin.Value = new float2(0f, 1f);
        _content.AnchorMax.Value = new float2(1f, 1f);
        _content.OffsetMin.Value = new float2(0f, -200f);
        _content.OffsetMax.Value = float2.Zero;
        contentSlot.AttachComponent<DrawBatchRoot>().ScrollContent = true;
        _scroll.Content.Target = _content;

        var gutterBack = SettingsUI.Child(contentSlot, "Gutter", float2.Zero, new float2(0f, 1f), float2.Zero, new float2(_gutterWidth, 0f));
        _gutterBack = gutterBack.GetComponent<RectTransform>();
        gutterBack.AttachComponent<Image>().Tint.Value = GutterShade;

        var lines = SettingsUI.Child(contentSlot, "Lines", new float2(0f, 1f), new float2(0f, 1f), new float2(0f, -TopPad), new float2(_gutterWidth - 10f, -TopPad));
        _gutterRect = lines.GetComponent<RectTransform>();
        _gutter = CodeText(lines, DashTheme.TextMuted, TextHorizontalAlignment.Right);

        var code = SettingsUI.Child(contentSlot, "Code", new float2(0f, 1f), new float2(1f, 1f),
            new float2(_gutterWidth + CodeInset, -TopPad), new float2(-CodeInset, -TopPad));
        _codeRect = code.GetComponent<RectTransform>();
        _code = CodeText(code, ScriptTextTints.Plain, TextHorizontalAlignment.Left);
        // colour by tags round literal runs, the drawn text is the source char for char so the caret indices hold
        _code.RichText.Value = true;
        _code.CaretColor.Value = ScriptEditorStyle.Flow;
        _code.SelectionColor.Value = Selection;

        _foldSlot = SettingsUI.Child(contentSlot, "Fold", new float2(0f, 1f), new float2(1f, 1f), float2.Zero, float2.Zero);
        _foldRect = _foldSlot.GetComponent<RectTransform>();
        var foldPlate = _foldSlot.AttachComponent<Image>();
        foldPlate.Tint.Value = new color(ScriptTextTints.Table.r, ScriptTextTints.Table.g, ScriptTextTints.Table.b, 0.12f);
        foldPlate.CornerRadius.Value = 6f;
        _fold = SettingsUI.FillLabel(_foldSlot, "Text", _regular, DashTheme.FontSmall, ScriptTextTints.Table, TextHorizontalAlignment.Left);
        _fold.HitTarget.Value = false;
        _foldSlot.ActiveSelf.Value = false;

        // last child so a press anywhere in the content lands on the field
        var editor = SettingsUI.Fill(contentSlot, "Editor");
        editor.AttachComponent<Image>().Tint.Value = new color(0f, 0f, 0f, 0f);
        _input = editor.AttachComponent<TextInput>();
        _input.Multiline.Value = true;
        _input.Pressed += OnPressed;
        _input.Dragged += OnDragged;

        _bar = DashScrollbar.OnRightEdge(well, 4f, 4f, 4f);
        _bar.Bind(_scroll, _viewport, _content);
    }

    private Text CodeText(Slot slot, in color tint, TextHorizontalAlignment align)
    {
        var text = slot.AttachComponent<Text>();
        text.Font.Target = _mono!;
        text.Size.Value = _fontSize;
        text.Color.Value = tint;
        text.HorizontalAlignment.Value = align;
        text.VerticalAlignment.Value = TextVerticalAlignment.Top;
        text.WordWrap.Value = false;
        text.RichText.Value = false;
        text.LineSpacing.Value = 1f;
        text.HitTarget.Value = false;
        return text;
    }

    private void BuildProblems(Slot root)
    {
        _problemsSlot = SettingsUI.Child(root, "Problems", float2.Zero, new float2(1f, 0f),
            new float2(0f, FooterHeight + Gap), new float2(0f, FooterHeight + Gap + ProblemRow));
        _problemsRect = _problemsSlot.GetComponent<RectTransform>();
        SettingsUI.Panel(_problemsSlot, DashTheme.Field, DashTheme.Outline, DashTheme.RadiusControl);
        for (int i = 0; i < MaxProblemRows; i++)
        {
            int index = i;
            var row = SettingsUI.Child(_problemsSlot, "Row " + i, new float2(0f, 1f), new float2(1f, 1f),
                new float2(8f, -(6f + (i + 1) * ProblemRow)), new float2(-8f, -(6f + i * ProblemRow)));
            var button = row.AttachComponent<Button>();
            var plate = row.AttachComponent<Image>();
            plate.Tint.Value = new color(0f, 0f, 0f, 0f);
            var driver = button.AddStateTint(plate.Tint, new color(0f, 0f, 0f, 0f), TintBlend.Replace);
            driver.HoverColor.Value = DashTheme.SurfaceHover;
            driver.PushedColor.Value = DashTheme.SurfacePressed;
            button.Clicked += (_, context) =>
            {
                if (Mine(context))
                    JumpTo(index);
            };
            var text = SettingsUI.FillLabel(row, "Text", _mono, DashTheme.FontSmall, DashTheme.Negative, TextHorizontalAlignment.Left);
            _rows.Add((row, text));
        }
        _problemsSlot.ActiveSelf.Value = false;
    }

    private void BuildFooter(Slot root)
    {
        var footer = SettingsUI.Child(root, "Footer", float2.Zero, new float2(1f, 0f), float2.Zero, new float2(0f, FooterHeight));
        var caret = SettingsUI.Child(footer, "Caret", float2.Zero, new float2(0f, 1f), new float2(6f, 0f), new float2(300f, 0f));
        _caretInfo = SettingsUI.FillLabel(caret, "Text", _mono, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left);

        float right = 0f;
        _closeSlot = Footer(footer, "Close", CloseLabel, ref right, 120f, primary: false, Close);
        Footer(footer, "Revert", RevertLabel, ref right, 130f, primary: false, Revert);
        Footer(footer, "Apply", ApplyLabel, ref right, 160f, primary: true, () => Apply());
        _askSlot = Footer(footer, "Ask", EditConsentLocale.UsersAsk, ref right, 220f, primary: false, Ask);
        _askText = _askSlot.GetComponentInChildren<Text>();
        _askSlot.ActiveSelf.Value = false;
    }

    private Slot Footer(Slot root, string name, LocaleText label, ref float right, float width, bool primary, Action pressed)
    {
        var slot = SettingsUI.Child(root, name, new float2(1f, 0f), new float2(1f, 1f), new float2(-(right + width), 0f), new float2(-right, 0f));
        right += width + Gap;
        var fill = primary ? ScriptEditorStyle.Flow : DashTheme.Surface;
        var plate = SettingsUI.Panel(slot, fill, DashTheme.Outline, DashTheme.RadiusControl);
        var button = slot.AttachComponent<Button>();
        button.Clicked += (_, context) =>
        {
            if (Mine(context))
                pressed();
        };
        var driver = button.AddStateTint(plate.Color, fill, TintBlend.Replace);
        driver.HoverColor.Value = primary ? color.Lerp(fill, color.White, 0.18f) : DashTheme.SurfaceHover;
        driver.PushedColor.Value = primary ? color.Lerp(fill, color.Black, 0.2f) : DashTheme.SurfacePressed;
        var text = SettingsUI.FillLabel(slot, "Label", _strong, DashTheme.FontBody, primary ? DashTheme.OnAccent : DashTheme.Text,
            TextHorizontalAlignment.Center, shrinkToFit: true);
        LocaleTextRegistry.Bind(text, in label);
        return slot;
    }

    // grips round the frame, this machine's own, each grows the panel its way with the opposite side held still
    private void BuildEdges()
    {
        var canvas = _shell?.Slot.FindChild("PanelCanvas", recursive: false);
        if (canvas == null)
            return;
        var holder = canvas.AddLocalSlot("Text Edges");
        var rect = holder.AttachComponent<RectTransform>();
        rect.AnchorMin.Value = float2.Zero;
        rect.AnchorMax.Value = float2.One;
        holder.AttachComponent<DrawBatchRoot>();
        Edge(holder, "Left", new float2(0f, 0f), new float2(0f, 1f), new float2(0f, CornerGrip), new float2(EdgeGrip, -CornerGrip), new float2(-1f, 0f));
        Edge(holder, "Right", new float2(1f, 0f), new float2(1f, 1f), new float2(-EdgeGrip, CornerGrip), new float2(0f, -CornerGrip), new float2(1f, 0f));
        Edge(holder, "Top", new float2(0f, 1f), new float2(1f, 1f), new float2(CornerGrip, -EdgeGrip * 0.6f), new float2(-CornerGrip, 0f), new float2(0f, 1f));
        Edge(holder, "Bottom", new float2(0f, 0f), new float2(1f, 0f), new float2(CornerGrip, 0f), new float2(-CornerGrip, EdgeGrip), new float2(0f, -1f));
        Edge(holder, "TopLeft", new float2(0f, 1f), new float2(0f, 1f), new float2(0f, -CornerGrip * 0.5f), new float2(CornerGrip, 0f), new float2(-1f, 1f));
        Edge(holder, "TopRight", new float2(1f, 1f), new float2(1f, 1f), new float2(-CornerGrip, -CornerGrip * 0.5f), new float2(0f, 0f), new float2(1f, 1f));
        Edge(holder, "BottomLeft", float2.Zero, float2.Zero, float2.Zero, new float2(CornerGrip, CornerGrip), new float2(-1f, -1f));
        Edge(holder, "BottomRight", new float2(1f, 0f), new float2(1f, 0f), new float2(-CornerGrip, 0f), new float2(0f, CornerGrip), new float2(1f, -1f));
    }

    private void Edge(Slot holder, string name, in float2 anchorMin, in float2 anchorMax, in float2 offsetMin, in float2 offsetMax, float2 sides)
    {
        var slot = SettingsUI.Child(holder, name, anchorMin, anchorMax, offsetMin, offsetMax);
        var paint = slot.AttachComponent<Image>();
        paint.Tint.Value = color.Transparent;
        paint.CornerRadius.Value = EdgeGrip * 0.5f;
        var element = slot.AttachComponent<PointerElement>();
        element.Tip.Value = ResizeTip.Resolve();
        element.HoverEntered += _ => paint.Tint.Value = EdgeLit;
        element.HoverExited += _ => paint.Tint.Value = color.Transparent;
        element.Pressed += context => StartResize(sides, context);
        element.Dragged += context => DragResize(context, final: false);
        element.Released += context =>
        {
            paint.Tint.Value = color.Transparent;
            DragResize(context, final: true);
        };
    }

    private bool Mine(UIInteractionContext context) => context.Actor == null || ReferenceEquals(context.Actor, World?.LocalUser);

    // the well shrinks to make room for the problems under it
    private void Layout()
    {
        int rows = System.Math.Min(_problems.Count, MaxProblemRows);
        float drawer = rows > 0 ? rows * ProblemRow + 12f : 0f;
        float bottom = FooterHeight + Gap + (rows > 0 ? drawer + Gap : 0f);
        if (_wellRect != null)
            SettingsUI.SetOffsets(_wellRect, new float2(0f, bottom), new float2(0f, -(StatusHeight + Gap + ToolsHeight + Gap)));
        if (_problemsRect != null)
            SettingsUI.SetOffsets(_problemsRect, new float2(0f, FooterHeight + Gap), new float2(0f, FooterHeight + Gap + drawer));
        SetActive(_problemsSlot, rows > 0);
        _rowProblems.Clear();
        for (int i = 0; i < _rows.Count; i++)
        {
            var (row, text) = _rows[i];
            bool shown = i < rows;
            SetActive(row, shown);
            if (!shown)
                continue;
            var problem = _problems[i];
            _rowProblems.Add(problem);
            string where = problem.Line > 0 ? At.WithArgs(problem.Line, problem.Column).Resolve() + "  " : string.Empty;
            string line = i == MaxProblemRows - 1 && _problems.Count > MaxProblemRows
                ? where + problem.Message + "  (" + More.WithArgs(_problems.Count - MaxProblemRows).Resolve() + ")"
                : where + problem.Message;
            SetText(text, line);
            var tint = problem.Error ? DashTheme.Negative : DashTheme.Warning;
            if (!text.Color.Value.Equals(tint))
                text.Color.Value = tint;
        }
        // underlines follow the problems
        _windowStart = -1;
    }

    // the shared title is the maker's to write, everyone else reads it
    private void SetTitle()
    {
        if (_shell == null || !_shell.Title.IsWriteAllowedQuietly() || !(IsMintedHere || Slot.IsLocalElement))
            return;
        string home = _group?.Slot is { IsDestroyed: false, IsRootSlot: false } slot && _snapshot?.Frame != null
            ? slot.Name.Value ?? string.Empty
            : WorldName.Resolve();
        _shell.SetTitle(Title.WithArgs(home));
    }

    // TEXT SIZE, TABLES, SIZE

    public void SetFontSize(float size)
    {
        size = System.Math.Clamp(MathF.Round(size), ScriptTextPanelPrefs.SmallestFont, ScriptTextPanelPrefs.LargestFont);
        if (size == _fontSize)
            return;
        _fontSize = size;
        ScriptTextPanelPrefs.Font = size;
        ApplyFont();
    }

    private void ApplyFont()
    {
        foreach (var text in new[] { _code, _gutter })
        {
            if (text != null && !text.IsDestroyed && text.Size.Value != _fontSize)
                text.Size.Value = _fontSize;
        }
        _lineAdvance = _fontSize * 1.25f;
        _charAdvance = _fontSize * 0.6f;
        _windowStart = -1;
        SetText(_sizeLabel, TextSize.WithArgs(_fontSize.ToString("0", CultureInfo.InvariantCulture)).Resolve());
        _widthAt = double.NegativeInfinity;
    }

    public void SetTablesShown(bool shown)
    {
        _showTables = shown;
        _windowStart = -1;
        if (_tablesLabel != null)
            LocaleTextRegistry.Bind(_tablesLabel, shown ? HideTables : ShowTables);
    }

    // the panel's own size, kept for next time on this person's account
    public void SetSize(float2 size)
    {
        if (_shell == null)
            return;
        size = new float2(MathF.Max(SmallestSize.x, size.x), MathF.Max(SmallestSize.y, size.y));
        if (_shell.Size.IsWriteAllowedQuietly() && _shell.Size.Value != size)
            _shell.Size.Value = size;
        ScriptTextPanelPrefs.Size = size;
    }

    private void StartResize(float2 sides, UIInteractionContext context)
    {
        if (_shell == null)
            return;
        _resizeSides = sides;
        _resizeSize = _shell.Size.Value;
        _resizePoint = context.WorldPoint;
        _resizePosition = Slot.GlobalPosition;
        _resizeRotation = Slot.GlobalRotation;
        _resizeScale = Slot.GlobalScale;
        _outline.Clear();
    }

    private void DragResize(UIInteractionContext context, bool final)
    {
        if (_shell == null || _resizeSides == float2.Zero)
            return;
        var delta = _resizeRotation.Inverse * (context.WorldPoint - _resizePoint);
        float sx = MathF.Abs(_resizeScale.x) > 1e-6f ? _resizeScale.x : 1f;
        float sy = MathF.Abs(_resizeScale.y) > 1e-6f ? _resizeScale.y : 1f;
        var wanted = new float2(_resizeSize.x + _resizeSides.x * delta.x / sx, _resizeSize.y + _resizeSides.y * delta.y / sy);
        if (!float.IsFinite(wanted.x) || !float.IsFinite(wanted.y))
        {
            if (final)
            {
                _resizeSides = float2.Zero;
                _outline.Clear();
            }
            return;
        }
        wanted = new float2(MathF.Max(SmallestSize.x, wanted.x), MathF.Max(SmallestSize.y, wanted.y));
        if (!final)
        {
            _outline.Show(Slot, _resizeSize, wanted, _resizeSides);
            return;
        }
        _outline.Clear();
        ApplyResize(wanted);
        ScriptTextPanelPrefs.Size = _shell.Size.Value;
        _resizeSides = float2.Zero;
    }

    public override void OnDisabled()
    {
        _resizeSides = float2.Zero;
        _outline.Clear();
        base.OnDisabled();
    }

    private void ApplyResize(float2 wanted)
    {
        if (_shell == null)
            return;
        if (wanted == _shell.Size.Value || _shell.Size.Value != _resizeSize
            || !_shell.Size.IsWriteAllowedQuietly() || !Slot.LocalPosition.IsWriteAllowedQuietly())
            return;
        _shell.Size.Value = wanted;
        if (_shell.Size.Value != wanted) return;
        var change = wanted - _resizeSize;
        var shift = new float3(change.x * 0.5f * _resizeSides.x * _resizeScale.x, change.y * 0.5f * _resizeSides.y * _resizeScale.y, 0f);
        Slot.GlobalPosition = _resizePosition + _resizeRotation * shift;
    }

    // NODES TO TEXT

    // a group that merged or split is followed through whichever node of it is still about
    private ScriptNodeGroup? FindGroup()
    {
        if (_group is { IsDestroyed: false } live)
            return live;
        if (_group?.Current is { IsDestroyed: false } current)
            return current;
        if (Anchor.Target is { IsDestroyed: false } anchor && anchor.Group is { IsDestroyed: false } anchored)
            return anchored;
        foreach (var node in _known)
        {
            if (node is { IsDestroyed: false } && node.Group is { IsDestroyed: false } group)
                return group;
        }
        return null;
    }

    private static int Revision(ScriptNodeGroup group)
    {
        var hash = new HashCode();
        hash.Add(group.Serial);
        hash.Add(group.Members.Count);
        foreach (var node in group.Members)
        {
            hash.Add(node.ReferenceID.RawValue);
            hash.Add(node.ContentHash());
            if (node.Slot is not { IsDestroyed: false } slot)
                continue;
            hash.Add(slot.GlobalPosition);
            hash.Add(slot.GlobalRotation);
        }
        return hash.ToHashCode();
    }

    // the text taken fresh from the nodes, edits and all thrown away. printed on a worker, a few thousand nodes take
    // a good tenth of a second and that was a hitch on every open and apply. the field takes no typing till it lands
    // so nothing typed in the gap gets thrown away -xlinka
    public void Reload()
    {
        var group = FindGroup();
        if (group == null)
        {
            MarkGone();
            return;
        }
        _group = group;
        _gone = false;
        _known.Clear();
        _known.AddRange(group.Members);
        var snapshot = ScriptGraphText.Snapshot(group);
        if (snapshot == null)
        {
            MarkGone();
            return;
        }
        _forced = true;
        if (_input != null && !_input.ReadOnly.Value)
            _input.ReadOnly.Value = true;
        StartPrint(snapshot, Revision(group));
        SetTitle();
    }

    private void StartPrint(ScriptGraphTextSnapshot snapshot, int revision)
    {
        _printingRevision = revision;
        _printingSnapshot = snapshot;
        int width = _wantedWidth;
        _printing = Task.Run(() => PrintOf(snapshot, width));
    }

    private static Printed PrintOf(ScriptGraphTextSnapshot snapshot, int width)
    {
        var text = ScriptGraphText.Print(snapshot, width).Text;
        var lines = new Dictionary<string, int>(StringComparer.Ordinal);
        var unit = LoomText.ParseSyntax(text, new List<TextDiagnostic>());
        if (unit != null)
            LinesOf(unit, null, lines);
        return new Printed(text, lines, width);
    }

    // node id -> the line that makes it. layout lines pair with the sites in text order, only trusted when every one
    // of them did
    private static void LinesOf(LoomUnit unit, LoomParseResult? parsed, Dictionary<string, int> into)
    {
        var sites = LoomSites.Of(unit);
        bool paired = sites.Count == unit.Layout.Count && (parsed == null || (parsed.Unplaced.Count == 0 && parsed.Unmatched.Count == 0));
        if (paired)
        {
            for (int i = 0; i < sites.Count; i++)
            {
                var span = sites[i].Syntax.Span;
                if (!span.IsNone)
                    into[unit.Layout[i].Id] = span.Line;
            }
        }
        if (parsed == null)
            return;
        foreach (var line in parsed.Unplaced)
        {
            if (!line.Span.IsNone)
                into[line.Id] = line.Span.Line;
        }
    }

    private void Take(string text)
    {
        _base = text;
        _latest = null;
        Show(text);
    }

    // the panel putting text in the field, never counted as a key pressed here
    private void Show(string text)
    {
        if (_input != null && !string.Equals(_input.Text.Value, text, StringComparison.Ordinal))
        {
            string was = _input.Text.Value ?? string.Empty;
            _skipFollow = true;
            _input.Text.Value = text;
            KeepCaret(was, text);
        }
        _expected = text;
    }

    // someone else's splice moves this machine's caret along with the text it sat in
    private void KeepCaret(string was, string now)
    {
        if (_input is not { IsFocused: true } input)
            return;
        Splice(was, now, out int start, out int removed, out int inserted);
        int Move(int at) => at < 0 ? at : at <= start ? at : at >= start + removed ? at + inserted - removed : start + inserted;
        int caret = System.Math.Clamp(Move(input.CaretIndex), 0, now.Length);
        int anchor = input.SelectionAnchor;
        input.SelectRange(anchor >= 0 ? System.Math.Clamp(Move(anchor), 0, now.Length) : caret, caret);
    }

    // the one run that differs between two texts, by their common start and end
    private static void Splice(string was, string now, out int start, out int removed, out int inserted)
    {
        int head = 0;
        int most = System.Math.Min(was.Length, now.Length);
        while (head < most && was[head] == now[head])
            head++;
        int tail = 0;
        while (tail < most - head && was[was.Length - 1 - tail] == now[now.Length - 1 - tail])
            tail++;
        start = head;
        removed = was.Length - head - tail;
        inserted = now.Length - head - tail;
    }

    // the text stays and takes a selection so it can still be copied out
    private void MarkGone()
    {
        _gone = true;
        _printing = null;
        _forced = false;
        if (_input != null && _input.ReadOnly.Value)
            _input.ReadOnly.Value = false;
    }

    private void Poll(double now)
    {
        if (now - _polledAt < PollSeconds)
            return;
        _polledAt = now;
        var group = FindGroup();
        if (group == null)
        {
            MarkGone();
            return;
        }
        if (!ReferenceEquals(group, _group))
        {
            _group = group;
            SetTitle();
        }
        _gone = false;
        _askPerson = PersonInTheWay(group);
        int revision = Revision(group);
        // a new width reprints untouched text so it breaks where the well now ends
        bool reflow = _wantedWidth != _printedWidth && !IsEdited && !Drafting.Value && now - _widthAt >= ReflowSeconds;
        if (revision == _revision && !reflow || _printing != null)
            return;
        _known.Clear();
        _known.AddRange(group.Members);
        var snapshot = ScriptGraphText.Snapshot(group);
        if (snapshot == null)
            return;
        StartPrint(snapshot, revision);
    }

    private void TakePrint()
    {
        if (_printing is not { IsCompleted: true } done)
            return;
        _printing = null;
        bool forced = _forced;
        _forced = false;
        _revision = _printingRevision;
        _snapshot = _printingSnapshot;
        if (done.IsFaulted)
        {
            _noForm = done.Exception?.GetBaseException().Message;
            return;
        }
        var printed = done.Result;
        _printedWidth = printed.Width;
        _noForm = null;
        // someone else's draft stays on show, the print waits behind it
        if (Drafting.Value && !IsTyping && _draft != null)
        {
            _lines = printed.Lines;
            _base = printed.Text;
            _latest = null;
            Show(_draft);
            return;
        }
        if (forced)
        {
            _lines = printed.Lines;
            Take(printed.Text);
            return;
        }
        if (string.Equals(printed.Text, _base, StringComparison.Ordinal))
        {
            _lines = printed.Lines;
            _latest = null;
            return;
        }
        if (!IsEdited)
        {
            _lines = printed.Lines;
            Take(printed.Text);
            return;
        }
        // typed into, the nodes text waits for Revert. typed back to exactly it counts as untouched
        _latest = printed.Text;
        if (string.Equals(CurrentText, printed.Text, StringComparison.Ordinal))
        {
            _lines = printed.Lines;
            Take(printed.Text);
        }
    }

    // someone whose yes these nodes need before anything here can change
    private User? PersonInTheWay(ScriptNodeGroup group)
    {
        var local = World?.LocalUser;
        foreach (var node in group.Members)
        {
            if (node.Slot is { IsDestroyed: false } slot && SessionEditConsent.PersonOf(slot, local) is { } person
                && !SessionEditConsent.Allows(person, local))
                return person;
        }
        return LastResult?.AskFirst is { IsDestroyed: false } asked && !SessionEditConsent.Allows(asked, local) ? asked : null;
    }

    // THE SHARED DRAFT

    private bool SomeoneElse(User? user) => user is { IsDestroyed: false } && World?.LocalUser is { } local && !ReferenceEquals(user, local);

    // the world lets this person change the graph, nobody's yes is missing and nobody else is mid-sentence in it
    private bool MayEdit(double now)
    {
        var world = World;
        if (world == null || _gone || _forced || _noForm != null || _askPerson != null)
            return false;
        var gate = world.DataModelPermissions;
        if (!world.AllowsWorldEditing || gate?.SocialLock == true || gate?.AllowsDomain(world.LocalUser, DataModelPermissionDomain.ToolUse) == false)
            return false;
        if (IsShared && !Draft.IsWriteAllowedQuietly())
            return false;
        return !(Drafting.Value && SomeoneElse(Typist.Target) && now - _remoteAt < LeaseSeconds);
    }

    private void SyncDraft(double now)
    {
        // whole texts first, a splice after one builds on it
        if (DraftRevision.Value != _seenFullRev || Drafting.Value != (_draft != null))
        {
            _seenFullRev = DraftRevision.Value;
            if (!Drafting.Value)
            {
                if (_draft != null)
                {
                    _draft = null;
                    _steps.Clear();
                    if (!IsTyping)
                        Take(_latest ?? _base);
                }
            }
            else if (!IsTyping && (_draft == null || DraftRevision.Value >= _draftRev || _draftGap))
            {
                _draft = Draft.Value ?? string.Empty;
                _draftRev = DraftRevision.Value;
                _draftGap = false;
                _remoteAt = now;
            }
        }
        while (_steps.Count > 0)
        {
            var step = _steps.Dequeue();
            if (IsTyping || !Drafting.Value || _draft == null || !TryStep(step, out var author, out int from, out int to, out int start,
                    out int removed, out string inserted))
                continue;
            if (Typist.Target is not { } typist || typist.ReferenceID.RawValue != author)
                continue;
            if (from == _draftRev && start + removed <= _draft.Length)
            {
                _draft = string.Concat(_draft.AsSpan(0, start), inserted, _draft.AsSpan(start + removed));
                _draftRev = to;
                _remoteAt = now;
            }
            else if (to > _draftRev)
                _draftGap = true;
        }
        if (_draft != null && !IsTyping && !_forced && !string.Equals(CurrentText, _draft, StringComparison.Ordinal))
            Show(_draft);
    }

    // "author from to start removed|inserted", author and numbers in hex and decimal
    private static bool TryStep(string step, out ulong author, out int from, out int to, out int start, out int removed, out string inserted)
    {
        author = 0;
        from = to = start = removed = 0;
        inserted = string.Empty;
        int bar = step.IndexOf('|');
        if (bar < 0)
            return false;
        var head = step[..bar].Split(' ');
        inserted = step[(bar + 1)..];
        return head.Length == 5 && ulong.TryParse(head[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out author)
               && int.TryParse(head[1], NumberStyles.None, CultureInfo.InvariantCulture, out from)
               && int.TryParse(head[2], NumberStyles.None, CultureInfo.InvariantCulture, out to)
               && int.TryParse(head[3], NumberStyles.None, CultureInfo.InvariantCulture, out start)
               && int.TryParse(head[4], NumberStyles.None, CultureInfo.InvariantCulture, out removed)
               && start >= 0 && removed >= 0;
    }

    // a key pressed here: this person takes the draft and the rest of the session follows it
    private void NoticeTyping(double now)
    {
        if (_input == null)
            return;
        string text = CurrentText;
        if (_expected == null)
        {
            _expected = text;
            return;
        }
        if (string.Equals(text, _expected, StringComparison.Ordinal))
            return;
        _expected = text;
        _keyAt = now;
        if (!IsShared)
            return;
        if (!IsTyping)
        {
            if (!MayEditQuiet())
                return;
            var local = World!.LocalUser!;
            int revision = System.Math.Max(DraftRevision.Value, _draftRev) + 1;
            Typist.Target = local;
            Drafting.Value = true;
            Draft.Value = text;
            DraftRevision.Value = revision;
            DraftStep.Value = string.Empty;
            _published = text;
            _publishedRev = revision;
            _draftRev = revision;
            _seenFullRev = revision;
            _draft = text;
            _fullAt = now;
            _stepAt = now;
        }
    }

    private bool MayEditQuiet() => Draft.IsWriteAllowedQuietly() && Typist.IsWriteAllowedQuietly() && Drafting.IsWriteAllowedQuietly();

    private void Publish(double now)
    {
        if (!IsShared || !IsTyping)
            return;
        string text = CurrentText;
        // typed back to the nodes' own text, nothing left to share
        if (string.Equals(text, _base, StringComparison.Ordinal))
        {
            EndDraft();
            return;
        }
        if (!string.Equals(text, _published, StringComparison.Ordinal) && now - _stepAt >= StepSeconds)
        {
            Splice(_published, text, out int start, out int removed, out int inserted);
            int to = _publishedRev + 1;
            var me = World!.LocalUser!.ReferenceID.RawValue.ToString("x", CultureInfo.InvariantCulture);
            DraftStep.Value = me + " " + _publishedRev.ToString(CultureInfo.InvariantCulture) + " " + to.ToString(CultureInfo.InvariantCulture)
                + " " + start.ToString(CultureInfo.InvariantCulture) + " " + removed.ToString(CultureInfo.InvariantCulture) + "|"
                + text.Substring(start, inserted);
            _published = text;
            _publishedRev = to;
            _draft = text;
            _draftRev = to;
            _stepAt = now;
        }
        if (DraftRevision.Value != _publishedRev && string.Equals(text, _published, StringComparison.Ordinal)
            && (now - _keyAt >= SettleSeconds || now - _fullAt >= FullSeconds))
        {
            Draft.Value = _published;
            DraftRevision.Value = _publishedRev;
            _seenFullRev = _publishedRev;
            _fullAt = now;
        }
    }

    // back to everyone showing the nodes' own text
    private void EndDraft()
    {
        if (!Drafting.Value || !MayEditQuiet())
            return;
        Drafting.Value = false;
        Typist.Target = null!;
        DraftStep.Value = string.Empty;
        Draft.Value = string.Empty;
        _draft = null;
        _steps.Clear();
    }

    // TEXT TO NODES

    public ScriptGraphTextResult Apply()
    {
        ScriptGraphTextResult result;
        var group = FindGroup();
        // with no text of the nodes in the field yet there is nothing that stands for them, empty text would read as
        // every node deleted
        if (_forced || _noForm != null)
            return new ScriptGraphTextResult { Outcome = ScriptGraphTextOutcome.Unchanged };
        try
        {
            result = ScriptGraphText.Apply(group, CurrentText);
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"Loom text: apply failed: {ex}");
            Say(Failed.WithArgs(ex.Message).Resolve(), DashTheme.Negative);
            return new ScriptGraphTextResult { Outcome = ScriptGraphTextOutcome.Refused, Refusal = ex.Message };
        }
        LastResult = result;
        switch (result.Outcome)
        {
            case ScriptGraphTextOutcome.Applied:
                _known.Clear();
                _known.AddRange(result.Nodes);
                if (result.Nodes.Count > 0)
                    _group = GroupOf(result.Nodes) ?? group;
                if (_group?.Members.Count > 0 && Anchor.IsWriteAllowedQuietly() && !(Anchor.Target is { IsDestroyed: false } anchor
                        && ReferenceEquals(anchor.Group, _group)))
                    Anchor.Target = _group.Members[0];
                EndDraft();
                Reload();
                _problems.Clear();
                _problemsFromBoard = false;
                Layout();
                string applied = Applied.WithArgs(result.Added, result.Changed, result.Moved, result.Removed).Resolve();
                foreach (var note in result.Notes)
                    applied += " " + note;
                if (_group != null && result.Nodes.Count > _group.Members.Count)
                    Say(applied + " " + Split.Resolve(), DashTheme.Warning);
                else
                    Say(applied, DashTheme.Positive);
                break;
            case ScriptGraphTextOutcome.Unchanged:
                EndDraft();
                Say(Unchanged.Resolve(), DashTheme.TextDim);
                break;
            case ScriptGraphTextOutcome.Problems:
                ShowProblems(result.Diagnostics);
                Say(NotApplied.WithArgs(result.Diagnostics.Count).Resolve(), DashTheme.Negative);
                break;
            case ScriptGraphTextOutcome.Refused:
                _askPerson = result.AskFirst;
                Say(result.Refusal ?? string.Empty, DashTheme.Negative);
                break;
            case ScriptGraphTextOutcome.Gone:
                MarkGone();
                break;
        }
        return result;
    }

    // after the regroup an apply causes, whichever group holds most of what the text made
    private static ScriptNodeGroup? GroupOf(IReadOnlyList<ScriptGraphNode> nodes)
    {
        ScriptNodeGroup? best = null;
        foreach (var node in nodes)
        {
            if (node.Group is { IsDestroyed: false } group && (best == null || group.Members.Count > best.Members.Count))
                best = group;
        }
        return best;
    }

    public void Revert()
    {
        EndDraft();
        _problems.Clear();
        _problemsFromBoard = false;
        Layout();
        Reload();
    }

    private void Close()
    {
        if (Slot.IsLocalElement || Slot.MayDestroy())
            Slot.Destroy();
    }

    private void Ask()
    {
        if (_askPerson is { IsDestroyed: false } person && World != null)
            SessionEditConsent.Ask(World, person);
    }

    private void ShowProblems(IReadOnlyList<TextDiagnostic> diagnostics)
    {
        _problemsFromBoard = false;
        _checkedText = CurrentText;
        _problems.Clear();
        foreach (var diagnostic in diagnostics)
            _problems.Add(new Problem(diagnostic.Span.Line, diagnostic.Span.Column, diagnostic.Message, diagnostic.IsError));
        Layout();
    }

    private int ErrorCount()
    {
        int errors = 0;
        foreach (var problem in _problems)
        {
            if (problem.Error)
                errors++;
        }
        return errors;
    }

    private void Say(string text, in color tint)
    {
        _notice = text;
        _noticeTint = tint;
        _noticeUntil = (World?.Time.TotalTime ?? 0.0) + NoticeSeconds;
    }

    // debounce edited-text checks on a worker and reuse graph diagnostics for unchanged text - xlinka

    private void StepCheck(double now)
    {
        string text = CurrentText;
        if (!string.Equals(text, _typedText, StringComparison.Ordinal))
        {
            // a note about the last press is old news once the text changes
            if (_typedText != null && IsEdited)
                _notice = null;
            _typedText = text;
            _typedAt = now;
        }
        if (_checking is { IsCompleted: true } done)
        {
            _checking = null;
            if (!done.IsFaulted && string.Equals(done.Result.Text, CurrentText, StringComparison.Ordinal))
            {
                _checkedText = done.Result.Text;
                _checkedCounts = done.Result.Counts;
                _problemsFromBoard = false;
                _problems.Clear();
                _problems.AddRange(done.Result.Problems);
                Layout();
            }
        }
        if (!IsEdited)
        {
            _checkedCounts = null;
            BoardProblems();
            return;
        }
        if (_problemsFromBoard)
        {
            _problemsFromBoard = false;
            _problems.Clear();
            Layout();
        }
        if (_checking != null || string.Equals(text, _checkedText, StringComparison.Ordinal) || now - _typedAt < CheckDelaySeconds
            || _snapshot is not { } snapshot)
            return;
        _checking = Task.Run(() => CheckText(snapshot, text));
    }

    private static async Task<Checked> CheckText(ScriptGraphTextSnapshot snapshot, string text)
    {
        var problems = new List<Problem>();
        var preview = ScriptGraphText.Preview(snapshot, text);
        foreach (var diagnostic in preview.Diagnostics)
            problems.Add(new Problem(diagnostic.Span.Line, diagnostic.Span.Column, diagnostic.Message, diagnostic.IsError));
        foreach (var note in preview.Notes)
            problems.Add(new Problem(0, 0, note, false));
        if (preview.Counts == null || preview.Parsed.Graph is not { } graph)
            return new Checked(text, null, problems);
        var lines = new Dictionary<string, int>(StringComparer.Ordinal);
        if (preview.Parsed.Unit != null)
            LinesOf(preview.Parsed.Unit, preview.Parsed, lines);
        var check = await ScriptGraphText.CheckAsync(graph).ConfigureAwait(false);
        foreach (var error in check.Errors)
            problems.Add(new Problem(error.NodeId != null && lines.TryGetValue(error.NodeId, out int line) ? line : 0, 1, error.Message, true));
        return new Checked(text, preview.Counts, problems);
    }

    // what the groups last check said about these nodes, by the line that makes each one
    private void BoardProblems()
    {
        var group = _group;
        if (group == null || group.IsDestroyed || _snapshot == null || (_problemsFromBoard && group.CheckCount == _boardChecks))
            return;
        _problemsFromBoard = true;
        _boardChecks = group.CheckCount;
        _problems.Clear();
        foreach (var message in group.GraphProblems)
            _problems.Add(new Problem(0, 0, message, true));
        foreach (var (id, node) in _snapshot.Build.Nodes)
        {
            foreach (var message in group.ProblemsOf(node))
                _problems.Add(new Problem(_lines.TryGetValue(id, out int line) ? line : 0, 1, node.Title + ": " + message, true));
        }
        Layout();
    }

    // UPKEEP

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        var world = World;
        if (world == null)
            return;
        EnsureView();
        if (_input == null || _input.IsDestroyed)
            return;
        double now = world.Time.TotalTime;
        NoticeTyping(now);
        TakePrint();
        Poll(now);
        SyncDraft(now);
        Publish(now);
        StepCheck(now);
        bool may = MayEdit(now) && !_gone;
        // a gone graph still lets its text be selected and copied
        bool readOnly = _gone ? false : !may;
        if (_input.ReadOnly.Value != readOnly)
            _input.ReadOnly.Value = readOnly;
        SetActive(_closeSlot, IsMine);
        UpdateView();
        UpdateStatus(now);
        _bar?.Refresh();
    }

    private void UpdateStatus(double now)
    {
        string label;
        color tint;
        string message;
        var typist = Drafting.Value && SomeoneElse(Typist.Target) ? Typist.Target : null;
        if (_gone)
        {
            label = GoneState.Resolve();
            tint = DashTheme.TextMuted;
            message = GoneText.Resolve();
        }
        else if (typist != null && now - _remoteAt < LeaseSeconds)
        {
            label = TypingState.Resolve();
            tint = ScriptEditorStyle.Flow;
            message = TypingBy.WithArgs(SessionPermissionsPanel.DisplayName(typist)).Resolve();
        }
        else if (IsBehind)
        {
            label = Behind.Resolve();
            tint = DashTheme.Warning;
            message = BehindText.Resolve();
        }
        else if (IsEdited)
        {
            label = Edited.Resolve();
            tint = ScriptEditorStyle.Flow;
            message = _checking != null || !string.Equals(_checkedText, CurrentText, StringComparison.Ordinal) ? Checking.Resolve()
                : ErrorCount() > 0 ? Problems.WithArgs(ErrorCount()).Resolve()
                : typist != null ? LeftBy.WithArgs(SessionPermissionsPanel.DisplayName(typist)).Resolve()
                : _checkedCounts is { Any: true } counts ? Pending.WithArgs(counts.Added, counts.Changed, counts.Moved, counts.Removed).Resolve()
                : PendingNothing.Resolve();
        }
        else
        {
            label = InStep.Resolve();
            tint = DashTheme.Positive;
            message = Following.WithArgs(_group?.Members.Count ?? 0, _group?.Status ?? string.Empty).Resolve();
        }
        if (_askPerson is { IsDestroyed: false } person && !_gone)
        {
            label = Locked.Resolve();
            tint = DashTheme.Warning;
            message = EditConsentLocale.ReadOnlyTip(SessionPermissionsPanel.DisplayName(person)).Resolve();
        }
        else if (!_gone && !_forced && _noForm == null && typist == null && _input is { ReadOnly.Value: true } && !IsEdited)
        {
            label = ReadingState.Resolve();
            tint = DashTheme.TextMuted;
            message = ReadOnlyText.Resolve();
        }
        if (_noForm != null)
            message = NoText.WithArgs(_noForm).Resolve();
        else if (_forced)
            message = Reading.Resolve();
        var messageTint = DashTheme.TextDim;
        if (_notice != null && now < _noticeUntil)
        {
            message = _notice;
            messageTint = _noticeTint;
        }
        else
            _notice = null;

        SetText(_pill, label);
        if (_pillPlate != null)
            SettingsUI.SetFill(_pillPlate, tint);
        SetText(_message, message);
        if (_message != null && !_message.Color.Value.Equals(messageTint))
            _message.Color.Value = messageTint;

        if (Opener.Target is { IsDestroyed: false } opener)
            SetText(_openerLabel, OpenedBy.WithArgs(SessionPermissionsPanel.DisplayName(opener)).Resolve());

        bool asking = _askPerson is { IsDestroyed: false };
        SetActive(_askSlot, asking);
        if (asking && World != null)
            SetText(_askText, EditConsentLocale.AskLabel(SessionEditConsent.StateOf(World, _askPerson)).Resolve());
    }

    // THE VIEW

    private void Index(string text)
    {
        _indexed = text;
        _lineStarts.Clear();
        _lineStarts.Add(0);
        _widest = 0;
        _tableLine = -1;
        _tableStart = text.Length;
        int start = 0;
        for (int i = 0; i <= text.Length; i++)
        {
            if (i < text.Length && text[i] != '\n')
                continue;
            if (_tableLine < 0 && StartsTable(text, start, i))
            {
                _tableLine = _lineStarts.Count - 1;
                _tableStart = start;
            }
            if (i == text.Length)
                break;
            _widest = System.Math.Max(_widest, i - start);
            start = i + 1;
            _lineStarts.Add(start);
        }
        _widest = System.Math.Max(_widest, text.Length - start);
        if (_tableLine < 0)
            _tableLine = _lineStarts.Count;
        _refs = LoomHighlighter.Refs(text);
        _windowStart = _windowEnd = -1;
    }

    private static bool StartsTable(string text, int from, int to)
    {
        int i = from;
        while (i < to && text[i] is ' ' or '\t')
            i++;
        return i < to && text[i] == '#';
    }

    private int LineCount => _lineStarts.Count;

    // lines the well shows: all of them, or the code and one folded row for the tables
    private bool Folding => !_showTables && _tableLine < LineCount;

    private int ShownLines => Folding ? _tableLine : LineCount;

    private int LineEnd(int line) => line + 1 < _lineStarts.Count ? _lineStarts[line + 1] - 1 : (_indexed?.Length ?? 0);

    private int LineOf(int index)
    {
        int low = 0, high = _lineStarts.Count - 1;
        while (low < high)
        {
            int mid = (low + high + 1) / 2;
            if (_lineStarts[mid] <= index)
                low = mid;
            else
                high = mid - 1;
        }
        return low;
    }

    private void UpdateView()
    {
        var input = _input!;
        string text = input.Text.Value ?? string.Empty;
        if (!ReferenceEquals(text, _indexed))
            Index(text);
        if (Folding)
            KeepOutOfTables(input, text);

        // line height and glyph width off the drawn window once it has shaped
        float advance = _code!.LineAdvance;
        if (advance > 0.5f && MathF.Abs(advance - _lineAdvance) > 0.01f)
        {
            _lineAdvance = advance;
            _windowStart = -1;
        }
        int windowWidest = 0;
        for (int line = System.Math.Max(0, _windowStart); line < _windowEnd && line < LineCount; line++)
            windowWidest = System.Math.Max(windowWidest, LineEnd(line) - _lineStarts[line]);
        if (windowWidest > 0 && _code.ShapedWidth > 1f)
            _charAdvance = _code.ShapedWidth / windowWidest;

        float gutter = MathF.Max(48f, (Digits(LineCount) + 1.5f) * _charAdvance + 16f);
        if (MathF.Abs(gutter - _gutterWidth) > 0.5f)
        {
            _gutterWidth = gutter;
            if (_gutterBack != null)
                SettingsUI.SetOffsets(_gutterBack, float2.Zero, new float2(_gutterWidth, 0f));
            _windowStart = -1;
        }

        float viewWidth = _viewport?.ArrangedRect.width ?? PanelSize.x;
        int columns = (int)MathF.Floor((viewWidth - _gutterWidth - CodeInset * 2f - 24f) / MathF.Max(1f, _charAdvance));
        int wanted = System.Math.Clamp(columns, 40, 1000);
        if (viewWidth > 1f && System.Math.Abs(wanted - _wantedWidth) >= 2)
        {
            _wantedWidth = wanted;
            _widthAt = World?.Time.TotalTime ?? 0.0;
        }

        int widest = Folding ? WidestBefore(_tableLine) : _widest;
        float needed = _gutterWidth + CodeInset * 2f + widest * _charAdvance + 24f;
        float extra = MathF.Max(0f, needed - viewWidth);
        int shown = ShownLines + (Folding ? 1 : 0);
        float height = TopPad + shown * _lineAdvance + BottomPad;
        SettingsUI.SetOffsets(_content!, new float2(0f, -height), new float2(extra, 0f));

        float viewHeight = _viewport?.ArrangedRect.height ?? 0f;
        float scrolled = _scroll?.AbsolutePosition.y ?? 0f;
        int first = System.Math.Max(0, (int)MathF.Floor((scrolled - TopPad) / _lineAdvance));
        int last = System.Math.Min(ShownLines, (int)MathF.Ceiling((scrolled + MathF.Max(viewHeight, _lineAdvance * 10f) - TopPad) / _lineAdvance) + 1);
        first = System.Math.Min(first, System.Math.Max(0, ShownLines - 1));
        bool covered = _windowStart >= 0 && first >= _windowStart && last <= _windowEnd
            && (first - _windowStart >= 2 || _windowStart == 0) && (_windowEnd - last >= 2 || _windowEnd == ShownLines);
        if (!covered)
            Window(first, last, text);
        PlaceFold();

        MirrorCaret(input);
    }

    private int WidestBefore(int line)
    {
        int widest = 0;
        for (int i = 0; i < line && i < LineCount; i++)
            widest = System.Math.Max(widest, LineEnd(i) - _lineStarts[i]);
        return widest;
    }

    private static int Digits(int count) => count < 10 ? 1 : count < 100 ? 2 : count < 1000 ? 3 : count < 10000 ? 4 : 5;

    // folded tables cant be typed into, a caret that wanders in goes back to the end of the code. a selection that
    // starts in the code may run on through them so copying everything takes the tables too
    private void KeepOutOfTables(TextInput input, string text)
    {
        if (_tableStart >= text.Length || !input.IsFocused)
            return;
        int caret = input.CaretIndex;
        int anchor = input.SelectionAnchor;
        if (caret < _tableStart || anchor >= 0 && anchor < _tableStart)
            return;
        int end = System.Math.Max(0, _tableStart - 1);
        input.SelectRange(end, end);
    }

    private void PlaceFold()
    {
        bool fold = Folding;
        SetActive(_foldSlot, fold);
        if (!fold || _foldRect == null)
            return;
        float top = -(TopPad + _tableLine * _lineAdvance);
        SettingsUI.SetOffsets(_foldRect, new float2(_gutterWidth + CodeInset - 4f, top - _lineAdvance), new float2(-CodeInset, top));
        SetText(_fold, Folded.WithArgs(LineCount - _tableLine).Resolve());
    }

    // the window as tagged runs: each run's colour then the run itself kept literal by noparse, spaces drawn as
    // no-break spaces so leading indents keep their width and the caret sits on every column, one char for one char
    // so the indices line up -xlinka
    private void Window(int first, int last, string text)
    {
        int shown = ShownLines;
        _windowStart = System.Math.Max(0, first - WindowMargin);
        _windowEnd = System.Math.Min(shown, last + WindowMargin);
        if (_windowEnd <= _windowStart)
            _windowEnd = System.Math.Min(shown, _windowStart + 1);
        _windowFrom = _windowStart < LineCount ? _lineStarts[_windowStart] : text.Length;
        _windowTo = _windowEnd > _windowStart ? LineEnd(_windowEnd - 1) : _windowFrom;
        var rich = new StringBuilder((_windowTo - _windowFrom) * 3);
        _windowProblems = 0;
        for (int line = _windowStart; line < _windowEnd; line++)
        {
            if (line > _windowStart)
                rich.Append('\n');
            Line(rich, text, line);
        }
        var numbers = new StringBuilder((_windowEnd - _windowStart) * 5);
        for (int line = _windowStart; line < _windowEnd; line++)
        {
            if (line > _windowStart)
                numbers.Append('\n');
            numbers.Append((line + 1).ToString(CultureInfo.InvariantCulture));
        }
        SetText(_code, rich.ToString());
        SetText(_gutter, numbers.ToString());
        float top = -(TopPad + _windowStart * _lineAdvance);
        float bottom = -(TopPad + System.Math.Max(_windowEnd, _windowStart + 1) * _lineAdvance);
        SettingsUI.SetOffsets(_codeRect!, new float2(_gutterWidth + CodeInset, bottom), new float2(-CodeInset, top));
        SettingsUI.SetOffsets(_gutterRect!, new float2(0f, bottom), new float2(_gutterWidth - 10f, top));
    }

    private void Line(StringBuilder rich, string text, int line)
    {
        int from = _lineStarts[line];
        int to = LineEnd(line);
        _spans.Clear();
        LoomHighlighter.Line(text, from, to, _refs, line >= _tableLine, _spans);
        Underline(line, from, to, out int errorFrom, out int errorTo);
        int at = from;
        foreach (var span in _spans)
        {
            if (span.Start > at)
                Run(rich, text, at, span.Start, ScriptTextTints.Plain, LoomTint.Plain, errorFrom, errorTo);
            var tint = span.Tint == LoomTint.Type ? ScriptTextTints.OfType(text.Substring(span.Start, span.Length)) : ScriptTextTints.Of(span.Tint);
            Run(rich, text, span.Start, span.End, tint, span.Tint, errorFrom, errorTo);
            at = span.End;
        }
        if (at < to)
            Run(rich, text, at, to, ScriptTextTints.Plain, LoomTint.Plain, errorFrom, errorTo);
    }

    // the token a problem points at on this line, or the char it points at past the line's last token
    private void Underline(int line, int from, int to, out int errorFrom, out int errorTo)
    {
        errorFrom = errorTo = -1;
        foreach (var problem in _problems)
        {
            if (!problem.Error || problem.Line != line + 1)
                continue;
            int at = System.Math.Clamp(from + System.Math.Max(0, problem.Column - 1), from, to);
            errorFrom = at;
            errorTo = System.Math.Min(to, at + 1);
            foreach (var span in _spans)
            {
                if (span.Start <= at && at < span.End && span.Tint != LoomTint.Comment)
                {
                    errorFrom = span.Start;
                    errorTo = span.End;
                    break;
                }
            }
            if (errorTo <= errorFrom)
                errorTo = System.Math.Min(to, errorFrom + 1);
            if (errorTo > errorFrom)
                _windowProblems++;
            return;
        }
    }

    private static void Run(StringBuilder rich, string text, int from, int to, in color tint, LoomTint kind, int errorFrom, int errorTo)
    {
        if (errorTo > errorFrom && from < errorTo && to > errorFrom)
        {
            int a = System.Math.Max(from, errorFrom), b = System.Math.Min(to, errorTo);
            if (a > from)
                Tagged(rich, text, from, a, tint, kind, error: false);
            Tagged(rich, text, a, b, ScriptTextTints.Error, kind, error: true);
            if (to > b)
                Tagged(rich, text, b, to, tint, kind, error: false);
            return;
        }
        Tagged(rich, text, from, to, tint, kind, error: false);
    }

    private static void Tagged(StringBuilder rich, string text, int from, int to, in color tint, LoomTint kind, bool error)
    {
        if (to <= from)
            return;
        bool plain = !error && kind == LoomTint.Plain;
        bool italic = kind == LoomTint.Comment;
        if (!plain)
            rich.Append("<color=#").Append(Hex(tint)).Append('>');
        if (italic)
            rich.Append("<i>");
        if (error)
            rich.Append("<u>");
        rich.Append("<noparse=").Append((to - from).ToString(CultureInfo.InvariantCulture)).Append('>');
        for (int i = from; i < to; i++)
        {
            char c = text[i];
            rich.Append(c is ' ' or '\t' ? ' ' : c == '\r' ? ' ' : c);
        }
        if (error)
            rich.Append("</u>");
        if (italic)
            rich.Append("</i>");
        if (!plain)
            rich.Append("</color>");
    }

    private static string Hex(in color tint)
    {
        static int Byte(float v) => System.Math.Clamp((int)MathF.Round(v * 255f), 0, 255);
        return Byte(tint.r).ToString("x2", CultureInfo.InvariantCulture) + Byte(tint.g).ToString("x2", CultureInfo.InvariantCulture)
            + Byte(tint.b).ToString("x2", CultureInfo.InvariantCulture);
    }

    private void MirrorCaret(TextInput input)
    {
        bool focused = input.IsFocused;
        int caret = input.CaretIndex;
        int anchor = input.SelectionAnchor;
        int length = _windowTo - _windowFrom;
        var code = _code!;
        if (!focused)
        {
            if (code.CaretPosition.Value != -1)
                code.CaretPosition.Value = -1;
            if (code.SelectionStart.Value != -1)
                code.SelectionStart.Value = -1;
        }
        else
        {
            int shownCaret = System.Math.Clamp(caret - _windowFrom, 0, length);
            int shownAnchor = anchor >= 0 ? System.Math.Clamp(anchor - _windowFrom, 0, length) : -1;
            if (code.CaretPosition.Value != shownCaret)
                code.CaretPosition.Value = shownCaret;
            if (code.SelectionStart.Value != shownAnchor)
                code.SelectionStart.Value = shownAnchor;
            var tint = caret >= _windowFrom && caret <= _windowTo ? ScriptEditorStyle.Flow : NoCaret;
            if (!code.CaretColor.Value.Equals(tint))
                code.CaretColor.Value = tint;
        }
        bool moved = caret != _lastCaret || anchor != _lastAnchor || focused != _lastFocused;
        _lastCaret = caret;
        _lastAnchor = anchor;
        _lastFocused = focused;
        if (moved)
        {
            code.ResetCaretBlink();
            if (focused && !_skipFollow)
                FollowCaret(caret);
        }
        _skipFollow = false;
        int lineIndex = LineOf(System.Math.Clamp(caret, 0, _indexed?.Length ?? 0));
        SetText(_caretInfo, focused
            ? CaretLine.WithArgs(lineIndex + 1, caret - _lineStarts[lineIndex] + 1, LineCount).Resolve()
            : LineTotal.WithArgs(LineCount).Resolve());
    }

    // keys moved the caret off screen, bring the view to it
    private void FollowCaret(int caret)
    {
        if (_scroll == null || _viewport == null)
            return;
        int line = LineOf(System.Math.Clamp(caret, 0, _indexed?.Length ?? 0));
        int column = caret - _lineStarts[line];
        var view = _viewport.ArrangedRect;
        if (view.height <= 0f)
            return;
        var position = _scroll.AbsolutePosition;
        float top = TopPad + line * _lineAdvance;
        float y = position.y;
        if (top < y)
            y = MathF.Max(0f, top - _lineAdvance);
        else if (top + _lineAdvance > y + view.height)
            y = top + _lineAdvance * 2f - view.height;
        float left = _gutterWidth + CodeInset + column * _charAdvance;
        float x = position.x;
        if (left < x + _gutterWidth + CodeInset)
            x = MathF.Max(0f, left - _gutterWidth - CodeInset - _charAdvance * 8f);
        else if (left > x + view.width - 24f)
            x = left - view.width + _charAdvance * 8f;
        if (x != position.x || y != position.y)
            _scroll.AbsolutePosition = new float2(x, y);
    }

    // a press puts the caret where it landed, a drag from there selects
    private void OnPressed(UIInteractionContext context)
    {
        if (_input is not { IsFocused: true } input)
            return;
        // the folded row opens the tables
        if (Folding && _foldRect != null && _code?.Slot != null && OnFold(context))
        {
            SetTablesShown(true);
            return;
        }
        _pressIndex = IndexAt(context);
        input.SelectRange(_pressIndex, _pressIndex);
    }

    private bool OnFold(UIInteractionContext context)
    {
        var point = context.PointIn(_foldSlot);
        return _foldRect!.ArrangedRect.Contains(point);
    }

    private void OnDragged(UIInteractionContext context)
    {
        if (_input is not { IsFocused: true } input)
            return;
        input.SelectRange(_pressIndex, IndexAt(context));
    }

    private int IndexAt(UIInteractionContext context)
    {
        string text = _indexed ?? string.Empty;
        if (_code?.Slot == null || _codeRect == null || text.Length == 0)
            return 0;
        var point = context.PointIn(_code.Slot);
        var rect = _codeRect.ArrangedRect;
        if (point.y <= rect.yMax && point.y >= rect.yMin && _code.IndexAt(point) is int local and >= 0)
            return System.Math.Clamp(_windowFrom + local, 0, text.Length);
        // off the drawn lines or not shaped yet, by the grid of a fixed width font
        int line = System.Math.Clamp((int)MathF.Floor((rect.yMax - point.y) / _lineAdvance) + _windowStart, 0, System.Math.Max(0, ShownLines - 1));
        int column = System.Math.Max(0, (int)MathF.Round((point.x - rect.xMin) / _charAdvance));
        return System.Math.Min(_lineStarts[line] + column, LineEnd(line));
    }

    private void JumpTo(int row)
    {
        if (row < 0 || row >= _rowProblems.Count || _input == null || _indexed == null)
            return;
        var problem = _rowProblems[row];
        if (problem.Line <= 0)
            return;
        int line = System.Math.Clamp(problem.Line - 1, 0, LineCount - 1);
        if (Folding && line >= _tableLine)
            SetTablesShown(true);
        int index = System.Math.Min(_lineStarts[line] + System.Math.Max(0, problem.Column - 1), LineEnd(line));
        _input.Focus();
        _input.SelectRange(index, index);
    }

    private static void SetText(Text? text, string content)
    {
        if (text == null || text.IsDestroyed)
            return;
        if (!string.Equals(text.Content.Value, content, StringComparison.Ordinal))
            text.Content.Value = content;
    }

    private static void SetActive(Slot? slot, bool active)
    {
        if (slot != null && !slot.IsDestroyed && slot.ActiveSelf.Value != active)
            slot.ActiveSelf.Value = active;
    }
}
