// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Localization;
using Lumora.Core.WorldBrowsing;

namespace Lumora.Core.Components.UI.Worlds;

// a world's live sessions, one row each, friends first then room then busiest. counts move in place every update, the
// order only changes when a session comes or goes or the person asks for a fresh look, a row never jumps under a press
internal sealed class SessionList
{
    private static readonly LocaleText Empty = "Worlds.Sessions.None".AsLocale("Nobody is in this world right now.");

    public readonly Slot Root;
    public Action<LiveSession>? Pressed;

    private readonly BrowserParts _parts;
    private readonly PeoplePictureCache _faces;
    private readonly Slot _emptySlot;
    private readonly Dictionary<string, SessionRow> _rows = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _order = new();
    private bool _resort = true;

    public SessionList(BrowserParts parts, Slot parent, PeoplePictureCache faces)
    {
        _parts = parts;
        _faces = faces;
        Root = parent.AddSlot("Sessions");
        Root.AttachComponent<RectTransform>();
        BrowserParts.Height(Root, SessionRow.Height);
        var column = Root.AttachComponent<VerticalLayout>();
        column.Spacing.Value = DashTheme.Gap;
        column.StretchWidth.Value = true;
        column.StretchHeight.Value = false;

        _emptySlot = Root.AddSlot("Empty");
        _emptySlot.AttachComponent<RectTransform>();
        BrowserParts.Height(_emptySlot, 40f);
        LocaleTextRegistry.Bind(parts.Label(_emptySlot, Empty.Resolve(), DashTheme.FontBody, DashTheme.TextMuted, BrowserParts.Weight.Regular), Empty);
    }

    public int Count => _order.Count;

    public IReadOnlyList<string> Order => _order;

    public SessionRow? Row(string sessionId) => _rows.TryGetValue(sessionId, out var row) ? row : null;

    public void SetActive(bool active) => BrowserParts.SetActive(Root, active);

    // next Apply sorts again
    public void Resort() => _resort = true;

    public void Clear()
    {
        foreach (var row in _rows.Values)
            row.Destroy();
        _rows.Clear();
        _order.Clear();
        _resort = true;
    }

    public static int Rank(LiveSession a, LiveSession b)
    {
        int friends = b.Friends.Count.CompareTo(a.Friends.Count);
        if (friends != 0)
            return friends;
        int room = b.HasSpace.CompareTo(a.HasSpace);
        if (room != 0)
            return room;
        int busy = b.People.CompareTo(a.People);
        return busy != 0 ? busy : string.Compare(a.SessionId, b.SessionId, StringComparison.Ordinal);
    }

    // true when rows came, went or moved, the caller re-lays the page then
    public bool Apply(IReadOnlyList<LiveSession> sessions, Func<LiveSession, JoinBlock> block, Func<LiveSession, IReadOnlyList<string>> names,
        int landed)
    {
        bool structural = false;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < sessions.Count; i++)
            seen.Add(sessions[i].SessionId);
        for (int i = _order.Count - 1; i >= 0; i--)
        {
            if (seen.Contains(_order[i]))
                continue;
            if (_rows.TryGetValue(_order[i], out var gone))
            {
                gone.Destroy();
                _rows.Remove(_order[i]);
            }
            _order.RemoveAt(i);
            structural = true;
            _resort = true;
        }
        foreach (var session in sessions)
        {
            if (_rows.ContainsKey(session.SessionId))
                continue;
            var row = new SessionRow(_parts, Root, _faces);
            row.Pressed = s => Pressed?.Invoke(s);
            _rows[session.SessionId] = row;
            _order.Add(session.SessionId);
            structural = true;
            _resort = true;
        }

        var byId = new Dictionary<string, LiveSession>(StringComparer.OrdinalIgnoreCase);
        foreach (var session in sessions)
            byId[session.SessionId] = session;
        if (_resort)
        {
            _resort = false;
            var sorted = new List<LiveSession>(sessions);
            sorted.Sort(Rank);
            var next = new List<string>(sorted.Count);
            foreach (var session in sorted)
                next.Add(session.SessionId);
            for (int i = 0; i < next.Count; i++)
            {
                if (i >= _order.Count || !string.Equals(_order[i], next[i], StringComparison.OrdinalIgnoreCase))
                {
                    structural = true;
                    break;
                }
            }
            _order.Clear();
            _order.AddRange(next);
            for (int i = 0; i < _order.Count; i++)
            {
                var row = _rows[_order[i]];
                if (row.Root.SiblingIndex != i + 1)
                    row.Root.InsertAtIndex(i + 1);
            }
        }

        foreach (var id in _order)
        {
            var session = byId[id];
            bool waiting = JoinFlow.IsWaitingFor(id);
            var current = JoinFlow.Current;
            var urls = session.Entry.AllJoinUrls;
            bool joining = current != null && urls.Count > 0 && current.Address == urls[0];
            _rows[id].Apply(session, block(session), waiting, joining, names(session), _faces, landed);
        }

        BrowserParts.SetActive(_emptySlot, _order.Count == 0);
        float height = _order.Count == 0 ? 40f : _order.Count * SessionRow.Height + (_order.Count - 1) * DashTheme.Gap;
        var element = Root.GetComponent<LayoutElement>();
        if (element != null)
        {
            BrowserParts.SetFloat(element.MinHeight, height);
            BrowserParts.SetFloat(element.PreferredHeight, height);
        }
        return structural;
    }
}
