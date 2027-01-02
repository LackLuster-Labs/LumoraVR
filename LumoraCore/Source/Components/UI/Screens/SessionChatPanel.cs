// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Components.Chat;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// the Chat tab of the session window. same chat as the chat box, a line typed here or there shows in both. the field
// brings up the keyboard in a headset like any dash field, put under the window so the newest lines stay in view - xlinka
internal sealed class SessionChatPanel : IKeyboardPlacement
{
    public const string KindLine = "sessionchatline";
    public const string KindTyping = "sessionchattyping";

    private const float RowSpacing = 6f;
    private const float UnlaidWidth = 120f;
    private const float FallbackWidth = 760f;
    private const double TypingIdleSeconds = 8.0;
    // a second line from the same person this soon after carries no name of its own
    private const double RunSeconds = 120.0;
    private const double DotStepSeconds = 0.2;
    private const float LookInterval = 0.25f;

    // the keyboard in a headset, metres at the user's own scale
    private const float KeyboardDistance = 0.65f;
    private const float KeyboardNearest = 0.4f;
    private const float KeyboardInFront = 0.08f;
    private const float KeyboardReach = 1f;
    private const float KeyboardBelowEyes = 0.7f;
    private const float KeyboardOverFloor = 0.15f;
    // clear of the edge it sits under, as seen from the eyes
    private const float KeyboardGapDegrees = 1.5f;
    // the window's frame under its content, canvas units
    private const float WindowFrame = 10f;

    private readonly SettingsFonts _fonts;
    private readonly ListingItemSource _items = new();
    private readonly List<SessionChatLineItem> _shown = new();
    private readonly List<User> _users = new();
    private readonly List<string> _typers = new();
    private readonly TextShaper _shaper = new();
    // measured once per line, a new line costs one shape not a hundred. dropped when the width or the fonts change
    private Dictionary<WorldChatLine, Sizes> _sizes = new();
    private Dictionary<WorldChatLine, Sizes> _sizesNext = new();
    private Func<double> _clock = () => 0.0;
    private Action _markDirty = () => { };

    private Slot? _host;
    private BigEmpty? _nothing;
    private ListingView? _view;
    private RectTransform? _viewport;
    private DashScrollbar? _bar;
    private ScrollFollow? _tail;
    private SessionChatTypingTemplate? _dots;
    private TextInput? _input;
    private SettingsChip? _send;

    private World? _world;
    private WorldChat? _chat;
    private World? _requestedFor;
    private bool _visible;
    private int _shownVersion = -1;
    private float _shownWidth = -1f;
    private int _shownFonts = int.MinValue;
    private int _shownBlocked = -1;
    private string _shownTyping = string.Empty;
    private float _lookAccum;

    // a hand moved the keyboard while this chat had it, it stays where it was put until the world changes
    private bool _keyboardMoved;

    private string _lastDraft = string.Empty;
    private double _lastKeyAt = double.NegativeInfinity;
    private WorldChat? _typingOn;

    private struct Sizes
    {
        public float Body;
        public int Lines;
        public float LineHeight;
        public float Name;
    }

    public SessionChatPanel(SettingsFonts fonts) => _fonts = fonts;

    public bool IsDetached => _host == null || _host.IsDestroyed;
    public WorldChat? Chat => _chat;
    public TextInput? Input => _input;
    public ListingView? View => _view;
    public bool Following => _tail?.Following ?? true;

