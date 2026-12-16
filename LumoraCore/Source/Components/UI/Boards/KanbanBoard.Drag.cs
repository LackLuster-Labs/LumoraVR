// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI.Boards;

// the claim sits on the card itself, so when two people grab one the host lets one win and the other
// card goes back - xlinka
public sealed partial class KanbanBoard
{
    private const float EdgeRoom = 42f;
    private const float EdgeSpeed = 620f;
    private const float TurnAfter = 0.55f;
    private const double TellEvery = 0.08;
    private const int HandOver = 12;

    private sealed class Ghost
    {
        public Slot Slot = null!;
        public CardFace Face = null!;
        public float2 At;
        public bool Placed;
    }

    private readonly Dictionary<string, Ghost> _others = new(StringComparer.Ordinal);
    private readonly List<string> _ghostGone = new();
    private BoardDragCatcher? _catcher;
    private Slot? _dragLayer;
    private Ghost? _mine;
    private KanbanCard? _card;
    private float2 _pointer;
    private float2 _hold;
    private float _cardHeight;
    private string _toColumn = string.Empty;
    private int _toIndex = -1;
    private float _edgeTime;
    private double _nextTell;
    private bool _handed;
    private int _waits;

    internal string DropColumn => _card != null ? _toColumn : string.Empty;

    internal bool Dragging => _card != null;

    internal int GhostsOfOthers => _others.Count;

    // the row has to stand until the catcher has the press, put it away any earlier and it takes the bloody
    // press with it - xlinka
    private bool InHand(KanbanCard card) => _handed && ReferenceEquals(card, _card);

    private void BuildDrag(Slot content)
    {
        _dragLayer = SettingsUI.Fill(content, "InHand");
        var over = SettingsUI.Fill(content, "Catcher");
        _catcher = over.AttachComponent<BoardDragCatcher>();
        _catcher.Moved = context =>
        {
            _pointer = context.LocalPoint;
            if (_handed || _card == null)
                return;
            _handed = true;
            Dirty();
        };
        _catcher.Dropped = context =>
        {
            _pointer = context.LocalPoint;
            Drop();
        };
        // only switched off, never hidden, or it has no size yet when the press comes to it
        _catcher.Interactable.Value = false;
    }

    private Ghost MakeGhost(KanbanCard card)
    {
        float width = CardWidth;
        var slot = BoardParts.Box(_dragLayer!, "Card", 0f, 0f, width, CardHeight(card, width));
        slot.AttachComponent<DrawBatchRoot>().OverlayLevel = 3;
        SettingsUI.Panel(slot, DashTheme.Panel, color.Transparent, DashTheme.RadiusControl);
        var ghost = new Ghost { Slot = slot, Face = new CardFace(this, SettingsUI.Fill(slot, "Face")) };
        ghost.Face.Show(card, lit: true, open: true, faint: false);
        return ghost;
    }

    private float CardWidth
    {
        get
        {
            foreach (var view in _views.Values)
            {
                if (view.Cards.View.ArrangedRect.width > 0f)
                    return view.Cards.View.ArrangedRect.width;
            }
            return LeastColumn - ColumnPad * 2f;
        }
    }

    // from the boards top left with y down, the space HeldAt syncs in
    private float2 FromCorner(in float2 point) => new(point.x + _size.x * 0.5f, _size.y * 0.5f - point.y);

    private void PlaceGhost(Ghost ghost, float2 corner)
    {
        var rect = SettingsUI.Rect(ghost.Slot);
        var size = rect.OffsetMax.Value - rect.OffsetMin.Value;
        SettingsUI.Place(ghost.Slot, System.Math.Clamp(corner.x, 0f, MathF.Max(0f, _size.x - size.x)),
            System.Math.Clamp(corner.y, 0f, MathF.Max(0f, _size.y - size.y)), size.x, size.y);
    }

    internal bool Pick(KanbanCard card, CardRow row, in UIInteractionContext context, in float2 from)
    {
        if (_card != null || _catcher == null || !Allowed())
            return false;
        if (HeldByOther(card) is { } other)
        {
            TellMoving(card, other);
            return false;
        }
        _card = card;
        _pointer = context.LocalPoint;
        var rect = row.Rect.ArrangedRect;
        // where on the card it was taken, so it doesnt jump under the pointer
        var start = context.PointIn(row.Slot) - context.LocalPoint + from;
        _hold = new float2(System.Math.Clamp(start.x - rect.xMin, 0f, rect.width), System.Math.Clamp(rect.yMax - start.y, 0f, rect.height));
        _cardHeight = rect.height;
        _toColumn = ColumnOf(card);
        _toIndex = CardsIn(_toColumn).IndexOf(card);
        _edgeTime = 0f;
        _nextTell = 0.0;
        _handed = false;
        _waits = 0;
        var me = World!.LocalUser!;
        Mark(card, () => card.HeldBy.Target = me);
        _mine = MakeGhost(card);
        _catcher.Interactable.Value = true;
        Dirty();
        return true;
    }

