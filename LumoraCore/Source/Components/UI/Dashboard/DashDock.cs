// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Diagnostics;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

[ComponentCategory("Hidden")]
[UserspaceOnly]
public sealed class DashDock : UIComponent
{
    public const float Plate = 50f;
    public const float Gap = 6f;
    public const float Pad = 8f;
    public const float Width = Plate + Pad * 2f;
    private const float Glyph = 24f;
    private const float PlateCorner = 15f;
    private const float BadgeHeight = 18f;
    private const float BadgeDigit = 8f;
    private const int BadgeCap = 99;

    private static readonly color Ground = DashTheme.GlassChrome;
    private static readonly color PlateRest = DashTheme.GlassCard;
    private static readonly color PlateHover = color.Lerp(DashTheme.SurfaceHover, DashTheme.Accent, 0.12f).WithAlpha(DashTheme.GlassCardHover.a);
    private static readonly color Hairline = new(1f, 1f, 1f, 0.1f);

    // The maximum amount of time that can pass between a double press
    private const float DoublePressSeconds = 0.45f;

    private sealed class Entry
    {
        public DashWindow? Window;
        public Slot Slot = null!;
        public RoundedPanel Plate = null!;
        public Image Glyph = null!;
        public RoundedButton Button = null!;
        public Slot? Marker;
        public RoundedPanel? MarkerPaint;
        public string Name = string.Empty;
        public Rect Bounds;
        public bool Hovered;
        public color Ink;
        // the app's own hue, the same one its window title wears
        public color Hue;
        public Slot? Badge;
        public Text? BadgeText;
        public int BadgeShown;
    }

    private readonly List<Entry> _entries = new();
    private readonly List<Slot> _separators = new();
    private int[] _groups = System.Array.Empty<int>();
    private DashDockLayout? _layout;
    private float2 _lastSize;
    private EngineSettings.HotbarEdge _lastEdge;
    private EngineSettings.HotbarAlignment _lastAlignment;
    private float _lastSpacing;
    private Dashboard? _dash;
    private DashWorkspace? _workspace;
    private RectTransform? _rect;
    private int _builtCount = -1;
    private int _seenRevision = -1;

    // A stopwatch used exclusively for measuring the elapsed time between presses for detecting double presses
    private readonly Stopwatch _pressStopwatch = Stopwatch.StartNew();
    // The entry that was pressed last. Used for filtering double presses when pressing on something else in-between
    private Entry _lastPressEntry = null!;

    public Rect Bounds => _layout?.Bounds ?? Rect.Zero;
    public float Height => Bounds.height;
    public float Top => Bounds.y;

