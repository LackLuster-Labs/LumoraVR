// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI.Worlds;

internal sealed class PublishedFeed
{
    public enum Kind { Published, Featured, Mine }

    private const float TextPause = 0.35f;
    private const float RefreshEvery = 45f;
    private const float CountsEvery = 60f;
    private const float RulesRetrySeconds = 30f;
    private const string MatureInclude = "include";

    private readonly Worker _owner;
    private readonly Action _changed;
    private readonly List<PublishedWorldInfo> _items = new();
    private readonly long[] _counts = new long[3];
    private string _wanted = string.Empty;
    private string _asked = "(never)";
    private Kind _kind;
    private string _text = string.Empty;
    private List<string> _tags = new();
    private int _page;
    private int _pageSize = 12;
    private float _wait;
    private float _sinceAsked;
    private float _sinceCounts = CountsEvery;
    private int _ticket;
    private bool _rulesAsked;
    private float _rulesWait;
    private bool _flagCounted;

    public PublishedFeed(Worker owner, Action changed)
    {
        _owner = owner;
        _changed = changed;
    }

    public IReadOnlyList<PublishedWorldInfo> Items => _items;
    public long Total { get; private set; }
    public bool Loading { get; private set; }
    public bool Answered { get; private set; }
    public string? Problem { get; private set; }
    public WorldTagRules? Rules { get; private set; }

    public long CountOf(Kind kind) => _counts[(int)kind];

    // null leaves mature worlds out, same as the service default
    private static string? MatureAsk => AccountEmail.AgeFlag ? MatureInclude : null;

    public PublishedWorldInfo? Find(string id) => _items.FirstOrDefault(w => string.Equals(w.Id, id, StringComparison.Ordinal));

    // textChanged waits for a typing pause
    public void Want(Kind kind, string text, IEnumerable<string> tags, int page, int pageSize, bool textChanged = false)
    {
        if (kind != _kind)
        {
            _items.Clear();
            Total = 0;
            Answered = false;
            Problem = null;
        }
        _kind = kind;
        _text = text;
        _tags = tags.ToList();
        _page = page;
        _pageSize = pageSize;
        string wanted = $"{kind}|{text}|{string.Join(',', _tags)}|{page}|{pageSize}|{AccountEmail.AgeFlag}";
        if (wanted == _wanted)
            return;
        _wanted = wanted;
        _wait = textChanged ? TextPause : 0f;
    }

    // re-fetch the shown list and the rail counts
    public void Refresh()
    {
        _asked = "(again)";
        _wait = 0f;
        _sinceCounts = CountsEvery;
    }

    public void Tick(float delta, bool onShow)
    {
        EnsureRules(delta);
        _sinceCounts += delta;
        if (_flagCounted != AccountEmail.AgeFlag)
        {
            _flagCounted = AccountEmail.AgeFlag;
            _sinceCounts = CountsEvery;
        }
        if (_sinceCounts >= CountsEvery)
        {
            _sinceCounts = 0f;
            AskCounts();
        }
        if (!onShow)
            return;
        _sinceAsked += delta;
        if (_sinceAsked >= RefreshEvery)
            _asked = "(again)";
        if (_wanted.Length == 0 || _wanted == _asked)
            return;
        _wait -= delta;
        if (_wait > 0f)
            return;
        Ask();
    }

    private void EnsureRules(float delta)
    {
        if (_rulesAsked || Engine.Current?.CDNClient is not { } client)
            return;
        _rulesWait -= delta;
        if (_rulesWait > 0f)
            return;
        _rulesAsked = true;
        _owner.StartTask(async () =>
        {
            var read = await client.GetWorldTagRules();
            await WorldContext.ToWorld();
            if (read.Success)
            {
                Rules = read.Data;
                _changed();
            }
            else
            {
                // retrying right away hammers a down service from every open screen as fast as it answers, so wait -xlinka
                _rulesAsked = false;
                _rulesWait = RulesRetrySeconds;
            }
        });
    }

    private void Ask()
    {
        var client = Engine.Current?.CDNClient;
        _asked = _wanted;
        _sinceAsked = 0f;
        if (client == null)
            return;
        if (_kind == Kind.Mine && !client.IsAuthenticated)
        {
            _items.Clear();
            Total = 0;
            Answered = true;
            Problem = null;
            _changed();
            return;
        }
        int ticket = ++_ticket;
        var kind = _kind;
        var text = _text;
        var tags = _tags;
        int page = _page;
        int size = _pageSize;
        Loading = true;
        _owner.StartTask(async () =>
        {
            ApiResponse<PublishedWorldPage> read;
            try
            {
                read = kind == Kind.Mine
                    ? await client.GetMyPublishedWorlds(page + 1, size, groups: true)
                    : await client.SearchPublishedWorlds(new PublishedWorldSearch
                    {
                        Text = text.Length > 0 ? text : null,
                        Required = tags,
                        Featured = kind == Kind.Featured ? true : null,
                        Mature = MatureAsk,
                        Sort = kind == Kind.Featured ? WorldSorts.Updated : WorldSorts.New,
                        Page = page + 1,
                        PageSize = size,
                    });
            }
            catch (Exception ex)
            {
                read = ApiResponse<PublishedWorldPage>.Fail(System.Net.HttpStatusCode.ServiceUnavailable, ex.Message);
            }
            await WorldContext.ToWorld();
            if (ticket != _ticket)
                return;
            Loading = false;
            Answered = true;
            Problem = read.Success ? null : PublishedWorldWords.Problem(read.Error, read.Message);
            if (read.Success && read.Data != null)
            {
                _items.Clear();
                _items.AddRange(read.Data.Items);
                Total = read.Data.Total;
                foreach (var world in _items)
                    PublishedWorldLookup.Remember(world);
                if (text.Length == 0 && tags.Count == 0)
                    _counts[(int)kind] = Total;
            }
            _changed();
        });
    }

    private void AskCounts()
    {
        var client = Engine.Current?.CDNClient;
        if (client == null)
            return;
        _owner.StartTask(async () =>
        {
            var listed = await client.SearchPublishedWorlds(new PublishedWorldSearch { Mature = MatureAsk, PageSize = 1 });
            var featured = await client.SearchPublishedWorlds(new PublishedWorldSearch { Featured = true, Mature = MatureAsk, PageSize = 1 });
            var mine = client.IsAuthenticated ? await client.GetMyPublishedWorlds(1, 1, groups: true) : null;
            await WorldContext.ToWorld();
            if (listed.Success && listed.Data != null)
                _counts[(int)Kind.Published] = listed.Data.Total;
            if (featured.Success && featured.Data != null)
                _counts[(int)Kind.Featured] = featured.Data.Total;
            _counts[(int)Kind.Mine] = mine is { Success: true, Data: not null } ? mine.Data.Total : 0;
            _changed();
        });
    }
}
