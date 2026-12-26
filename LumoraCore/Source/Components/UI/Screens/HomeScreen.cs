// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Components.Import;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Networking.Session;
using Lumora.Core.Templates;

namespace Lumora.Core.Components.UI;

[ComponentCategory("Hidden")]
public sealed class HomeScreen : WidgetScreen, IDashboardKeyInput
{
    // about this many units per cell, the count stretches with the desk so a hand-placed widget lands near where it was dropped
    private const float TargetPitch = 14f;
    private const float CellSpacing = 6f;
    private const float UsersOnlineHeight = 62f;

    public const string DeskKey = "Dash.Desk.Layout";
    private const string DeskVersion = "3";
    private const float DeskSaveInterval = 1f;

    private float2 _pitch = new(TargetPitch, TargetPitch);
    private bool _persistDesk;
    private string? _deskSaved;
    private float _deskClock;
    private int _columns;
    private int _rows;
    private bool _floorStacked;
    private bool _seatStacked;
    private bool _poseStacked;
    private bool _nameplatesStacked;
    private bool _calibrationStacked;
    private bool _floorEditing;
    private WidgetGrid? _grid;
    private float2 _gridDesk;

    private AccountWidgetPreset? _account;

    // re-find, dropping the tile back builds a new preset so one cached at build time goes stale
    // key routing is per dash screen so a popped out card gets no typed input -xlinka
    private AccountWidgetPreset? Account
    {
        get
        {
            if (_account != null && !_account.IsDestroyed)
                return _account;
            _account = _dashboard?.TopBar?.Account ?? Slot.GetComponentInChildren<AccountWidgetPreset>();
            return _account != null && !_account.IsDestroyed ? _account : null;
        }
    }

    protected override void BuildContent(UIBuilder builder)
    {
        ResolveDashboard();

        var root = builder.Current;
        _ = root.GetComponent<RectTransform>() ?? root.AttachComponent<RectTransform>();

        var desk = _dashboard?.DeskRect ?? new Rect(0f, 0f, 1174f, 638f);
        _columns = System.Math.Max(24, (int)MathF.Round((desk.width + CellSpacing) / TargetPitch));
        _rows = System.Math.Max(16, (int)MathF.Round((desk.height + CellSpacing) / TargetPitch));
        _pitch = new float2((desk.width + CellSpacing) / _columns, (desk.height + CellSpacing) / _rows);

        var grid = root.AttachComponent<WidgetGrid>();
        _grid = grid;
        _gridDesk = desk.Size;
        grid.FixedColumns.Value = _columns;
        grid.FixedRows.Value = _rows;
        grid.Spacing.Value = new float2(CellSpacing, CellSpacing);
        grid.Padding.Value = float2.Zero;
        grid.PlacedStyler = preset => _dashboard?.StyleDroppedWidget(preset);

        int column = Cells(Dashboard.GadgetColumnWidth, _pitch.x);
        int left = _columns - column;
        int tray = Cells(PoppedOutWidgetPreset.HeightFor(0), _pitch.y);
        int online = Cells(UsersOnlineHeight, _pitch.y);
        int seated = Cells(SeatedModeWidgetPreset.CardHeight, _pitch.y);
        int pose = Cells(PoseModeWidgetPreset.CardHeight, _pitch.y);
        int nameplates = Cells(NameplatesWidgetPreset.CardHeight, _pitch.y);
        int calibration = Cells(BodyCalibrationWidgetPreset.CardHeight, _pitch.y);

        Place<PoppedOutWidgetPreset>(root, "PoppedOut", left, _rows - tray, column, tray);
        Place<DirectoryWidgetPreset>(root, "UsersOnline", left, _rows - tray - online, column, online);
        Place<SeatedModeWidgetPreset>(root, "SeatedMode", left, _rows - tray - online - seated, column, seated);
        Place<PoseModeWidgetPreset>(root, "PoseMode", left, _rows - tray - online - seated - pose, column, pose);
        Place<NameplatesWidgetPreset>(root, "Nameplates", left, _rows - tray - online - seated - pose - nameplates, column, nameplates);
        Place<BodyCalibrationWidgetPreset>(root, "BodyCalibration", left, _rows - tray - online - seated - pose - nameplates - calibration, column, calibration);
        _floorStacked = true;
        _seatStacked = true;
        _poseStacked = true;
        var cards = DeskCards();
        var poseCard = cards.Find(card => card.Slot.Name.Value == "PoseMode")!;
        var namesCard = cards.Find(card => card.Slot.Name.Value == "Nameplates")!;
        var calibrationCard = cards.Find(card => card.Slot.Name.Value == "BodyCalibration")!;
        _nameplatesStacked = SettleNewcomer(namesCard, poseCard, cards, calibrationCard);
        _calibrationStacked = SettleNewcomer(calibrationCard, namesCard, cards);
    }