    public void Attach(Slot page, Func<double> clock, Action markDirty, float inset = 0f)
    {
        _clock = clock;
        _markDirty = markDirty;

        // a page places this by its rect, the world panel by its LayoutElement, so it needs both
        var host = SettingsUI.Fill(page, "Chat");
        var element = host.AttachComponent<LayoutElement>();
        element.FlexibleWidth.Value = 1f;
        element.FlexibleHeight.Value = 1f;
        _host = host;

        // inset = padding for the standalone panel, a page already has margins
        float composeTop = inset + SessionChatMetrics.ComposeHeight + 12f;
        float barRoom = inset > 0f ? DashScrollbar.Width : 0f;
        var viewport = SettingsUI.Fill(host, "Viewport", inset, composeTop, inset + barRoom, inset);
        _viewport = SettingsUI.Rect(viewport);
        var style = new ListingStyle
        {
            Font = _fonts.Body,
            CornerRadius = DashTheme.RadiusControl,
            RowHeight = SettingsMetrics.RowHeight,
            RowSpacing = RowSpacing,
            RowFill = color.Transparent,
            RowBorder = color.Transparent,
            RowSelectedFill = color.Transparent,
            DisabledFill = color.Transparent,
            TextPrimary = DashTheme.Text,
            TextDim = DashTheme.TextDim,
            TextDisabled = DashTheme.TextMuted,
            HeaderText = DashTheme.TextMuted,
        };
        var templates = new ListingTemplateMapper { DefaultHeight = SettingsMetrics.RowHeight };
        templates.MapKind(PeopleScreen.KindNote, new PeopleNoteTemplate(_fonts));
        templates.MapKind(KindLine, new SessionChatLineTemplate(_fonts));
        _dots = new SessionChatTypingTemplate(_fonts);
        templates.MapKind(KindTyping, _dots);
        _view = ListingView.Attach(viewport, style, templates, _items);
        // the newest line stays in view only while the view sits on it, same rule as the friends chat
        if (_view.Scroll != null)
            _tail = new ScrollFollow(_view.Scroll);
        _bar = inset > 0f ? DashScrollbar.OnRightEdge(host, inset, inset, composeTop) : DashScrollbar.OnRightEdge(host, -(5f + DashScrollbar.Width * 0.5f), 0f, composeTop, 0.5f);
        _bar.Bind(_view.Scroll, _viewport, _view.ContentSlot == null ? null : SettingsUI.Rect(_view.ContentSlot), markDirty);

        // the empty note is only for a page, the panel in the room has no dash to take it from
        if (inset <= 0f && Dashboard.Of(page) is { } dash)
        {
            _nothing = new BigEmpty(dash, viewport, SessionScreen.Hue);
            _nothing.Say(SessionLocale.ChatEmpty, "chat");
        }
        BuildCompose(host, inset);
    }

    private void BuildCompose(Slot host, float inset)
    {
        var compose = SettingsUI.Child(host, "Compose", float2.Zero, new float2(1f, 0f),
            new float2(inset, inset), new float2(-inset, inset + SessionChatMetrics.ComposeHeight));
        compose.AttachComponent<DrawBatchRoot>();
        SettingsUI.Panel(compose, BigPaint.Card, BigPaint.CardRim, DashTheme.RadiusCard);

        var field = SettingsUI.Child(compose, "Field", float2.Zero, float2.One,
            new float2(6f, 6f), new float2(-(SessionChatMetrics.SendWidth + 12f), -6f));
        _input = DashTextField.AttachChat(field, _fonts.Body, DashTheme.FontBody, string.Empty, ChatText.MaxLength);
        LocaleTextRegistry.Bind(_input.Placeholder, PeopleLocale.ChatHint);
        _input.EditingFinished += (input, text) => Submit(input, text);
        VrKeyboard.PlaceFor(_input, this);
        _input.FocusLost += (input, _) =>
        {
            if (!input.Submitting)
                SendTyping(false);
        };

        _send = SettingsChip.Build(SettingsUI.Child(compose, "Send", new float2(1f, 0.5f), new float2(1f, 0.5f),
            new float2(-(SessionChatMetrics.SendWidth + 6f), -16f), new float2(-6f, 16f)), _fonts.Medium, DashTheme.FontSmall, DashTheme.RadiusControl);
        ActionColour.PaintChip(_send, ActionColour.Send);
        LocaleTextRegistry.Bind(_send.Text, PeopleLocale.Send);
        _send.Button.Clicked += (_, _) =>
        {
            if (_input != null && !_input.IsDestroyed)
                Send(_input.Text.Value ?? string.Empty, refocus: _input.IsFocused);
        };
    }