    private void TellMoving(KanbanCard card, User other)
        => ToolNotice.Say(World, BoardWords.Title(card), BoardLocale.IsMoving(other.UserName.Value ?? string.Empty).Resolve());

    private void EndDrag()
    {
        Drop(_mine);
        _mine = null;
        foreach (var view in _views.Values)
            view.Cards.OpenGap(-1, 0f);
        if (_catcher is { IsDestroyed: false })
            _catcher.Interactable.Value = false;
        if (_card is { IsDestroyed: false } card)
        {
            var me = World?.LocalUser;
            Mark(card, () =>
            {
                if (ReferenceEquals(card.HeldBy.Target, me))
                    card.HeldBy.Target = null!;
            });
        }
        _card = null;
        _toIndex = -1;
        _toColumn = string.Empty;
        foreach (var other in _others.Values)
            Drop(other);
        _others.Clear();
        Dirty();
    }

    private static void Drop(Ghost? ghost)
    {
        if (ghost?.Slot is { IsDestroyed: false } slot)
            slot.Destroy();
    }

    private void Drop()
    {
        if (_card is not { } card)
            return;
        Aim();
        string column = _toColumn;
        int index = _toIndex;
        if (!card.IsDestroyed && HeldByOther(card) == null && index >= 0)
            Put(card, column, index);
        EndDrag();
    }

    // off every column counts as nowhere, let go there and the card goes back
    private void Aim()
    {
        string column = string.Empty;
        int index = -1;
        foreach (var view in _views.Values)
        {
            if (!view.Slot.GetComponent<RectTransform>()!.ArrangedRect.Contains(_pointer))
                continue;
            column = view.Key;
            index = view.Cards.PlaceAt(_pointer);
        }
        if (column == _toColumn && index == _toIndex)
            return;
        _toColumn = column;
        _toIndex = index;
        Dirty();
    }

    private void TickDrag()
    {
        ShowOthers();
        if (_card is not { } card)
            return;
        if (card.IsDestroyed || HeldByOther(card) != null || !MayWrite)
        {
            if (!card.IsDestroyed && HeldByOther(card) is { } other)
                TellMoving(card, other);
            EndDrag();
            return;
        }
        // let go before the catcher ever got the press
        if (!_handed && ++_waits > HandOver)
        {
            EndDrag();
            return;
        }
        Aim();
        foreach (var view in _views.Values)
            view.Cards.OpenGap(_handed && view.Key == _toColumn ? _toIndex : -1, _cardHeight);
        var corner = FromCorner(_pointer) - _hold;
        PlaceGhost(_mine!, corner);

        float delta = World!.Time.Delta;
        if (_views.TryGetValue(_toColumn, out var over))
        {
            var rows = over.Cards.View.ArrangedRect;
            if (_pointer.y > rows.yMax - EdgeRoom)
                over.Cards.ScrollBy(-EdgeSpeed * delta * Near(_pointer.y - (rows.yMax - EdgeRoom)));
            else if (_pointer.y < rows.yMin + EdgeRoom)
                over.Cards.ScrollBy(EdgeSpeed * delta * Near(rows.yMin + EdgeRoom - _pointer.y));
        }
        float x = _pointer.x + _size.x * 0.5f;
        float right = _size.x - (_wide && _open.Length > 0 ? PageWidth + BoardParts.Gap : 0f);
        int turn = x < BoardParts.Pad + EdgeRoom && _first > 0 ? -1
            : x > right - BoardParts.Pad - EdgeRoom && x < right && _first + _shown < _columns.Count ? 1 : 0;
        _edgeTime = turn == 0 ? 0f : _edgeTime + delta;
        if (_edgeTime >= TurnAfter)
        {
            _edgeTime = 0f;
            Turn(turn);
        }

        double now = World.Time.TotalTime;
        if (now < _nextTell)
            return;
        _nextTell = now + TellEvery;
        if ((card.HeldAt.Value - corner).Length > 2f)
            Mark(card, () => card.HeldAt.Value = corner);
    }

    private static float Near(float into) => System.Math.Clamp(into / EdgeRoom, 0.15f, 1f);

    private void ShowOthers()
    {
        _ghostGone.Clear();
        _ghostGone.AddRange(_others.Keys);
        foreach (var card in All<KanbanCard>())
        {
            if (HeldByOther(card) == null)
                continue;
            string key = card.Key.Value;
            var at = card.HeldAt.Value;
            // zero means its position hasnt synced yet, skip it or a ghost sits in the corner of the board for no bloody reason
            if (at == float2.Zero)
                continue;
            _ghostGone.Remove(key);
            if (!_others.TryGetValue(key, out var ghost))
                _others[key] = ghost = MakeGhost(card);
            ghost.At = ghost.Placed ? float2.Lerp(ghost.At, at, 1f - MathF.Exp(-14f * World!.Time.Delta)) : at;
            ghost.Placed = true;
            PlaceGhost(ghost, ghost.At);
        }
        foreach (string key in _ghostGone)
        {
            Drop(_others[key]);
            _others.Remove(key);
        }
    }
}
