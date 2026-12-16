// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Helio.UI;
using Lumora.Core;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// stack order is both hit order, tree order, last match wins, and depth order, each window a step nearer
// arrangement saved a moment after the last change, each write saves the whole store -xlinka
[ComponentCategory("Hidden")]
[UserspaceOnly]
public sealed class DashWorkspace : UIComponent
{
    // 6 mm per window on the dash canvas, clear of the 4 mm a window backing pushes depth back
    public const float LiftStep = 6f;
    public const string LayoutKey = "Dash.Workspace.Layout";
    public const string PanelsKey = "Dash.Workspace.Panels";
    private const float SnapEdge = 36f;
    // fill zone = the very top of the desk and above. top row title bars start at the desk top
    // a band as deep as the side ones fills a window that's only being moved along the row
    private const float FillEdge = 8f;
    private const float SnapGap = 12f;
    private const float CascadeStep = 28f;
    private const double SaveDelay = 0.5;
    private const long OrderBase = 100L;
    // shrink and drop on open/close, and how small it gets on its dock plate
    private const float OpenScale = 0.96f;
    private const float OpenRise = 12f;
    private const float CloseScale = 0.96f;
    private const float CloseDrop = 8f;
    private const float DockScale = 0.18f;

    private readonly List<DashWindow> _windows = new();
    private readonly List<DashWindow> _stack = new();
    private readonly List<DashWindow> _scratch = new();
    private readonly HashSet<DashWindow> _dragged = new();
    private Dashboard? _dash;
    private DashWindow? _focused;
    private double _saveAt = -1;
    private string? _lastSaved;
    private string? _lastPanels;
    private float2 _lastCanvas;
    private Rect _lastDeskRect;
    private bool _lastVr;

    public IReadOnlyList<DashWindow> Windows => _windows;
    public IReadOnlyList<DashWindow> Stack => _stack;
    public DashWindow? Focused => _focused is { IsDestroyed: false, State: DashWindow.WindowState.Open } focused ? focused : null;

    // local user's own dash only. a dash in a world arranges itself and saves nothing
    public bool PersistLayout { get; set; }

    public int Revision { get; private set; }

    internal void Bind(Dashboard dash) => _dash = dash;

    public DashWindow? WindowOf(DashboardScreen? screen)
    {
        if (screen == null)
            return null;
        for (int i = 0; i < _windows.Count; i++)
        {
            if (ReferenceEquals(_windows[i].Screen, screen))
                return _windows[i];
        }
        return null;
    }

    public DashWindow? WindowByKey(string key)
    {
        for (int i = 0; i < _windows.Count; i++)
        {
            if (_windows[i].Key == key)
                return _windows[i];
        }
        return null;
    }

    internal DashWindow AddWindow(string key, string label, string icon, color tint, bool inDock, int dockGroup, float2 defaultSize, float2 minSize)
    {
        var slot = Slot.AddSlot(label);
        slot.ActiveSelf.Value = false;
        slot.OrderOffset.Value = OrderBase;
        var window = slot.AttachComponent<DashWindow>();
        window.DefaultSize = defaultSize;
        window.MinSize = minSize;
        window.Build(_dash!, this, key, label, icon, tint, inDock, dockGroup);
        _windows.Add(window);
        Revision++;
        return window;
    }

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        if (_dash == null)
            return;

        var canvas = _dash.Size.Value;
        var desk = _dash.WindowZone;
        if (canvas != _lastCanvas || desk != _lastDeskRect)
        {
            bool first = _lastCanvas == float2.Zero;
            _lastCanvas = canvas;
            _lastDeskRect = desk;
            if (!first)
            {
                RefitAll();
                UpdateEdges();
                _dash.SnapPicker?.Close();
                _dash.ShowGuide(null);
            }
        }

        for (int i = 0; i < _windows.Count; i++)
        {
            var window = _windows[i];
            if (window.Moving && window.State == DashWindow.WindowState.Minimized &&
                _dash.Dock?.PlateCenterOf(window) is { } plate)
                window.RetargetMotion(plate - window.DrawnCenter);
            if (window.State == DashWindow.WindowState.Out && (window.Popped == null || window.Popped.IsDestroyed))
                PanelGone(window);
        }

        bool vr = Engine.Current?.InputInterface?.IsVRActive == true;
        if (vr != _lastVr)
        {
            _lastVr = vr;
            for (int i = 0; i < _windows.Count; i++)
                _windows[i].SetPopAvailable(CanPopOut(_windows[i]));
        }