    public void Detach()
    {
        SendTyping(false);
        _tail?.Detach();
        _tail = null;
        _view = null;
        _bar = null;
        _input = null;
        _send = null;
        _host = null;
        _world = null;
        _chat = null;
    }

    public void RefreshScrollbar() => _bar?.Refresh();

    public void OnLocaleChanged()
    {
        _sizes.Clear();
        _shownVersion = -1;
        _shownTyping = string.Empty;
    }

    // focus moved to another world, the old worlds chat stops hearing that we type
    public void Bind(World? world)
    {
        if (ReferenceEquals(world, _world))
            return;
        SendTyping(false);
        _world = world;
        _chat = null;
        _requestedFor = null;
        _shownVersion = -1;
        _keyboardMoved = false;
        _tail?.Follow();
        if (_input != null && !_input.IsDestroyed)
        {
            if (_input.IsFocused)
                _input.Unfocus();
            _input.Text.Value = string.Empty;
        }
    }

    // screen tick, visible = the tab is the one on show
    public void Tick(float delta, bool visible)
    {
        if (IsDetached)
            return;
        if (visible != _visible)
        {
            _visible = visible;
            if (visible)
            {
                _tail?.Follow();
                _shownVersion = -1;
            }
            else
            {
                SendTyping(false);
                if (_input != null && !_input.IsDestroyed && _input.IsFocused)
                    _input.Unfocus();
            }
        }
        if (!visible)
            return;

        FindChat();
        if (_chat != null)
            ChatSeen.Read(_chat);
        UpdateTyping();
        PaintCompose();

        _lookAccum += delta;
        bool look = _lookAccum >= LookInterval;
        if (look)
            _lookAccum = 0f;

        float width = ViewWidth();
        int fonts = System.HashCode.Combine(FontGeneration(), EngineSettings.TextScale);
        bool stale = _chat == null ? _shownVersion != -2 : _chat.Version != _shownVersion;
        if (stale || MathF.Abs(width - _shownWidth) > 0.5f || fonts != _shownFonts
            || look && (BlockedCount() != _shownBlocked || TypingLabel() != _shownTyping))
            Rebuild(width, fonts);

        if (_dots != null && _shownTyping.Length > 0)
            _dots.Animate((long)(_clock() / DotStepSeconds));
        if (_tail?.Tick() == true)
            _bar?.Refresh();
    }

    // the chat belongs to its world and is made in that worlds own update, never from here
    private void FindChat()
    {
        var world = _world;
        if (world == null || world.IsDestroyed || world.IsUserspace)
        {
            _chat = null;
            return;
        }
        if (_chat != null && !_chat.IsDestroyed)
            return;
        _chat = WorldChat.Find(world);
        if (_chat == null && !ReferenceEquals(_requestedFor, world))
        {
            _requestedFor = world;
            world.RunSynchronously(() => WorldChat.For(world));
        }
    }

    private void Submit(TextInput input, string text)
    {
        if (ChatText.Clean(text).Length == 0)
        {
            input.Text.Value = string.Empty;
            input.Focus();
            return;
        }
        Send(text, refocus: true);
    }

    // a full queue keeps the line in the field to send again, same as the chat box
    private void Send(string text, bool refocus)
    {
        var input = _input;
        var chat = _chat;
        if (input == null || input.IsDestroyed || chat == null || chat.IsDestroyed || ChatText.Clean(text).Length == 0)
            return;
        if (chat.TrySend(text))
        {
            input.Text.Value = string.Empty;
            _lastDraft = string.Empty;
            SendTyping(false);
        }
        _tail?.Follow();
        if (refocus && !input.IsFocused)
            input.Focus();
    }

    private void UpdateTyping()
    {
        var input = _input;
        if (input == null || input.IsDestroyed)
            return;
        double now = _clock();
        string draft = input.Text.Value ?? string.Empty;
        if (!string.Equals(draft, _lastDraft, StringComparison.Ordinal))
        {
            _lastDraft = draft;
            _lastKeyAt = now;
        }
        SendTyping(input.IsFocused && draft.Trim().Length > 0 && now - _lastKeyAt < TypingIdleSeconds);
    }

