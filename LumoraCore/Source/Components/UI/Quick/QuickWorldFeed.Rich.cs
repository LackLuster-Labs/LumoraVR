// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Lumora.Core.Components.UI.Worlds;
using Lumora.Core.WorldBrowsing;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

internal sealed partial class QuickWorldFeed
{
    private string? _savedPick;

    // null in the simple menu, that only searches by text
    public readonly WorldFilter? Filter;

    // supplies the worlds open on this machine, the feed doesnt know about them
    public Func<List<QuickWorldEntry>>? HereSource;

    public bool Finding => _text.Length > 0 || Filter is { Any: true };

    // null = worlds from every saved list
    public string? SavedPick
    {
        get => _savedPick;
        set
        {
            if (_savedPick == value)
                return;
            _savedPick = value;
            _savedWanted = PageSize;
            _version++;
            AskSaved();
        }
    }

    // saved worlds that were taken down or made private
    public int SavedGone
    {
        get
        {
            int gone = 0;
            foreach (var saved in WorldDirectory.Lists)
            {
                if (_savedPick != null && saved.Id != _savedPick)
                    continue;
                foreach (var id in saved.WorldIds)
                    gone += _savedGone.Contains(id) ? 1 : 0;
            }
            return gone;
        }
    }

    // call when something a list is built from changed and nothing announced it
    public void Touch() => _version++;

    // no typing delay, a filter is a single press
    public void Refilter()
    {
        _found?.Forget();
        _found = null;
        _askTextAt = Finding ? Clock.ElapsedMilliseconds : -1;
        _version++;
    }

    private void WantOwn()
    {
        if (Filter == null || !SignedIn || _text.Length == 0)
            return;
        _mine.Want();
        WorldDirectory.EnsureSaves();
    }

    private Paged Filtered(string text)
    {
        var filter = Filter!;
        if (filter.OnlyOpen)
            return new Paged(this, _ => Task.FromResult(new WorldPage()));
        // every further page needs the seed of the first answer or the shuffle starts over - xlinka
        string? seed = null;
        return new Paged(this, async page =>
        {
            var answer = await WorldDirectory.SearchAsync(filter.Query(text, page, PageSize, seed)).ConfigureAwait(false);
            seed = answer.Seed ?? seed;
            return answer;
        });
    }

    private List<QuickWorldEntry> FoundFiltered()
    {
        var list = new List<QuickWorldEntry>();
        if (!Finding)
            return list;
        var filter = Filter!;
        var sessions = new List<LiveSession>();
        foreach (var session in WorldDirectory.Sessions(filter.Sessions(_text)))
        {
            if (WorldSearch.Passes(session, filter.Show, filter.Mode, filter.Groups))
                sessions.Add(session);
        }
        // your own worlds only match by text, filters are for whats out there
        if (_text.Length > 0 && SignedIn && !filter.Any)
        {
            foreach (var own in Entries(List.Mine))
            {
                if (own.Name.Contains(_text, StringComparison.OrdinalIgnoreCase) || own.Description.Contains(_text, StringComparison.OrdinalIgnoreCase))
                    list.Add(own);
            }
        }
        var known = new HashSet<string>(StringComparer.Ordinal);
        foreach (var own in list)
            known.Add(own.Key);
        IReadOnlyList<PublishedWorldInfo> published = _found?.Worlds ?? (IReadOnlyList<PublishedWorldInfo>)Array.Empty<PublishedWorldInfo>();
        foreach (var result in WorldSearch.Merge(sessions, published, filter.Sort, WorldSearch.LiveOnly(filter.Show, filter.Mode),
            WorldSearch.RecordOnly(filter.Show, filter.LeftOut), firstPage: true))
        {
            if (result.World != null)
            {
                if (known.Contains(result.World.Id))
                    continue;
                list.Add(Live(QuickWorldEntry.FromWorld(WorldDirectory.Peek(result.World.Id) ?? result.World)));
                continue;
            }
            var entry = QuickWorldEntry.FromSession(result.Sessions[0]);
            entry.Attach(result.Sessions);
            list.Add(entry);
        }
        return list;
    }
}