        if (_saveAt >= 0 && World != null && World.Time.TotalTime >= _saveAt)
            Flush();
    }

    public override void OnDestroy()
    {
        Flush();
        base.OnDestroy();
    }

    // OPEN, FOCUS, CLOSE

    // opens it, or brings it back from the dock or the room, then raises it
    public void Present(DashWindow window)
    {
        if (window.IsDialog)
        {
            _dash?.ShowDialog(window);
            return;
        }
        switch (window.State)
        {
            case DashWindow.WindowState.Out:
                DockBack(window);
                return;
            case DashWindow.WindowState.Closed:
                Open(window);
                break;
            case DashWindow.WindowState.Minimized:
                Show(window);
                break;
        }
        Focus(window);
    }

    // dock plate press, open and focused goes to the dock, open behind comes forward, anything else opens
    public void Toggle(DashWindow window)
    {
        if (window.IsDialog && ReferenceEquals(_dash?.Dialog?.Screen, window.Screen))
        {
            _dash.CloseDialog();
            return;
        }
        if (window.State == DashWindow.WindowState.Open && ReferenceEquals(Focused, window))
            Minimize(window);
        else
            Present(window);
    }

    public void Focus(DashWindow window)
    {
        if (window.State != DashWindow.WindowState.Open)
        {
            Present(window);
            return;
        }
        _stack.Remove(window);
        _stack.Add(window);
        _focused = window;
        Restack();
        Touch();
    }

    public void FocusDesk()
    {
        if (_focused == null)
            return;
        _focused = null;
        Restack();
    }

    public void Minimize(DashWindow window)
    {
        if (window.State != DashWindow.WindowState.Open)
            return;
        window.State = DashWindow.WindowState.Minimized;
        Conceal(window, toDock: true);
        GiveUpTile(window);
        if (ReferenceEquals(_focused, window))
            _focused = TopOpen();
        Restack();
        Touch();
    }

    public void Close(DashWindow window)
    {
        if (window.State == DashWindow.WindowState.Closed)
            return;
        var popped = window.Popped;
        window.Popped = null;
        bool wasOpen = window.State == DashWindow.WindowState.Open;
        if (wasOpen)
            Conceal(window, toDock: false);
        window.State = DashWindow.WindowState.Closed;
        _stack.Remove(window);
        if (wasOpen)
            GiveUpTile(window);
        if (ReferenceEquals(_focused, window))
            _focused = TopOpen();
        // popped into the room so the panel shrinks away and returns the app to the window
        if (popped != null && !popped.IsDestroyed)
            popped.Retire(animate: true);
        Restack();
        Touch();
    }

    // the simple menu shows the screen itself, so its window minimises with no animation and a popped out one comes back in
    internal void Lend(DashWindow window)
    {
        if (window.State == DashWindow.WindowState.Closed)
            return;
        var popped = window.Popped;
        window.Popped = null;
        if (popped != null && !popped.IsDestroyed)
        {
            popped.ReturnScreen(hide: true);
            popped.Retire(animate: false);
        }
        window.CancelMotion();
        window.State = DashWindow.WindowState.Minimized;
        window.SetShown(false);
        if (ReferenceEquals(_focused, window))
            _focused = TopOpen();
        Restack();
        Touch();
    }

    // Workspace plate sends every open window to the dock, desk in front
    public void MinimizeAll()
    {
        _scratch.Clear();
        _scratch.AddRange(_stack);
        foreach (var window in _scratch)
        {
            if (window.State == DashWindow.WindowState.Open)
            {
                window.State = DashWindow.WindowState.Minimized;
                Conceal(window, toDock: true);
            }
        }
        _scratch.Clear();
        _focused = null;
        Restack();
        Touch();
    }

    private void Open(DashWindow window, bool restoring = false)
    {
        if (!window.Placed)
            PlaceNew(window);
        window.State = DashWindow.WindowState.Open;
        _stack.Remove(window);
        _stack.Add(window);
        if (!restoring && window.OpensFilled && !window.UserArranged && window.Snap != DashWindow.WindowSnap.Fill)
            ApplySnap(window, DashWindow.WindowSnap.Fill);
        else
            ReclaimTile(window);
        Reveal(window, fromDock: false);
    }

    private void Show(DashWindow window)
    {
        bool fromDock = window.State == DashWindow.WindowState.Minimized;
        window.State = DashWindow.WindowState.Open;
        if (!_stack.Contains(window))
            _stack.Add(window);
        ReclaimTile(window);
        Reveal(window, fromDock);
    }

    // window must be active before the app builds, text under an inactive slot never gets laid out, cheers
    private void Reveal(DashWindow window, bool fromDock)
    {
        Reclaim(window);
        window.SetShown(true);
        window.Screen?.ShowScreen();
        if (fromDock && _dash?.Dock?.PlateCenterOf(window) is { } plate)
            window.Animate(DockScale, plate - window.DrawnCenter, 1f, float2.Zero, DashWindow.DockSeconds, null);
        else
            window.Animate(OpenScale, new float2(0f, -OpenRise), 1f, float2.Zero, DashWindow.OpenSeconds, null);
    }

    // animates down to its plate or a small shrink and drop, then hides
    // state already changed, a window brought back mid-motion just reverses
    private void Conceal(DashWindow window, bool toDock)
    {
        float2? plate = toDock ? _dash?.Dock?.PlateCenterOf(window) : null;
        var to = plate.HasValue ? plate.Value - window.DrawnCenter : new float2(0f, -CloseDrop);
        window.Animate(1f, float2.Zero, plate.HasValue ? DockScale : CloseScale, to,
            plate.HasValue ? DashWindow.DockSeconds : DashWindow.CloseSeconds, () => FinishHide(window));
    }

    private static void FinishHide(DashWindow window)
    {
        if (window.IsDestroyed || window.State == DashWindow.WindowState.Open)
            return;
        if (window.Screen != null && window.Body != null && ReferenceEquals(window.Screen.Slot.Parent, window.Body))
            window.Screen.HideScreen();
        window.SetShown(false);
        window.StopMotion();
    }

    // an app still on a retiring panel comes back at once
    private static void Reclaim(DashWindow window)
    {
        var screen = window.Screen;
        if (screen == null || window.Body == null || ReferenceEquals(screen.Slot.Parent, window.Body))
            return;
        DashWindowPanel.Of(screen.Slot)?.Retire(animate: false);
    }

    private DashWindow? TopOpen()
    {
        for (int i = _stack.Count - 1; i >= 0; i--)
        {
            if (_stack[i].State == DashWindow.WindowState.Open)
                return _stack[i];
        }
        return null;
    }

    // a window moving to or from the dock keeps a lift till its motion ends, at lift 0 the desk draws over it
    // a closing window has left the stack and goes over the rest -xlinka
    private void Restack()
    {
        int lifted = 0;
        for (int i = 0; i < _stack.Count; i++)
        {
            var window = _stack[i];
            bool open = window.State == DashWindow.WindowState.Open;
            float lift = open || window.Moving ? LiftStep * ++lifted : 0f;
            window.SetStack(OrderBase + 1 + i, lift, open && ReferenceEquals(window, _focused));
        }
        for (int i = 0; i < _windows.Count; i++)
        {
            var window = _windows[i];
            if (!_stack.Contains(window))
                window.SetStack(OrderBase, window.Moving ? LiftStep * ++lifted : 0f, false);
            window.SetFilledGlyph(window.Snap == DashWindow.WindowSnap.Fill);
            window.SetPopAvailable(CanPopOut(window));
        }
        UpdateEdges();
        _dash?.SetStackHeight(lifted);
        Revision++;
        _dash?.NotifyFocus();
    }

    // PLACEMENT

    private void PlaceNew(DashWindow window)
    {
        var zone = _dash!.WindowZone;
        var size = ClampSize(window, window.DefaultSize);
        int open = 0;
        for (int i = 0; i < _stack.Count; i++)
        {
            if (_stack[i].State == DashWindow.WindowState.Open)
                open++;
        }
        float step = CascadeStep * (open % 6);
        var position = new float2(zone.x + 12f + step, zone.y + 4f + step);
        window.SetSize(size);
        window.SetPosition(ClampPosition(position, size));
        window.Placed = true;
    }

    // exact keeps the tile but never bypasses size limits. a tile that can't fit returns to a floating rect
    public void SetBounds(DashWindow window, in Rect bounds, bool exact = false)
    {
        if (exact && window.Snap is not (DashWindow.WindowSnap.None or DashWindow.WindowSnap.Fill)
            && !CanSnap(window, window.Snap))
        {
            Float(window);
            return;
        }
        if (!exact && window.Snap != DashWindow.WindowSnap.None)
        {
            window.Snap = DashWindow.WindowSnap.None;
            window.RestoreBounds = null;
            window.FillFrom = DashWindow.WindowSnap.None;
            window.SetFilledGlyph(false);
        }
        var size = ClampSize(window, bounds.Size);
        window.SetSize(size);
        var position = new float2(bounds.x, bounds.y);
        if (exact && window.Snap == DashWindow.WindowSnap.Fill)
            position += (bounds.Size - size) * 0.5f;
        window.SetPosition(ClampPosition(position, size));
        window.Placed = true;
    }

    private float2 ClampPosition(float2 position, in float2 size)
    {
        var desk = _dash!.WindowZone;
        float maxX = desk.x + desk.width - size.x;
        float maxY = desk.y + desk.height - size.y;
        position.x = MathF.Max(desk.x, MathF.Min(position.x, maxX));
        position.y = MathF.Max(desk.y, MathF.Min(position.y, maxY));
        return position;
    }

    private float2 ClampSize(DashWindow window, float2 size)
        => window.ClampSize(size, _dash!.WindowZone.Size);

    public bool CanSnap(DashWindow window, DashWindow.WindowSnap tile)
    {
        if (_dash == null || tile == DashWindow.WindowSnap.None)
            return false;
        // fill uses the available desk capped at the app max, small dialogs stay small
        if (tile == DashWindow.WindowSnap.Fill)
            return true;
        var size = SnapRect(tile).Size;
        return size.x >= window.MinSize.x && size.y >= window.MinSize.y
            && size.x <= window.MaxSize.x && size.y <= window.MaxSize.y;
    }

    private void RefitAll()
    {
        foreach (var window in _windows)
        {
            if (!window.Placed)
                continue;
            if (window.Snap != DashWindow.WindowSnap.None)
                SetBounds(window, SnapRect(window.Snap), exact: true);
            else
                SetBounds(window, window.Bounds);
        }
        Touch();
    }

    // DRAG, SNAP, FILL

    public void DragTo(DashWindow window, float2 position, in float2 pointer)
    {
        if (_dash == null)
            return;
        if (window.State != DashWindow.WindowState.Open)
        {
            if (_dragged.Remove(window))
                _dash.ShowGuide(null);
            return;
        }
        _dragged.Add(window);
        window.SetPosition(ClampPosition(position, window.Size));
        window.UserArranged = true;
        var snap = SnapFor(window, pointer);
        _dash.ShowGuide(snap != DashWindow.WindowSnap.None ? SnapRect(snap) : null);
    }

    // only a dragged window lands, a press released where it went down is a click
    // one that left the desk mid drag, closed docked or popped out, lands nowhere
    // a drag cut short, beam off the dash or dash closed, lands at the last seen pointer on the tile the guide showed
    public void EndDrag(DashWindow window, in float2 pointer)
    {
        if (_dash == null || !_dragged.Remove(window))
            return;
        _dash.ShowGuide(null);
        if (window.State != DashWindow.WindowState.Open)
            return;
        var snap = SnapFor(window, pointer);
        if (snap != DashWindow.WindowSnap.None)
        {
            PlaceTile(window, snap);
        }
        else if (window.Snap != DashWindow.WindowSnap.None)
        {
            window.Snap = DashWindow.WindowSnap.None;
            window.RestoreBounds = null;
            window.SetFilledGlyph(false);
        }
        Touch();
    }

    // TILES -xlinka

    private const int CellTopLeft = 1;
    private const int CellTopRight = 2;
    private const int CellBottomLeft = 4;
    private const int CellBottomRight = 8;
    private const int AllCells = 15;
    private const float SplitMin = 0.25f;
    private const float SplitMax = 0.75f;
    // distance from an edge's top or bottom within which a drag picks the corner
    private const float CornerReach = 140f;

    // tiles a displaced window can land in, halves before quarters, largest first
    private static readonly DashWindow.WindowSnap[] AsideTiles =
    {
        DashWindow.WindowSnap.Left, DashWindow.WindowSnap.Right,
        DashWindow.WindowSnap.TopLeft, DashWindow.WindowSnap.TopRight, DashWindow.WindowSnap.BottomLeft, DashWindow.WindowSnap.BottomRight,
    };

    // column split and per-column top/bottom split, as a fraction of the tile area
    public float SplitX { get; private set; } = 0.5f;
    public float SplitYLeft { get; private set; } = 0.5f;
    public float SplitYRight { get; private set; } = 0.5f;

    public static int CellsOf(DashWindow.WindowSnap snap) => snap switch
    {
        DashWindow.WindowSnap.Fill => AllCells,
        DashWindow.WindowSnap.Left => CellTopLeft | CellBottomLeft,
        DashWindow.WindowSnap.Right => CellTopRight | CellBottomRight,
        DashWindow.WindowSnap.TopLeft => CellTopLeft,
        DashWindow.WindowSnap.TopRight => CellTopRight,
        DashWindow.WindowSnap.BottomLeft => CellBottomLeft,
        DashWindow.WindowSnap.BottomRight => CellBottomRight,
        _ => 0,
    };

    private static bool Tiled(DashWindow window) => window.State == DashWindow.WindowState.Open && window.Snap != DashWindow.WindowSnap.None;

    private static bool InLeftColumn(DashWindow.WindowSnap snap)
        => snap is DashWindow.WindowSnap.Left or DashWindow.WindowSnap.TopLeft or DashWindow.WindowSnap.BottomLeft;

    // front-most first
    private List<DashWindow> TiledOthers(DashWindow except)
    {
        var list = new List<DashWindow>();
        for (int i = _stack.Count - 1; i >= 0; i--)
        {
            var window = _stack[i];
            if (!ReferenceEquals(window, except) && Tiled(window))
                list.Add(window);
        }
        return list;
    }

    // moves whatever was in the tile aside
    public void PlaceTile(DashWindow window, DashWindow.WindowSnap tile)
    {
        if (!CanSnap(window, tile))
            return;
        if (tile == DashWindow.WindowSnap.Fill)
        {
            // filled from a tile, it goes back to that tile on un-fill
            if (window.Snap is not (DashWindow.WindowSnap.None or DashWindow.WindowSnap.Fill))
                window.FillFrom = window.Snap;
            ApplySnap(window, tile);
            return;
        }
        int target = CellsOf(tile);
        var others = TiledOthers(window);
        int taken = target;
        foreach (var other in others)
        {
            if (other.Snap != DashWindow.WindowSnap.Fill && (CellsOf(other.Snap) & target) == 0)
                taken |= CellsOf(other.Snap);
        }
        foreach (var other in others)
        {
            if (other.Snap != DashWindow.WindowSnap.Fill && (CellsOf(other.Snap) & target) == 0)
                continue;
            int was = CellsOf(other.Snap);
            var aside = LargestTile(other, was & ~taken, was);
            if (aside == DashWindow.WindowSnap.None)
                aside = LargestTile(other, AllCells & ~taken, was);
            if (aside != DashWindow.WindowSnap.None)
            {
                SetTile(other, aside);
                taken |= CellsOf(aside);
            }
            else
            {
                Float(other);
            }
        }
        SetTile(window, tile);
        Restack();
        Touch();
    }

    // largest tile in the free cells, nearest where the window was
    private DashWindow.WindowSnap LargestTile(DashWindow window, int free, int near)
    {
        var best = DashWindow.WindowSnap.None;
        foreach (var tile in AsideTiles)
        {
            int cells = CellsOf(tile);
            if ((cells & ~free) != 0 || !CanSnap(window, tile))
                continue;
            if ((cells & near) != 0)
                return tile;
            if (best == DashWindow.WindowSnap.None)
                best = tile;
        }
        return best;
    }

    private void SetTile(DashWindow window, DashWindow.WindowSnap tile)
    {
        if (window.Snap == DashWindow.WindowSnap.None)
            window.RestoreBounds = window.Bounds;
        window.Snap = tile;
        SetBounds(window, SnapRect(tile), exact: true);
        window.SetFilledGlyph(tile == DashWindow.WindowSnap.Fill);
    }

    // off the tiles, back to its old floating rect
    private void Float(DashWindow window)
    {
        var back = window.RestoreBounds;
        window.Snap = DashWindow.WindowSnap.None;
        window.RestoreBounds = null;
        var zone = _dash!.WindowZone;
        SetBounds(window, back ?? new Rect(zone.x + 12f, zone.y + 4f, window.DefaultSize.x, window.DefaultSize.y));
        window.SetFilledGlyph(false);
    }

    // neighbours grow into a leaving window's cells, smallest growth first
    // a quarter becomes its column's half before anything takes the whole desk
    private void GiveUpTile(DashWindow window)
    {
        if (window.Snap is DashWindow.WindowSnap.None or DashWindow.WindowSnap.Fill)
            return;
        int vacated = CellsOf(window.Snap);
        bool grew = true;
        while (grew)
        {
            grew = false;
            foreach (var other in TiledOthers(window))
            {
                if (other.Snap == DashWindow.WindowSnap.Fill)
                    continue;
                int cells = CellsOf(other.Snap);
                int occupied = 0;
                foreach (var third in TiledOthers(window))
                {
                    if (!ReferenceEquals(third, other) && third.Snap != DashWindow.WindowSnap.Fill)
                        occupied |= CellsOf(third.Snap);
                }
                foreach (var bigger in new[] { DashWindow.WindowSnap.Left, DashWindow.WindowSnap.Right, DashWindow.WindowSnap.Fill })
                {
                    int grown = CellsOf(bigger);
                    if ((grown & cells) != cells || grown == cells || (grown & occupied) != 0 || (grown & ~cells & ~vacated) != 0
                        || !CanSnap(other, bigger))
                        continue;
                    SetTile(other, bigger);
                    grew = true;
                    break;
                }
                if (grew)
                    break;
            }
        }
    }

    private void ReclaimTile(DashWindow window)
    {
        if (window.Snap is not (DashWindow.WindowSnap.None or DashWindow.WindowSnap.Fill))
            PlaceTile(window, window.Snap);
    }

    // dragging a tile divider moves every tile on both sides
    // one size per finished rebuild while dragging, like a corner resize
    public void DragEdge(DashWindow window, DashWindow.TileEdge edge, in float2 pointer, bool final)
    {
        if (_dash == null || window.Snap == DashWindow.WindowSnap.None)
            return;
        var zone = _dash.WindowZone;
        if (edge is DashWindow.TileEdge.Left or DashWindow.TileEdge.Right)
        {
            SplitX = ClampSplit((pointer.x - zone.x - SnapGap * 0.5f) / MathF.Max(1f, zone.width - SnapGap),
                horizontal: true, leftColumn: false);
        }
        else
        {
            float share = ClampSplit((pointer.y - zone.y - SnapGap * 0.5f) / MathF.Max(1f, zone.height - SnapGap),
                horizontal: false, leftColumn: InLeftColumn(window.Snap));
            if (InLeftColumn(window.Snap))
                SplitYLeft = share;
            else
                SplitYRight = share;
        }
        foreach (var tiled in _windows)
        {
            if (!Tiled(tiled) || tiled.Snap == DashWindow.WindowSnap.Fill)
                continue;
            var rect = SnapRect(tiled.Snap);
            ApplyResize(tiled, new float2(rect.x, rect.y), rect.Size, final);
        }
        if (final)
        {
            window.UserArranged = true;
            Touch();
        }
    }

    // the divider has to satisfy both neighbours, max sizes included
    private float ClampSplit(float requested, bool horizontal, bool leftColumn)
    {
        var zone = _dash!.WindowZone;
        float extent = MathF.Max(1f, (horizontal ? zone.width : zone.height) - SnapGap);
        float lower = SplitMin, upper = SplitMax;
        foreach (var tiled in _windows)
        {
            var snap = tiled.Snap;
            if (!Tiled(tiled) || snap == DashWindow.WindowSnap.Fill)
                continue;
            if (!horizontal && (InLeftColumn(snap) != leftColumn
                || snap is DashWindow.WindowSnap.Left or DashWindow.WindowSnap.Right))
                continue;
            bool first = horizontal ? InLeftColumn(snap)
                : snap is DashWindow.WindowSnap.TopLeft or DashWindow.WindowSnap.TopRight;
            float min = MathF.Ceiling(horizontal ? tiled.MinSize.x : tiled.MinSize.y);
            float max = MathF.Floor(horizontal ? tiled.MaxSize.x : tiled.MaxSize.y);
            lower = MathF.Max(lower, first ? min / extent : 1f - max / extent);
            upper = MathF.Min(upper, first ? max / extent : 1f - min / extent);
        }
        float previous = horizontal ? SplitX : leftColumn ? SplitYLeft : SplitYRight;
        return lower <= upper ? System.Math.Clamp(requested, lower, upper) : previous;
    }

    // edges facing a tiled neighbour, only those drag the divider
    private void UpdateEdges()
    {
        int left = 0, right = 0;
        foreach (var window in _windows)
        {
            if (!Tiled(window) || window.Snap == DashWindow.WindowSnap.Fill)
                continue;
            if (InLeftColumn(window.Snap))
                left |= CellsOf(window.Snap);
            else
                right |= CellsOf(window.Snap);
        }
        foreach (var window in _windows)
        {
            if (!Tiled(window) || window.Snap == DashWindow.WindowSnap.Fill)
            {
                window.SetSharedEdges(false, false, false, false);
                continue;
            }
            var snap = window.Snap;
            bool inLeft = InLeftColumn(snap);
            window.SetSharedEdges(
                !inLeft && left != 0,
                inLeft && right != 0,
                snap == DashWindow.WindowSnap.BottomLeft && (left & CellTopLeft) != 0
                    || snap == DashWindow.WindowSnap.BottomRight && (right & CellTopRight) != 0,
                snap == DashWindow.WindowSnap.TopLeft && (left & CellBottomLeft) != 0
                    || snap == DashWindow.WindowSnap.TopRight && (right & CellBottomRight) != 0);
        }
    }

    public DashWindow.WindowSnap SnapFor(in float2 pointer) => SnapFor(null, pointer);

    public DashWindow.WindowSnap SnapFor(DashWindow? dragged, in float2 pointer)
    {
        var tile = FindSnap(pointer, dragged);
        if (dragged == null || tile == DashWindow.WindowSnap.None || CanSnap(dragged, tile))
            return tile;
        // a corner too short for the app can still offer the full column
        var column = InLeftColumn(tile) ? DashWindow.WindowSnap.Left : DashWindow.WindowSnap.Right;
        return CanSnap(dragged, column) ? column : DashWindow.WindowSnap.None;
    }

    private DashWindow.WindowSnap FindSnap(in float2 pointer, DashWindow? dragged)
    {
        var zone = _dash!.WindowZone;
        float right = zone.x + zone.width;
        float bottom = zone.y + zone.height;
        float reach = MathF.Min(CornerReach, zone.height * 0.22f);
        bool nearLeft = pointer.x < zone.x + SnapEdge;
        bool nearRight = pointer.x > right - SnapEdge && pointer.x < right + SnapEdge;
        if (nearLeft || nearRight)
        {
            if (pointer.y < zone.y + reach)
                return nearLeft ? DashWindow.WindowSnap.TopLeft : DashWindow.WindowSnap.TopRight;
            if (pointer.y > bottom - reach)
                return nearLeft ? DashWindow.WindowSnap.BottomLeft : DashWindow.WindowSnap.BottomRight;
            return nearLeft ? DashWindow.WindowSnap.Left : DashWindow.WindowSnap.Right;
        }
        if (pointer.y < zone.y + FillEdge)
            return DashWindow.WindowSnap.Fill;

        // tiled window under the pointer, a floating one on top hides it
        for (int i = _stack.Count - 1; i >= 0; i--)
        {
            var window = _stack[i];
            if (ReferenceEquals(window, dragged) || window.State != DashWindow.WindowState.Open || !window.Bounds.Contains(pointer))
                continue;
            return window.Snap == DashWindow.WindowSnap.None ? DashWindow.WindowSnap.None : PartOf(window.Snap, pointer);
        }
        return DashWindow.WindowSnap.None;
    }

    // half or quarter of the tile nearest the point
    private DashWindow.WindowSnap PartOf(DashWindow.WindowSnap tile, in float2 pointer)
    {
        var left = SnapRect(DashWindow.WindowSnap.Left);
        var topLeft = SnapRect(DashWindow.WindowSnap.TopLeft);
        var topRight = SnapRect(DashWindow.WindowSnap.TopRight);
        bool westSide = pointer.x < left.x + left.width + SnapGap * 0.5f;
        return tile switch
        {
            DashWindow.WindowSnap.Fill => westSide ? DashWindow.WindowSnap.Left : DashWindow.WindowSnap.Right,
            DashWindow.WindowSnap.Left => pointer.y < topLeft.y + topLeft.height + SnapGap * 0.5f
                ? DashWindow.WindowSnap.TopLeft : DashWindow.WindowSnap.BottomLeft,
            DashWindow.WindowSnap.Right => pointer.y < topRight.y + topRight.height + SnapGap * 0.5f
                ? DashWindow.WindowSnap.TopRight : DashWindow.WindowSnap.BottomRight,
            _ => tile,
        };
    }

    public Rect SnapRect(DashWindow.WindowSnap snap)
    {
        var zone = _dash!.WindowZone;
        float leftWidth = MathF.Round((zone.width - SnapGap) * SplitX);
        float rightWidth = zone.width - SnapGap - leftWidth;
        float rightX = zone.x + leftWidth + SnapGap;
        float topLeft = MathF.Round((zone.height - SnapGap) * SplitYLeft);
        float topRight = MathF.Round((zone.height - SnapGap) * SplitYRight);
        return snap switch
        {
            DashWindow.WindowSnap.Left => new Rect(zone.x, zone.y, leftWidth, zone.height),
            DashWindow.WindowSnap.Right => new Rect(rightX, zone.y, rightWidth, zone.height),
            DashWindow.WindowSnap.TopLeft => new Rect(zone.x, zone.y, leftWidth, topLeft),
            DashWindow.WindowSnap.BottomLeft => new Rect(zone.x, zone.y + topLeft + SnapGap, leftWidth, zone.height - topLeft - SnapGap),
            DashWindow.WindowSnap.TopRight => new Rect(rightX, zone.y, rightWidth, topRight),
            DashWindow.WindowSnap.BottomRight => new Rect(rightX, zone.y + topRight + SnapGap, rightWidth, zone.height - topRight - SnapGap),
            _ => zone,
        };
    }

    // from the fill button layouts, same as dropping it there
    public void SendTo(DashWindow window, DashWindow.WindowSnap tile)
    {
        if (!CanSnap(window, tile))
            return;
        if (window.State != DashWindow.WindowState.Open)
            Present(window);
        window.UserArranged = true;
        PlaceTile(window, tile);
        Focus(window);
    }

    public void ApplySnap(DashWindow window, DashWindow.WindowSnap snap)
    {
        if (!CanSnap(window, snap))
            return;
        if (window.Snap == DashWindow.WindowSnap.None)
            window.RestoreBounds = window.Bounds;
        window.Snap = snap;
        SetBounds(window, SnapRect(snap), exact: true);
        window.SetFilledGlyph(snap == DashWindow.WindowSnap.Fill);
        Touch();
    }

    public void ToggleFill(DashWindow window)
    {
        window.UserArranged = true;
        if (window.Snap == DashWindow.WindowSnap.Fill && window.FillFrom != DashWindow.WindowSnap.None)
        {
            var from = window.FillFrom;
            window.FillFrom = DashWindow.WindowSnap.None;
            PlaceTile(window, from);
        }
        else if (window.Snap == DashWindow.WindowSnap.Fill)
        {
            var back = window.RestoreBounds;
            window.Snap = DashWindow.WindowSnap.None;
            window.RestoreBounds = null;
            if (back.HasValue)
                SetBounds(window, back.Value);
            else
                SetBounds(window, new Rect(window.Position, window.DefaultSize));
            window.SetFilledGlyph(false);
            Touch();
        }
        else
        {
            window.FillFrom = window.Snap;
            ApplySnap(window, DashWindow.WindowSnap.Fill);
        }
        if (window.State == DashWindow.WindowState.Open)
            Focus(window);
    }

    // RESIZE

    public void ResizeTo(DashWindow window, float2 size, bool final)
    {
        if (_dash == null)
            return;
        if (window.Snap != DashWindow.WindowSnap.None)
        {
            window.Snap = DashWindow.WindowSnap.None;
            window.RestoreBounds = null;
            window.SetFilledGlyph(false);
        }
        var desk = _dash.WindowZone;
        size.x = MathF.Min(size.x, desk.x + desk.width - window.Position.x);
        size.y = MathF.Min(size.y, desk.y + desk.height - window.Position.y);
        ApplyResize(window, window.Position, size, final);
        if (final)
        {
            window.UserArranged = true;
            Restack();
            Touch();
        }
    }

    private void ApplyResize(DashWindow window, float2 position, float2 size, bool final)
    {
        size = ClampSize(window, size);
        position = ClampPosition(position, size);
        if (final)
        {
            window.SetSize(size);
            window.SetPosition(position);
        }
        else
            window.PreviewSize(position, size);
    }

    // POP OUT

    public bool CanPopOut(DashWindow window)
    {
        if (_dash == null || window.Screen == null || window.Placeholder)
            return false;
        var local = UserspaceDashboard.LocalInstance;
        return local != null && !local.IsDestroyed && ReferenceEquals(local.Dashboard, _dash);
    }

    public void PopOut(DashWindow window) => PopOutPanel(window);

    public void PopOutFromBar(DashWindow window)
    {
        if (PopOutPanel(window) != null && Engine.Current?.InputInterface?.IsVRActive != true)
            UserspaceDashboard.LocalInstance?.Close();
    }

    public IGrabbable? GrabOut(DashWindow window)
    {
        var panel = PopOutPanel(window);
        return panel?.GrabHandle;
    }

    private DashWindowPanel? PopOutPanel(DashWindow window)
    {
        if (window.State != DashWindow.WindowState.Open || !CanPopOut(window))
            return null;
        window.CancelMotion();
        var panel = DashWindowPanel.Spawn(_dash!, window);
        if (panel == null)
            return null;
        window.Popped = panel;
        window.SetShown(false);
        window.State = DashWindow.WindowState.Out;
        GiveUpTile(window);
        if (ReferenceEquals(_focused, window))
            _focused = TopOpen();
        Restack();
        Touch();
        return panel;
    }

    // from the room the app returns to its window, panel goes, window comes back where and as it was
    public void DockBack(DashWindow window)
    {
        if (window.State != DashWindow.WindowState.Out)
            return;
        var popped = window.Popped;
        window.Popped = null;
        if (popped != null && !popped.IsDestroyed)
        {
            popped.ReturnScreen(hide: false);
            popped.Retire(animate: false);
        }
        Show(window);
        Focus(window);
    }

    // panel destroyed by something else, the app comes back closed
    private void PanelGone(DashWindow window)
    {
        window.Popped = null;
        window.State = DashWindow.WindowState.Closed;
        _stack.Remove(window);
        Restack();
        Touch();
    }

    // FIRST RUN AND PERSISTENCE

    // restores last session or puts the first-run pair side by side. called once, after the apps are added
    public void RestoreLayout(IReadOnlyList<DashWindow> firstRun)
    {
        if (_dash == null)
            return;
        _lastCanvas = _dash.Size.Value;
        _lastDeskRect = _dash.WindowZone;
        string saved = PersistLayout ? Lumora.Core.Settings.ReadValue(LayoutKey, string.Empty) ?? string.Empty : string.Empty;
        if (saved.Length > 0 && Apply(saved))
            _lastSaved = saved;
        else
            PlaceFirstRun(firstRun);
        RestorePanels();
    }

    // version|key=mode,side,scale,width,height,x,y,z,qx,qy,qz,qw|...
    // an entry that doesn't parse leaves that app on the dock
    private void RestorePanels()
    {
        if (!PersistLayout || _dash == null)
            return;
        string saved = Lumora.Core.Settings.ReadValue(PanelsKey, string.Empty) ?? string.Empty;
        _lastPanels = saved;
        var parts = saved.Split('|');
        if (parts.Length < 2 || parts[0] != "1")
            return;
        for (int i = 1; i < parts.Length; i++)
        {
            int eq = parts[i].IndexOf('=');
            if (eq <= 0)
                continue;
            var window = WindowByKey(parts[i].Substring(0, eq));
            var fields = parts[i].Substring(eq + 1).Split(',');
            if (window == null || window.Screen == null || window.IsDialog || window.Placeholder || window.State == DashWindow.WindowState.Out
                || fields.Length < 12 || !CanPopOut(window))
                continue;
            if (!int.TryParse(fields[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int mode)
                || !int.TryParse(fields[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int side)
                || !Enum.IsDefined(typeof(PanelAnchor), mode) || !Enum.IsDefined(typeof(Lumora.Core.Input.Chirality), side)
                || !TryFloats(fields, 2, 10, out var v))
                continue;
            var rotation = new floatQ(v[6], v[7], v[8], v[9]);
            float length = MathF.Sqrt(rotation.x * rotation.x + rotation.y * rotation.y + rotation.z * rotation.z + rotation.w * rotation.w);
            if (v[0] <= 0f || v[1] <= 0f || v[2] <= 0f || length < 0.5f)
                continue;
            rotation = new floatQ(rotation.x / length, rotation.y / length, rotation.z / length, rotation.w / length);
            if (window.State == DashWindow.WindowState.Open)
            {
                window.Screen.HideScreen();
                window.SetShown(false);
            }
            var panel = DashWindowPanel.SpawnRestored(_dash, window, new float2(v[1], v[2]), (PanelAnchor)mode,
                (Lumora.Core.Input.Chirality)side, new float3(v[3], v[4], v[5]), rotation, v[0]);
            if (panel == null)
                continue;
            window.Popped = panel;
            window.State = DashWindow.WindowState.Out;
            if (!_stack.Contains(window))
                _stack.Add(window);
            if (ReferenceEquals(_focused, window))
                _focused = TopOpen();
        }
        Restack();
    }

    // first-run pair splits the desk in two, first on the left
    private void PlaceFirstRun(IReadOnlyList<DashWindow> firstRun)
    {
        var zone = _dash!.OpenZone;
        float left = zone.x + 12f;
        float top = zone.y + 4f;
        float width = zone.width - 12f;
        if (firstRun.Count >= 2)
        {
            var first = firstRun[0];
            var second = firstRun[1];
            PlaceNew(first);
            PlaceNew(second);
            Open(first);
            Open(second);
            PlaceTile(first, DashWindow.WindowSnap.Left);
            PlaceTile(second, DashWindow.WindowSnap.Right);
            _focused = second;
        }
        else if (firstRun.Count == 1)
        {
            SetBounds(firstRun[0], new Rect(left, top, MathF.Min(width, firstRun[0].DefaultSize.x), MathF.Min(zone.height - 8f, firstRun[0].DefaultSize.y)));
            Open(firstRun[0]);
            _focused = firstRun[0];
        }
        Restack();
        Touch();
    }

    // version|focus|splitX,splitYLeft,splitYRight|key=state,x,y,w,h,snap,rx,ry,rw,rh,arranged|...
    // windows in stack order, then ones never stacked that have a place
    // a popped out window is kept here as docked, its panel under PanelsKey. version 1, no lines, no arranged flag, still reads
    public string Serialize()
    {
        var sb = new StringBuilder("2|");
        sb.Append(Focused?.Key ?? string.Empty);
        sb.Append('|').Append(F(SplitX, 3)).Append(',').Append(F(SplitYLeft, 3)).Append(',').Append(F(SplitYRight, 3));
        foreach (var window in _stack)
            AppendWindow(sb, window);
        foreach (var window in _windows)
        {
            if (!_stack.Contains(window) && window.Placed)
                AppendWindow(sb, window);
        }
        return sb.ToString();
    }

    private static void AppendWindow(StringBuilder sb, DashWindow window)
    {
        char state = window.State switch
        {
            DashWindow.WindowState.Open => 'o',
            DashWindow.WindowState.Minimized => 'm',
            DashWindow.WindowState.Out => 'm',
            _ => 'c',
        };
        var b = window.Bounds;
        var r = window.RestoreBounds ?? b;
        sb.Append('|').Append(window.Key).Append('=').Append(state)
            .Append(',').Append(F(b.x)).Append(',').Append(F(b.y)).Append(',').Append(F(b.width)).Append(',').Append(F(b.height))
            .Append(',').Append((int)window.Snap)
            .Append(',').Append(F(r.x)).Append(',').Append(F(r.y)).Append(',').Append(F(r.width)).Append(',').Append(F(r.height))
            .Append(',').Append(window.UserArranged ? '1' : '0');
    }

    private static string F(float value, int digits = 1) => MathF.Round(value, digits).ToString(CultureInfo.InvariantCulture);

    private bool Apply(string saved)
    {
        var parts = saved.Split('|');
        if (parts.Length < 2 || (parts[0] != "1" && parts[0] != "2"))
            return false;
        int first = 2;
        if (parts[0] == "2")
        {
            if (parts.Length < 3)
                return false;
            var lines = parts[2].Split(',');
            if (lines.Length == 3 && TryFloats(lines, 0, 3, out var split))
            {
                SplitX = System.Math.Clamp(split[0], SplitMin, SplitMax);
                SplitYLeft = System.Math.Clamp(split[1], SplitMin, SplitMax);
                SplitYRight = System.Math.Clamp(split[2], SplitMin, SplitMax);
            }
            first = 3;
        }
        var placed = new List<(DashWindow Window, char State)>();
        for (int i = first; i < parts.Length; i++)
        {
            int eq = parts[i].IndexOf('=');
            if (eq <= 0)
                continue;
            var window = WindowByKey(parts[i].Substring(0, eq));
            var fields = parts[i].Substring(eq + 1).Split(',');
            if (window == null || window.IsDialog || fields.Length < 10 || fields[0].Length != 1)
                continue;
            if (!TryFloats(fields, 1, 4, out var b) || !TryFloats(fields, 6, 4, out var r)
                || !int.TryParse(fields[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out int snap))
                continue;
            window.Snap = snap >= 0 && snap <= (int)DashWindow.WindowSnap.BottomRight ? (DashWindow.WindowSnap)snap : DashWindow.WindowSnap.None;
            window.UserArranged = fields.Length > 10 && fields[10] == "1";
            window.RestoreBounds = window.Snap != DashWindow.WindowSnap.None ? new Rect(r[0], r[1], r[2], r[3]) : null;
            if (window.Snap != DashWindow.WindowSnap.None)
                SetBounds(window, SnapRect(window.Snap), exact: true);
            else
                SetBounds(window, new Rect(b[0], b[1], b[2], b[3]));
            placed.Add((window, fields[0][0]));
        }
        if (placed.Count == 0)
            return false;

        foreach (var (window, state) in placed)
        {
            if (state == 'o')
                Open(window, restoring: true);
            else if (state == 'm')
            {
                window.State = DashWindow.WindowState.Minimized;
                _stack.Add(window);
            }
        }
        var focus = WindowByKey(parts[1]);
        _focused = focus is { State: DashWindow.WindowState.Open } ? focus : TopOpen();
        if (_focused != null)
        {
            _stack.Remove(_focused);
            _stack.Add(_focused);
        }
        Restack();
        return true;
    }

    private static bool TryFloats(string[] fields, int start, int count, out float[] values)
    {
        values = new float[count];
        for (int i = 0; i < count; i++)
        {
            if (!float.TryParse(fields[start + i], NumberStyles.Float, CultureInfo.InvariantCulture, out values[i])
                || float.IsNaN(values[i]) || float.IsInfinity(values[i]))
                return false;
        }
        return true;
    }

    private void Touch()
    {
        Revision++;
        if (PersistLayout && World != null)
            _saveAt = World.Time.TotalTime + SaveDelay;
    }

    // popped-out apps, PanelsKey format
    public string SerializePanels()
    {
        var sb = new StringBuilder("1");
        foreach (var window in _windows)
        {
            if (window.State == DashWindow.WindowState.Out && window.Popped is { IsDestroyed: false } panel && panel.TryDescribe(out var entry))
                sb.Append('|').Append(entry);
        }
        return sb.ToString();
    }

    // a popped panel changed, saved with the rest a moment later
    public void NoteChange() => Touch();

    // called from panel updates since this component doesnt run with the dash closed and room changes must still save
    public void TickSave()
    {
        if (_saveAt >= 0 && World != null && World.Time.TotalTime >= _saveAt)
            Flush();
    }

    public void Flush()
    {
        _saveAt = -1;
        if (!PersistLayout || _dash == null)
            return;
        var value = Serialize();
        if (value != _lastSaved)
        {
            _lastSaved = value;
            Lumora.Core.Settings.WriteValue(LayoutKey, value);
        }
        var panels = SerializePanels();
        if (panels != _lastPanels)
        {
            _lastPanels = panels;
            Lumora.Core.Settings.WriteValue(PanelsKey, panels);
        }
    }
}