    // desk resized, the dash follows its window. cell counts follow the desk so cells dont stretch
    // widgets against the right or bottom edge move with it, the column stays a column and the strip stays on the floor
    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        if (_grid == null || _grid.IsDestroyed || _dashboard == null)
            return;
        if (_persistDesk)
        {
            _deskClock += World?.Time.Delta ?? 0f;
            if (_deskClock >= DeskSaveInterval)
            {
                _deskClock = 0f;
                SaveDesk();
            }
        }
        StackFloor();
        var desk = _dashboard.DeskRect;
        if (MathF.Abs(desk.width - _gridDesk.x) < 1f && MathF.Abs(desk.height - _gridDesk.y) < 1f)
            return;
        _gridDesk = desk.Size;
        int columns = System.Math.Max(24, (int)MathF.Round((desk.width + CellSpacing) / TargetPitch));
        int rows = System.Math.Max(16, (int)MathF.Round((desk.height + CellSpacing) / TargetPitch));
        int dc = columns - _columns;
        int dr = rows - _rows;
        if (dc == 0 && dr == 0)
            return;
        // Users online sitting on the tray moves with it, or the tray lands on it and the grid shoves it to the first
        // free spot
        // seated mode on top of Users online rides along the same way
        var online = DeskWidget("UsersOnline");
        var riding = _floorStacked ? online : null;
        bool onlineMoves = online != null && (riding != null || online.GridY.Value + online.GridHeight.Value >= _rows - 1);
        var seat = _seatStacked && onlineMoves ? DeskWidget("SeatedMode") : null;
        var pose = _poseStacked && seat != null ? DeskWidget("PoseMode") : null;
        var nameplates = _nameplatesStacked && pose != null ? DeskWidget("Nameplates") : null;
        var calibration = _calibrationStacked && nameplates != null ? DeskWidget("BodyCalibration") : null;
        foreach (var widget in _grid.Slot.GetComponentsInChildren<Widget>(false))
        {
            if (dc != 0 && widget.GridX.Value + widget.GridWidth.Value >= _columns - 1)
                widget.GridX.Value = System.Math.Clamp(widget.GridX.Value + dc, 0, System.Math.Max(0, columns - widget.GridWidth.Value));
            if (dr != 0 && (widget.GridY.Value + widget.GridHeight.Value >= _rows - 1 || ReferenceEquals(widget, riding)
                || ReferenceEquals(widget, seat) || ReferenceEquals(widget, pose)
                || ReferenceEquals(widget, nameplates) || ReferenceEquals(widget, calibration)))
                widget.GridY.Value = System.Math.Clamp(widget.GridY.Value + dr, 0, System.Math.Max(0, rows - widget.GridHeight.Value));
        }
        _columns = columns;
        _rows = rows;
        _pitch = new float2((desk.width + CellSpacing) / columns, (desk.height + CellSpacing) / rows);
        _grid.FixedColumns.Value = columns;
        _grid.FixedRows.Value = rows;
        _grid.InvalidateArrange();
    }

    // THE FLOOR -xlinka
    private void StackFloor()
    {
        var tray = DeskWidget("PoppedOut");
        var online = DeskWidget("UsersOnline");
        var seat = DeskWidget("SeatedMode");
        var pose = DeskWidget("PoseMode");
        var nameplates = DeskWidget("Nameplates");
        var calibration = DeskWidget("BodyCalibration");
        if (online == null || (tray == null && seat == null))
            return;
        if (WidgetPanel.EditMode)
        {
            _floorEditing = true;
            return;
        }
        if (_floorEditing)
        {
            _floorEditing = false;
            if (tray != null)
                _floorStacked = Stacked(tray, online);
            if (seat != null)
                _seatStacked = Stacked(online, seat);
            if (seat != null && pose != null)
                _poseStacked = Stacked(seat, pose);
            if (pose != null && nameplates != null)
                _nameplatesStacked = Stacked(pose, nameplates);
            if (nameplates != null && calibration != null)
                _calibrationStacked = Stacked(nameplates, calibration);
        }
        if (_floorStacked && tray != null)
            StandOn(online, tray);
        if (_seatStacked && seat != null)
            StandOn(seat, online);
        if (_poseStacked && seat != null && pose != null)
            StandOn(pose, seat);
        if (_nameplatesStacked && pose != null && nameplates != null)
            StandOn(nameplates, pose);
        if (_calibrationStacked && nameplates != null && calibration != null)
            StandOn(calibration, nameplates);
    }

    private static void StandOn(Widget upper, Widget lower)
    {
        int y = lower.GridY.Value - upper.GridHeight.Value;
        if (y < 0)
            return;
        if (upper.GridY.Value != y)
            upper.GridY.Value = y;
        if (upper.GridX.Value != lower.GridX.Value)
            upper.GridX.Value = lower.GridX.Value;
    }

    private static bool Stacked(Widget lower, Widget upper)
        => Stacked(lower.GridX.Value, lower.GridY.Value, upper.GridX.Value, upper.GridY.Value, upper.GridHeight.Value);

    private static bool Stacked(int lowerX, int lowerY, int upperX, int upperY, int upperHeight)
        => lowerX == upperX && upperY + upperHeight == lowerY;

    private Widget? DeskWidget(string name)
    {
        foreach (var child in _grid!.Slot.Children)
        {
            if (!child.IsDestroyed && child.Name.Value == name)
                return child.GetComponent<Widget>();
        }
        return null;
    }

    // THE DESK, KEPT
    // per machine in cells version|columns,rows|name=x,y,w,h|... an older version is left alone
    // a restore that would land on another widget leaves the whole desk as built -xlinka

    public void RestoreDesk(bool persist)
    {
        _persistDesk = persist;
        if (!persist || _grid == null || _grid.IsDestroyed)
            return;
        string saved = Lumora.Core.Settings.ReadValue(DeskKey, string.Empty) ?? string.Empty;
        if (saved.Length > 0 && ApplyDesk(saved))
        {
            _deskSaved = DeskSignature();
            DeskCard? tray = null, online = null, seat = null, pose = null, nameplates = null, calibration = null;
            var cards = DeskCards();
            foreach (var card in cards)
            {
                if (card.Slot.Name.Value == "PoppedOut") tray = card;
                else if (card.Slot.Name.Value == "UsersOnline") online = card;
                else if (card.Slot.Name.Value == "SeatedMode") seat = card;
                else if (card.Slot.Name.Value == "PoseMode") pose = card;
                else if (card.Slot.Name.Value == "Nameplates") nameplates = card;
                else if (card.Slot.Name.Value == "BodyCalibration") calibration = card;
            }
            if (tray != null && online != null)
            {
                var t = tray.Cells;
                var o = online.Cells;
                _floorStacked = Stacked(t.X, t.Y, o.X, o.Y, o.H);
            }
            if (online != null && seat != null && saved.Contains("|SeatedMode=", StringComparison.Ordinal))
            {
                var o = online.Cells;
                var s = seat.Cells;
                _seatStacked = Stacked(o.X, o.Y, s.X, s.Y, s.H);
            }
            if (seat != null && pose != null)
            {
                var s = seat.Cells;
                var p = pose.Cells;
                if (saved.Contains("|PoseMode=", StringComparison.Ordinal))
                    _poseStacked = Stacked(s.X, s.Y, p.X, p.Y, p.H);
                else
                {
                    _poseStacked = SettleNewcomer(pose, seat, cards,
                        saved.Contains("|Nameplates=", StringComparison.Ordinal) ? null : nameplates,
                        saved.Contains("|BodyCalibration=", StringComparison.Ordinal) ? null : calibration);
                    // the next save keeps it -xlinka
                    _deskSaved = null;
                }
            }
            if (pose != null && nameplates != null)
                _nameplatesStacked = RestoreUpperCard(nameplates, pose, cards, saved,
                    saved.Contains("|BodyCalibration=", StringComparison.Ordinal) ? null : calibration);
            if (nameplates != null && calibration != null)
                _calibrationStacked = RestoreUpperCard(calibration, nameplates, cards, saved);
        }
    }

    private bool RestoreUpperCard(DeskCard card, DeskCard under, List<DeskCard> cards, string saved, params DeskCard?[] unplaced)
    {
        if (!saved.Contains("|" + card.Slot.Name.Value + "=", StringComparison.Ordinal))
        {
            _deskSaved = null;
            return SettleNewcomer(card, under, cards, unplaced);
        }
        var upper = card.Cells;
        var lower = under.Cells;
        return Stacked(lower.X, lower.Y, upper.X, upper.Y, upper.H);
    }

    // a desk kept from before a widget existed. it goes on top of seated mode when that's free, else the nearest free
    // spot in that column, else anywhere free, never over something already placed -xlinka
    private bool SettleNewcomer(DeskCard card, DeskCard under, List<DeskCard> cards, params DeskCard?[] unplaced)
    {
        var (_, _, w, h) = card.Cells;
        var u = under.Cells;
        var taken = new List<GridRect>();
        foreach (var other in cards)
        {
            if (ReferenceEquals(other, card) || Array.IndexOf(unplaced, other) >= 0)
                continue;
            var c = other.Cells;
            taken.Add(new GridRect(c.X, c.Y, c.W, c.H));
        }
        bool Free(in GridRect at) => at.Y >= 0 && at.Top <= _rows && at.Right <= _columns
            && !WidgetGridPlacement.IntersectsAny(in at, taken);
        var above = new GridRect(u.X, u.Y - h, w, h);
        if (Free(in above))
        {
            card.Set(above.X, above.Y, above.Width, above.Height);
            _grid?.InvalidateArrange();
            return true;
        }
        GridRect? spot = null;
        for (int step = 1; step <= _rows && spot == null; step++)
        {
            var up = new GridRect(u.X, u.Y - h - step, w, h);
            var down = new GridRect(u.X, u.Y + u.H + step - 1, w, h);
            if (Free(in up))
                spot = up;
            else if (Free(in down))
                spot = down;
        }
        spot ??= WidgetGridPlacement.FindInsertion(u.X, 0, _columns, _rows, new[] { (w, h) }, 1, 1, taken, rowFirst: false);
        if (spot is { } f)
        {
            card.Set(f.X, f.Y, f.Width, f.Height);
            _grid?.InvalidateArrange();
        }
        return false;
    }

    public void SaveDesk()
    {
        if (!_persistDesk || _grid == null || _grid.IsDestroyed)
            return;
        var value = DeskSignature();
        if (value == _deskSaved)
            return;
        _deskSaved = value;
        Lumora.Core.Settings.WriteValue(DeskKey, value);
    }

    // Restore can run in the build frame before Widget exists, so the preset cells hang on till then
    private sealed class DeskCard
    {
        public required Slot Slot;
        public Widget? Widget;
        public WidgetPreset? Preset;

        public (int X, int Y, int W, int H) Cells => Widget != null
            ? (Widget.GridX.Value, Widget.GridY.Value, Widget.GridWidth.Value, Widget.GridHeight.Value)
            : (Preset!.GridX.Value, Preset.GridY.Value, Preset.GridWidth.Value, Preset.GridHeight.Value);

        public void Set(int x, int y, int w, int h)
        {
            if (Preset != null)
            {
                if (Preset.GridX.Value != x) Preset.GridX.Value = x;
                if (Preset.GridY.Value != y) Preset.GridY.Value = y;
                if (Preset.GridWidth.Value != w) Preset.GridWidth.Value = w;
                if (Preset.GridHeight.Value != h) Preset.GridHeight.Value = h;
            }
            if (Widget != null)
            {
                if (Widget.GridX.Value != x) Widget.GridX.Value = x;
                if (Widget.GridY.Value != y) Widget.GridY.Value = y;
                if (Widget.GridWidth.Value != w) Widget.GridWidth.Value = w;
                if (Widget.GridHeight.Value != h) Widget.GridHeight.Value = h;
            }
        }
    }

    private List<DeskCard> DeskCards()
    {
        var cards = new List<DeskCard>();
        if (_grid == null)
            return cards;
        foreach (var child in _grid.Slot.Children)
        {
            if (child.IsDestroyed)
                continue;
            var widget = child.GetComponent<Widget>();
            var preset = child.GetComponent<WidgetPreset>();
            if (widget == null && preset == null)
                continue;
            cards.Add(new DeskCard { Slot = child, Widget = widget, Preset = preset });
        }
        return cards;
    }

    private string DeskSignature()
    {
        var cards = DeskCards();
        cards.Sort((a, b) => string.CompareOrdinal(a.Slot.Name.Value, b.Slot.Name.Value));
        var sb = new System.Text.StringBuilder(DeskVersion + "|");
        sb.Append(_columns).Append(',').Append(_rows);
        var seen = new HashSet<string>();
        foreach (var card in cards)
        {
            string name = card.Slot.Name.Value ?? string.Empty;
            if (name.Length == 0 || name.IndexOfAny(new[] { '|', '=', ',' }) >= 0 || !seen.Add(name))
                continue;
            var (x, y, w, h) = card.Cells;
            sb.Append('|').Append(name).Append('=').Append(x).Append(',').Append(y).Append(',').Append(w).Append(',').Append(h);
        }
        return sb.ToString();
    }

    private bool ApplyDesk(string saved)
    {
        var parts = saved.Split('|');
        if (parts.Length < 2 || parts[0] != DeskVersion)
            return false;
        var dims = parts[1].Split(',');
        if (dims.Length != 2 || !int.TryParse(dims[0], out int savedColumns) || !int.TryParse(dims[1], out int savedRows)
            || savedColumns <= 0 || savedRows <= 0)
            return false;

        var cards = DeskCards();
        var byName = new Dictionary<string, DeskCard>();
        foreach (var card in cards)
            byName.TryAdd(card.Slot.Name.Value ?? string.Empty, card);

        var placed = new Dictionary<DeskCard, (int X, int Y, int W, int H)>();
        var known = new HashSet<DeskCard>();
        foreach (var card in cards)
            placed[card] = card.Cells;
        for (int i = 2; i < parts.Length; i++)
        {
            int eq = parts[i].IndexOf('=');
            if (eq <= 0 || !byName.TryGetValue(parts[i].Substring(0, eq), out var widget))
                continue;
            var f = parts[i].Substring(eq + 1).Split(',');
            if (f.Length != 4 || !int.TryParse(f[0], out int x) || !int.TryParse(f[1], out int y)
                || !int.TryParse(f[2], out int w) || !int.TryParse(f[3], out int h) || w <= 0 || h <= 0)
                continue;
            if (x + w >= savedColumns - 1)
                x += _columns - savedColumns;
            if (y + h >= savedRows - 1)
                y += _rows - savedRows;
            w = System.Math.Min(w, _columns);
            h = System.Math.Min(h, _rows);
            x = System.Math.Clamp(x, 0, _columns - w);
            y = System.Math.Clamp(y, 0, _rows - h);
            placed[widget] = (x, y, w, h);
            known.Add(widget);
        }

        var cells = new List<(int X, int Y, int W, int H)>();
        foreach (var pair in placed)
        {
            if (known.Contains(pair.Key))
                cells.Add(pair.Value);
        }
        for (int a = 0; a < cells.Count; a++)
        {
            for (int b = a + 1; b < cells.Count; b++)
            {
                var p = cells[a];
                var q = cells[b];
                if (p.X < q.X + q.W && q.X < p.X + p.W && p.Y < q.Y + q.H && q.Y < p.Y + p.H)
                    return false;
            }
        }
        foreach (var pair in placed)
        {
            var (x, y, w, h) = pair.Value;
            pair.Key.Set(x, y, w, h);
        }
        _grid?.InvalidateArrange();
        return true;
    }

    // n cells span n pitches minus one gap
    private static int Cells(float length, float pitch)
        => System.Math.Max(1, (int)MathF.Round((length + CellSpacing) / pitch));

    private T Place<T>(Slot grid, string name, int x, int y, int width, int height)
        where T : WidgetPreset, new()
    {
        var slot = grid.AddSlot(name);
        // own chunk so a widget repainting on its own clock, directory poll or focused field, only re-meshes itself
        slot.AttachComponent<DrawBatchRoot>();
        var preset = slot.AttachComponent<T>();
        x = System.Math.Clamp(x, 0, _columns - 1);
        y = System.Math.Clamp(y, 0, _rows - 1);
        preset.GridX.Value = x;
        preset.GridY.Value = y;
        preset.GridWidth.Value = System.Math.Clamp(width, 1, _columns - x);
        preset.GridHeight.Value = System.Math.Clamp(height, 1, _rows - y);
        _dashboard?.StyleDroppedWidget(preset);
        return preset;
    }

    // KEY INPUT

    public bool HasFieldFocus => Account?.HasFieldFocus ?? false;
    public string? CopyText => Account?.CopyText;
    public Lumora.Core.Input.KeyboardField FocusedField => Account?.FocusedField ?? default;

    public bool ConsumeChar(char c) => Account?.ConsumeChar(c) ?? false;

    public bool ConsumeBackspace() => Account?.ConsumeBackspace() ?? false;

    public bool ConsumeEnter() => Account?.ConsumeEnter() ?? false;

    public bool ConsumeEscape() => Account?.ConsumeEscape() ?? false;

    public bool ConsumeKey(DashboardKey key) => Account?.ConsumeKey(key) ?? false;

    // modal and backdrop belong to the canvas root so hiding Home must close them explicitly - xlinka
    protected override void OnHide()
    {
        base.OnHide();
        Account?.CloseSignInDialog();
        Account?.CloseFlow();
    }

    public void OpenSignIn()
    {
        // dialog keys route through this screen and only the front screen gets keys
        _dashboard?.Workspace?.FocusDesk();
        Account?.OpenSignInDialog();
    }

    // account window for register, 2FA, email takes keys like the sign-in dialog
    public void MakeRoomForAccount()
    {
        _dashboard?.Workspace?.FocusDesk();
    }
}