    // the chat told on, so a world switch mid word lets go of the old one
    private void SendTyping(bool typing)
    {
        var chat = typing ? _chat : null;
        if (ReferenceEquals(chat, _typingOn))
            return;
        _typingOn?.SetTyping(false);
        _typingOn = chat;
        chat?.SetTyping(true);
    }

    private void PaintCompose()
    {
        bool live = _chat != null;
        if (_input != null && !_input.IsDestroyed && _input.ReadOnly.Value == live)
            _input.ReadOnly.Value = !live;
        _send?.SetInteractable(live);
    }

    private float ViewWidth()
    {
        float width = _viewport?.ArrangedRect.width ?? 0f;
        return width > UnlaidWidth ? width : FallbackWidth;
    }

    private int FontGeneration()
    {
        int body = _fonts.Body?.Asset is { IsValid: true } a ? a.CacheGeneration : -1;
        int name = _fonts.Medium?.Asset is { IsValid: true } b ? b.CacheGeneration : -1;
        return body * 31 + name;
    }

    private int BlockedCount()
    {
        var chat = _chat;
        if (chat == null)
            return 0;
        var history = chat.History;
        int blocked = 0;
        for (int i = 0; i < history.Count; i++)
        {
            if (history[i].IsBlocked)
                blocked++;
        }
        return blocked;
    }

    private void Rebuild(float width, int fonts)
    {
        if (_view == null)
            return;
        if (MathF.Abs(width - _shownWidth) > 0.5f || fonts != _shownFonts)
            _sizes.Clear();
        _shownWidth = width;
        _shownFonts = fonts;
        _shownBlocked = BlockedCount();
        _shownTyping = TypingLabel();
        _items.ClearAll();
        _shown.Clear();

        var chat = _chat;
        if (chat == null)
        {
            // a live world gets its chat on its next update, nothing to say for that one frame
            _shownVersion = -2;
            if (_world == null || _world.IsDestroyed)
                _items.AddRoot(new PeopleNoteItem("none", SessionLocale.NoWorld) { Centered = true, Height = 60f });
            _view.Refresh();
            return;
        }
        _shownVersion = chat.Version;

        float max = MathF.Max(160f, width * SessionChatMetrics.Share);
        var history = chat.History;
        WorldChatLine? previous = null;
        _sizesNext.Clear();
        for (int i = 0; i < history.Count; i++)
        {
            var line = history[i];
            if (line.IsBlocked)
                continue;
            var item = Build(line, previous, max, i);
            _shown.Add(item);
            _items.AddRoot(item);
            previous = line;
        }
        (_sizes, _sizesNext) = (_sizesNext, _sizes);
        bool silent = _shown.Count == 0 && _shownTyping.Length == 0;
        if (_nothing != null)
            ListingStyle.SetActive(_nothing.Slot, silent);
        else if (_shown.Count == 0)
        {
            _items.AddRoot(new PeopleNoteItem("empty", SessionLocale.ChatEmpty)
            {
                Centered = true,
                Height = 60f,
            });
        }
        if (_shownTyping.Length > 0)
            _items.AddRoot(new SessionChatTypingItem("typing", _shownTyping));
        _view.Refresh();
        _markDirty();
    }