    internal void Bind(Dashboard dash, DashWorkspace workspace)
    {
        _dash = dash;
        _workspace = workspace;
        _rect = RectTransform ?? Slot.GetComponent<RectTransform>() ?? Slot.AttachComponent<RectTransform>();
        _rect.AnchorMin.Value = new float2(0f, 1f);
        _rect.AnchorMax.Value = new float2(0f, 1f);
        Slot.AttachComponent<DrawBatchRoot>();
        SettingsUI.Panel(Slot, Ground, DashTheme.OutlineStrong, 22f);
    }

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        if (_workspace == null || _dash == null)
            return;
        int count = DockedCount();
        if (count != _builtCount)
            Rebuild();
        ApplyLayout();
        if (_workspace.Revision != _seenRevision)
        {
            _seenRevision = _workspace.Revision;
            Repaint();
        }
        foreach (var entry in _entries)
            ShowBadge(entry, entry.Window?.Screen?.DockBadge ?? 0);
    }

    // count on the plate's top right corner, whatever the app has waiting
    private void ShowBadge(Entry entry, int count)
    {
        if (count == entry.BadgeShown || entry.Slot.IsDestroyed)
            return;
        entry.BadgeShown = count;
        if (count <= 0)
        {
            if (entry.Badge != null)
                ListingStyle.SetActive(entry.Badge, false);
            return;
        }
        if (entry.Badge == null || entry.Badge.IsDestroyed)
        {
            entry.Badge = SettingsUI.Child(entry.Slot, "Badge", float2.One, float2.One, float2.Zero, float2.Zero);
            // under the plate's own button, so a press on the count is a press on the app
            var pill = SettingsUI.Panel(entry.Badge, DashTheme.Negative, Ground, BadgeHeight * 0.5f);
            pill.OutlineThickness.Value = 2f;
            entry.BadgeText = SettingsUI.FillLabel(entry.Badge, "Count", _dash?.FontSemibold.Target, 12f, DashTheme.OnAccent);
        }
        string text = count > BadgeCap ? BadgeCap + "+" : count.ToString();
        float width = System.MathF.Max(BadgeHeight, BadgeDigit * text.Length + 8f);
        SettingsUI.SetOffsets(SettingsUI.Rect(entry.Badge), new float2(-width + 5f, -BadgeHeight + 5f), new float2(5f, 5f));
        ListingStyle.SetText(entry.BadgeText!, text);
        ListingStyle.SetActive(entry.Badge, true);
    }

    private int DockedCount()
    {
        int count = 0;
        foreach (var window in _workspace!.Windows)
        {
            if (window.InDock)
                count++;
        }
        return count;
    }

    private void Rebuild()
    {
        _builtCount = DockedCount();
        foreach (var entry in _entries)
        {
            if (!entry.Slot.IsDestroyed)
                entry.Slot.Destroy();
            if (entry.Marker != null && !entry.Marker.IsDestroyed)
                entry.Marker.Destroy();
        }
        _entries.Clear();
        foreach (var separator in _separators)
            if (!separator.IsDestroyed)
                separator.Destroy();
        _separators.Clear();
        _dash!.ShowDockTip(null, Rect.Zero);

        var docked = new List<DashWindow>();
        foreach (var window in _workspace!.Windows)
        {
            if (window.InDock)
                docked.Add(window);
        }
        // by group, registration order inside a group
        docked.Sort((a, b) => a.DockGroup != b.DockGroup ? a.DockGroup.CompareTo(b.DockGroup) : IndexOf(a).CompareTo(IndexOf(b)));

        _groups = new int[docked.Count + 1];
        _groups[0] = int.MinValue;
        NewEntry(null, "Workspace", "workspace", ActionColour.Of(ActionColour.Workspace));
        for (int i = 0; i < docked.Count; i++)
        {
            var window = docked[i];
            _groups[i + 1] = window.DockGroup;
            NewEntry(window, window.Label, window.Icon, window.Placeholder ? DashTheme.TextMuted : window.Tint);
        }
        ApplyLayout(true);
    }

    private void ApplyLayout(bool force = false)
    {
        if (_dash == null || _rect == null || _entries.Count == 0)
            return;
        var size = _dash.Size.Value;
        var edge = EngineSettings.HotbarPosition;
        var alignment = EngineSettings.HotbarAlign;
        float spacing = EngineSettings.HotbarSpacing;
        if (!force && _layout != null && size == _lastSize && edge == _lastEdge &&
            alignment == _lastAlignment && spacing == _lastSpacing)
            return;
        _lastSize = size;
        _lastEdge = edge;
        _lastAlignment = alignment;
        _lastSpacing = spacing;
        _layout = DashDockLayout.Calculate(size, edge, alignment, spacing, _groups);
        var bounds = _layout.Bounds;
        SettingsUI.SetOffsets(_rect, new float2(bounds.x, -bounds.yMax), new float2(bounds.xMax, -bounds.y));
        for (int i = 0; i < _entries.Count; i++)
        {
            var entry = _entries[i];
            var plate = _layout.Plates[i];
            Place(entry.Slot, plate.x, plate.y, plate.width, plate.height);
            entry.Bounds = new Rect(bounds.Position + plate.Position, plate.Size);
            entry.Plate.CornerRadius.Value = PlateCorner * _layout.Scale;
            entry.Button.HitOutset.Value = spacing * _layout.Scale * 0.5f;
            float glyph = Glyph * _layout.Scale * 0.5f;
            SettingsUI.SetOffsets(SettingsUI.Rect(entry.Glyph.Slot), new float2(-glyph, -glyph), new float2(glyph, glyph));
        }
        while (_separators.Count < _layout.SeparatorCenters.Length)
        {
            var separator = Slot.AddSlot("Separator");
            separator.AttachComponent<RectTransform>();
            var image = separator.AttachComponent<Image>();
            image.Tint.Value = DashTheme.OutlineStrong;
            image.HitTarget.Value = false;
            _separators.Add(separator);
        }
        float lineLength = (Plate - 12f) * _layout.Scale;
        float lineStart = (Width - lineLength) * 0.5f;
        for (int i = 0; i < _separators.Count; i++)
        {
            float line = _layout.SeparatorCenters[i];
            if (_layout.Vertical)
                Place(_separators[i], lineStart, line - 0.5f, lineLength, 1f);
            else
                Place(_separators[i], line - 0.5f, lineStart, 1f, lineLength);
        }
        _dash.ShowDockTip(null, Rect.Zero);
        foreach (var entry in _entries)
            if (entry.Hovered)
                _dash.ShowDockTip(TipFor(entry, _dash), entry.Bounds, entry.Window == null ? 520f : 260f);
        _seenRevision = -1;
    }

    private int IndexOf(DashWindow window)
    {
        var windows = _workspace!.Windows;
        for (int i = 0; i < windows.Count; i++)
        {
            if (ReferenceEquals(windows[i], window))
                return i;
        }
        return 0;
    }

    private static void Place(Slot slot, float left, float top, float width, float height)
    {
        var rect = SettingsUI.Rect(slot);
        rect.AnchorMin.Value = new float2(0f, 1f);
        rect.AnchorMax.Value = new float2(0f, 1f);
        SettingsUI.SetOffsets(rect, new float2(left, -(top + height)), new float2(left + width, -top));
    }

    private Entry NewEntry(DashWindow? window, string name, string icon, in color hue)
    {
        var ink = DashTheme.GlyphInk(hue);
        var slot = Slot.AddSlot(name);
        slot.AttachComponent<RectTransform>();
        slot.AttachComponent<DrawBatchRoot>();
        var plate = slot.AttachComponent<RoundedPanel>();
        plate.CornerRadius.Value = PlateCorner;
        plate.Color.Value = PlateRest;
        plate.OutlineColor.Value = Hairline;
        plate.OutlineThickness.Value = 1f;
        var button = slot.AttachComponent<RoundedButton>();
        button.HitOutset.Value = Gap * 0.5f;

        var glyphSlot = SettingsUI.Child(slot, "Glyph", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f),
            new float2(-Glyph * 0.5f, -Glyph * 0.5f), new float2(Glyph * 0.5f, Glyph * 0.5f));
        var glyph = glyphSlot.AttachComponent<Image>();
        glyph.Texture.Target = _dash!.IconProvider(icon);
        glyph.PreserveAspect.Value = true;
        glyph.HitTarget.Value = false;
        glyph.Tint.Value = ink;

        var entry = new Entry { Window = window, Slot = slot, Plate = plate, Glyph = glyph, Button = button, Name = name, Ink = ink, Hue = hue };
        if (window != null)
        {
            entry.Marker = Slot.AddSlot(name + " Marker");
            entry.Marker.AttachComponent<RectTransform>();
            entry.MarkerPaint = SettingsUI.Panel(entry.Marker, color.Transparent, color.Transparent, 2f);
            entry.Marker.ActiveSelf.Value = false;
        }

        button.Clicked += (_, _) => Press(entry);
        button.HoverEntered += _ => SetHover(entry, true);
        button.HoverExited += _ => SetHover(entry, false);
        _entries.Add(entry);
        return entry;
    }

    private void Press(Entry entry)
    {
        if (_workspace == null)
            return;

        if (entry.Window == null)
        {
            _workspace.MinimizeAll();

            // If the last press was less than the limit, and on the same entry
            if (_pressStopwatch.ElapsedMilliseconds < (DoublePressSeconds * 1000) && _lastPressEntry == entry)
            {
                CopyVersion(entry);
            }
        }
        else
            _workspace.Toggle(entry.Window);

        // Restart on every press and remember what was pressed
        _pressStopwatch.Restart();
        _lastPressEntry = entry;
    }

    private void CopyVersion(Entry entry)
    {
        if (_dash == null)
            return;
        var clipboard = Engine.Current?.InputInterface?.ClipboardText;
        string version = _dash.Version.Value;
        var message = "Dash.Dock.NoClipboard".AsLocale("Clipboard unavailable: {0}", version);
        if (clipboard != null)
        {
            try
            {
                clipboard.SetText(version);
                message = "Dash.Dock.VersionCopied".AsLocale("Version copied: {0}", version);
            }
            catch (System.Exception ex)
            {
                Logging.Logger.Warn($"Workspace: could not copy version: {ex.Message}");
                message = "Dash.Dock.CopyFailed".AsLocale("Could not copy: {0}", version);
            }
        }
        _dash.ShowDockTip(message.Resolve(), entry.Bounds, 520f);
    }

    private void SetHover(Entry entry, bool hovered)
    {
        entry.Hovered = hovered;
        Paint(entry);
        if (_dash == null)
            return;
        if (hovered)
        {
            _dash.ShowDockTip(TipFor(entry, _dash), entry.Bounds, entry.Window == null ? 520f : 260f);
        }
        else
        {
            _dash.ShowDockTip(null, Rect.Zero);
        }
    }

    private static string TipFor(Entry entry, Dashboard dash)
    {
        var window = entry.Window;
        if (window == null)
            return "Dash.Dock.WorkspaceTip".AsLocale("Workspace  ·  {0}", dash.Version.Value).Resolve();
        return window.State switch
        {
            DashWindow.WindowState.Out => "Dash.Dock.InRoom".AsLocale("{0} (in the room)", window.Label).Resolve(),
            DashWindow.WindowState.Minimized => "Dash.Dock.OnDock".AsLocale("{0} (on the dock)", window.Label).Resolve(),
            _ => window.Label,
        };
    }

    private void Repaint()
    {
        foreach (var entry in _entries)
            Paint(entry);
    }

    private void Paint(Entry entry)
    {
        if (entry.Slot.IsDestroyed)
            return;
        var window = entry.Window;
        bool focused = window != null && ReferenceEquals(_workspace?.Focused, window);
        bool open = window != null && window.State == DashWindow.WindowState.Open;
        // washed in the app's colour with a rim of it at rest, more while its window is open, full rim on hover or focus
        var hue = entry.Hue;
        var fill = entry.Hovered ? color.Lerp(PlateHover, hue.WithAlpha(PlateHover.a), 0.24f)
            : color.Lerp(PlateRest, hue.WithAlpha(PlateRest.a), open ? 0.2f : 0.12f);
        var edge = entry.Hovered || focused ? hue.WithAlpha(entry.Hovered ? 0.95f : 0.8f) : hue.WithAlpha(open ? 0.65f : 0.45f);
        SettingsUI.SetPaint(entry.Plate, fill, edge, entry.Hovered || focused ? 1.5f : 1.25f);

        if (entry.Marker == null || entry.MarkerPaint == null || window == null)
            return;
        var state = window.State;
        bool show = state != DashWindow.WindowState.Closed;
        ListingStyle.SetActive(entry.Marker, show);
        if (!show)
            return;
        float scale = _layout?.Scale ?? 1f;
        bool outInRoom = state == DashWindow.WindowState.Out;
        float thickness = (outInRoom ? 7f : 4f) * scale;
        float length = (outInRoom ? 7f : state == DashWindow.WindowState.Open ? 18f : 6f) * scale;
        float inset = outInRoom ? 0f : scale;
        var center = entry.Bounds.Center - Bounds.Position;
        switch (_lastEdge)
        {
            case EngineSettings.HotbarEdge.Right:
                Place(entry.Marker, Width - inset - thickness, center.y - length * 0.5f, thickness, length);
                break;
            case EngineSettings.HotbarEdge.Top:
                Place(entry.Marker, center.x - length * 0.5f, inset, length, thickness);
                break;
            case EngineSettings.HotbarEdge.Bottom:
                Place(entry.Marker, center.x - length * 0.5f, Width - inset - thickness, length, thickness);
                break;
            default:
                Place(entry.Marker, inset, center.y - length * 0.5f, thickness, length);
                break;
        }
        switch (state)
        {
            case DashWindow.WindowState.Open:
                SettingsUI.SetPaint(entry.MarkerPaint, entry.Hue, color.Transparent, 0f);
                entry.MarkerPaint.CornerRadius.Value = 2f * scale;
                break;
            case DashWindow.WindowState.Minimized:
                SettingsUI.SetPaint(entry.MarkerPaint, DashTheme.TextDim, color.Transparent, 0f);
                entry.MarkerPaint.CornerRadius.Value = 2f * scale;
                break;
            default:
                SettingsUI.SetPaint(entry.MarkerPaint, color.Transparent, entry.Hue, 1.5f * scale);
                entry.MarkerPaint.CornerRadius.Value = 3.5f * scale;
                break;
        }
    }

    // canvas units from the canvas centre, y up. where the window shrinks down to
    public float2? PlateCenterOf(DashWindow window)
    {
        // the quick menu hides the dock, a window shrinking off toward it would fly at nothing
        if (_dash?.Simple == true)
            return null;
        ApplyLayout();
        foreach (var entry in _entries)
        {
            if (!ReferenceEquals(entry.Window, window))
                continue;
            return _dash?.CanvasPoint(entry.Bounds.Center);
        }
        return null;
    }

    public IEnumerable<(string Name, RoundedButton Button)> Plates
    {
        get
        {
            foreach (var entry in _entries)
                yield return (entry.Window?.Label ?? entry.Name, entry.Button);
        }
    }
}
