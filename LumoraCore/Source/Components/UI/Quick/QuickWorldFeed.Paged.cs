// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Lumora.Core.WorldBrowsing;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

internal sealed partial class QuickWorldFeed
{
    private sealed class Paged
    {
        private readonly QuickWorldFeed _feed;
        private readonly Func<int, Task<WorldPage>> _ask;
        private readonly HashSet<string> _ids = new(StringComparer.Ordinal);
        private int _next = 1;
        private int _ticket;
        private long _askedAt = long.MinValue / 2;
        private bool _end;

        public readonly List<PublishedWorldInfo> Worlds = new();
        public bool Asking { get; private set; }
        public bool Answered { get; private set; }
        public string? Error { get; private set; }
        public long Total { get; private set; }
        public bool More => Answered && !_end;
        public bool Ailing => Error != null && !Answered && !Asking;

        public Paged(QuickWorldFeed feed, Func<int, Task<WorldPage>> ask)
        {
            _feed = feed;
            _ask = ask;
        }

        // asks for the first page unless a fresh one is here, true = the list starts over
        public bool Want()
        {
            long age = Clock.ElapsedMilliseconds - _askedAt;
            if (Asking || (Answered && age < StaleMs) || (Error != null && age < RetryMs))
                return false;
            First();
            return true;
        }

        public void First()
        {
            _next = 1;
            Ask(fresh: true);
        }

        public void Further()
        {
            if (!Asking && More && (Error == null || Clock.ElapsedMilliseconds - _askedAt >= RetryMs))
                Ask(fresh: false);
        }

        public void Forget()
        {
            _ticket++;
            Asking = false;
            Answered = false;
            Error = null;
            Total = 0;
            _end = false;
            _next = 1;
            _askedAt = long.MinValue / 2;
            Worlds.Clear();
            _ids.Clear();
        }

        private void Ask(bool fresh)
        {
            Asking = true;
            _askedAt = Clock.ElapsedMilliseconds;
            int ticket = ++_ticket;
            _ = _feed.Land(_ask(_next), page => ticket == _ticket, page => Take(page, fresh));
        }

        private void Take(WorldPage page, bool fresh)
        {
            Asking = false;
            Error = page.Error;
            if (page.Error != null)
                return;
            if (fresh)
            {
                Worlds.Clear();
                _ids.Clear();
            }
            Answered = true;
            Total = page.Total;
            // the order can shift between two pages and then the same world comes back twice - xlinka
            foreach (var world in page.Items)
            {
                if (_ids.Add(world.Id))
                    Worlds.Add(world);
            }
            _end = page.Items.Count == 0 || (long)_next * PageSize >= page.Total;
            _next++;
        }
    }
}