    private SessionChatLineItem Build(WorldChatLine line, WorldChatLine? previous, float max, int index)
    {
        bool showName = !line.Own && (previous == null || previous.Own || previous.FromWorld != line.FromWorld
            || !SameSender(previous, line) || (line.Sent - previous.Sent).TotalSeconds > RunSeconds);
        string name = line.FromWorld ? ChatText.CleanName(ChatLocale.World.Resolve()) : line.Name;
        string text = ChatText.Clean(line.Text);
        string meta = PeopleFormat.ClockTime(line.Sent);

        if (!_sizes.TryGetValue(line, out var sizes))
        {
            var body = Measure(_fonts.Body, text, SessionChatMetrics.TextFont, max - SessionChatMetrics.PadX * 2f, wrap: true, out int count);
            sizes = new Sizes { Body = body.x, Lines = count, LineHeight = body.y, Name = -1f };
        }
        if (showName && sizes.Name < 0f)
            sizes.Name = Measure(_fonts.Medium, name, SessionChatMetrics.NameFont, 100000f, wrap: false, out _).x;
        _sizesNext[line] = sizes;
        float nameWidth = showName ? sizes.Name : 0f;
        float content = MathF.Max(sizes.Body, MathF.Max(nameWidth, SessionChatMetrics.MetaWidth));
        float bubble = MathF.Min(max, MathF.Max(SessionChatMetrics.MinBubble, content + SessionChatMetrics.PadX * 2f + 4f));
        float height = SessionChatMetrics.PadY * 2f + (showName ? SessionChatMetrics.NameHeight : 0f) + sizes.Lines * sizes.LineHeight
            + SessionChatMetrics.MetaHeight + 2f;
        return new SessionChatLineItem("line." + index.ToString(System.Globalization.CultureInfo.InvariantCulture))
        {
            Line = line,
            ShowName = showName,
            Name = name,
            NameWidth = nameWidth,
            Text = text,
            Meta = meta,
            Height = height,
            BubbleWidth = bubble,
        };
    }

    private static bool SameSender(WorldChatLine a, WorldChatLine b)
        => a.FromWorld ? string.Equals(a.PostedFrom, b.PostedFrom, StringComparison.Ordinal)
            : ReferenceEquals(a.User, b.User) && a.User != null;

    // widest line and line height off the font the bubble draws with, a guess until the font loads
    private float2 Measure(IAssetProvider<FontSet>? provider, string text, float size, float maxWidth, bool wrap, out int lines)
    {
        var font = provider?.Asset;
        if (font != null && font.IsValid && text.Length > 0)
        {
            TextShaper.RequestGlyphs(font, text, size);
            _shaper.Shape(font, text, size, wrap, maxWidth);
            lines = System.Math.Max(1, _shaper.Lines.Count);
            return new float2(_shaper.MaxLineWidth, font.GetLineHeight(size));
        }
        float glyph = size * PeopleMetrics.GlyphWidth;
        int perLine = System.Math.Max(8, (int)(maxWidth / glyph));
        int longest = 0;
        lines = 0;
        foreach (var paragraph in text.Split('\n'))
        {
            lines += System.Math.Max(1, (paragraph.Length + perLine - 1) / perLine);
            longest = System.Math.Max(longest, System.Math.Min(paragraph.Length, perLine));
        }
        lines = System.Math.Max(1, lines);
        return new float2(longest * glyph, size * PeopleMetrics.LineHeight);
    }

    // whoever else has a chat field going, the blocked never show
    private string TypingLabel()
    {
        var world = _world;
        _typers.Clear();
        if (world == null || world.IsDestroyed || _chat == null)
            return string.Empty;
        world.GetAllUsers(_users);
        for (int i = 0; i < _users.Count; i++)
        {
            var user = _users[i];
            if (user == null || user.IsDestroyed || user.IsLocal || user.IsBlockedByMe || !user.ChatTyping.Value)
                continue;
            _typers.Add(ChatText.CleanName(SessionPermissionsPanel.DisplayName(user)));
        }
        _users.Clear();
        return _typers.Count switch
        {
            0 => string.Empty,
            1 => SessionLocale.ChatTypingOne(_typers[0]).Resolve(),
            2 => SessionLocale.ChatTypingTwo(_typers[0], _typers[1]).Resolve(),
            _ => SessionLocale.ChatTypingMany(_typers.Count).Resolve(),
        };
    }

    // under the windows bottom edge facing the eyes so the list and the field stay in view above it. a dash too
    // low for that lifts it to just under the newest line in front of the windows foot, never over the last lines

    public bool TryPlaceKeyboard(TextInput field, Slot head, float2 size, bool reachable, out float3 centre, out floatQ rotation)
    {
        centre = default;
        rotation = floatQ.Identity;
        if (!ReferenceEquals(field, _input) || (_keyboardMoved && reachable) || _host == null || _viewport == null)
            return false;
        var dash = UserspaceDashboard.LocalInstance;
        var canvas = _host.GetComponentInParents<Canvas>();
        var surface = dash?.SurfaceSlot;
        var mesh = surface?.GetComponent<CurvedPlaneMesh>();
        var dashboard = dash?.Dashboard;
        // only on the dash itself, a window lifted off into a panel of its own keeps the keyboard's own rule
        if (dash == null || canvas == null || surface == null || mesh == null || dashboard == null
            || !dash.IsOpen.Value || !ReferenceEquals(dashboard.Slot.GetComponentInParents<Canvas>(), canvas))
            return false;
        var root = canvas.Slot.GetComponent<RectTransform>()?.ArrangedRect ?? default;
        var host = SettingsUI.Rect(_host).ArrangedRect;
        var list = _viewport.ArrangedRect;
        if (root.IsEmpty || host.IsEmpty || list.IsEmpty)
            return false;
        var origin = root.Center;
        var canvasSize = dashboard.Size.Value;
        // where the window is drawn, its sheet slides across the dash on a layer the rects never see
        var windowFoot = Drawn(_host, canvas, new float2(host.Center.x, host.yMin - WindowFrame)) - origin;
        var listFoot = Drawn(_viewport.Slot, canvas, new float2(list.Center.x, list.yMin)) - origin;
        var user = head.ActiveUserRoot?.Slot;
        var up = user?.Up ?? float3.Up;
        float scale = ViewScale(head);
        var eyes = head.GlobalPosition;
        float floor = user != null ? float3.Dot(user.GlobalPosition, up) : float.NegativeInfinity;

        if (Spot(surface, mesh, canvasSize, eyes, up, scale, size, windowFoot.x, windowFoot.y, out centre, out rotation, out var bottom)
            && Reachable(centre, bottom, eyes, up, scale, floor))
            return true;
        return Spot(surface, mesh, canvasSize, eyes, up, scale, size, listFoot.x, listFoot.y, out centre, out rotation, out _);
    }

    // a rect point under this slot as drawn, every sheet layer above it scales about its pivot then slides, the same
    // walk the canvas draws and hits with
    private static float2 Drawn(Slot slot, Canvas canvas, float2 point)
    {
        for (var s = slot; s != null; s = s.Parent)
        {
            var layer = s.GetComponent<StackLayer>();
            if (layer != null && layer.Enabled.Value)
            {
                var pivot = layer.Pivot.Value;
                point = layer.Offset.Value + pivot + (point - pivot) * layer.Scale.Value;
            }
            if (ReferenceEquals(s, canvas.Slot))
                break;
        }
        return point;
    }

    public void KeyboardMoved(TextInput field)
    {
        if (ReferenceEquals(field, _input))
            _keyboardMoved = true;
    }

    // top edge just under the dash edge at canvas height y, judged at the panel's middle and both its ends since a
    // curved dash and a flat panel part company toward the sides
    private static bool Spot(Slot surface, CurvedPlaneMesh mesh, float2 canvasSize, float3 eyes, float3 up, float scale, float2 size,
        float x, float y, out float3 centre, out floatQ rotation, out float3 bottom)
    {
        centre = default;
        rotation = floatQ.Identity;
        bottom = default;
        var middle = SurfacePoint(surface, mesh, canvasSize, new float2(x, y));
        var toEdge = middle - eyes;
        float reach = toEdge.Length;
        var flat = toEdge - up * float3.Dot(toEdge, up);
        if (!(reach > 1e-3f) || !(flat.Length > 1e-3f))
            return false;
        var ahead = flat.Normalized;
        float distance = System.Math.Clamp(MathF.Min(KeyboardDistance * scale, reach - KeyboardInFront * scale), KeyboardNearest * scale, reach);

        // the panel's half width at the dash, so the ends are judged where they will show
        float pixel = mesh.Size.Value.y / MathF.Max(1f, canvasSize.y) * MathF.Abs(surface.GlobalScale.y);
        float halfPixels = pixel > 1e-6f ? size.x * 0.5f * (reach / distance) / pixel : 0f;
        float lowest = MathF.Min(Elevation(middle - eyes, up), MathF.Min(
            Elevation(SurfacePoint(surface, mesh, canvasSize, new float2(x - halfPixels, y)) - eyes, up),
            Elevation(SurfacePoint(surface, mesh, canvasSize, new float2(x + halfPixels, y)) - eyes, up)));
        float limit = lowest - KeyboardGapDegrees * (MathF.PI / 180f);

        // the top edge's ends sit at the limit, its middle is nearer so lower still
        float across = distance * MathF.Cos(limit);
        float drop = MathF.Tan(limit) * MathF.Sqrt(across * across + size.x * size.x * 0.25f);
        var top = eyes + ahead * across + up * drop;
        var facing = (eyes - top).Normalized;
        for (int i = 0; i < 2; i++)
        {
            var panelUp = (up - facing * float3.Dot(up, facing)).Normalized;
            centre = top - panelUp * (size.y * 0.5f);
            facing = (eyes - centre).Normalized;
        }
        var finalUp = (up - facing * float3.Dot(up, facing)).Normalized;
        centre = top - finalUp * (size.y * 0.5f);
        bottom = top - finalUp * size.y;
        // never floatQ.LookRotation here, it hands back the inverse
        rotation = LaserCarry.FacingRotation(facing, up);
        return float.IsFinite(centre.x) && float.IsFinite(centre.y) && float.IsFinite(centre.z);
    }

    // in arm's reach and off the floor, else the dash is too low for the panel to go under it
    private static bool Reachable(float3 centre, float3 bottom, float3 eyes, float3 up, float scale, float floor)
    {
        var offset = centre - eyes;
        float distance = offset.Length;
        return distance <= KeyboardReach * scale
            && -float3.Dot(offset, up) <= KeyboardBelowEyes * scale
            && float3.Dot(bottom, up) >= floor + KeyboardOverFloor * scale;
    }

    private static float Elevation(float3 direction, float3 up)
    {
        float length = direction.Length;
        return length > 1e-6f ? MathF.Asin(System.Math.Clamp(float3.Dot(direction, up) / length, -1f, 1f)) : 0f;
    }

    // a dash canvas point, centre at zero and y up, on the surface as the curved mesh draws it
    private static float3 SurfacePoint(Slot surface, CurvedPlaneMesh mesh, float2 canvasSize, float2 point)
    {
        var size = mesh.Size.Value;
        float u = point.x / MathF.Max(1f, canvasSize.x) + 0.5f;
        float y = point.y / MathF.Max(1f, canvasSize.y) * size.y;
        float curvature = System.Math.Clamp(mesh.Curvature.Value, 0f, 1f);
        float x, z;
        if (curvature < 0.01f)
        {
            x = (u - 0.5f) * size.x;
            z = 0f;
        }
        else
        {
            float radius = size.x * 0.5f;
            float total = MathF.PI * curvature;
            float start = (MathF.PI - total) * 0.5f;
            float angle = start + total * u;
            x = -MathF.Cos(angle) / MathF.Cos(start) * radius;
            z = MathF.Sin(start) * radius - MathF.Sin(angle) * radius;
        }
        return surface.LocalPointToGlobal(new float3(x, y, z));
    }

    private static float ViewScale(Slot head)
    {
        var scale = head.ActiveUserRoot?.Slot.GlobalScale ?? float3.One;
        return MathF.Max(0.001f, (MathF.Abs(scale.x) + MathF.Abs(scale.y) + MathF.Abs(scale.z)) / 3f);
    }
}
