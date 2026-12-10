// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;

namespace Lumora.Core.Networking.Session;

public enum EditAskState
{
    // no request, or the last reply has run out
    None,
    Pending,
    Granted,
    Denied,
    // no reply or a yes taken back, short wait before the next request
    Waiting,
}

public interface IEditConsentPrompter
{
    void Show(World world, User asker);

    void Withdraw(World world, User asker);

    void Answered(World world, User owner, EditAskState was, EditAskState state);
}

// only the target writes consent replies with g=grant d=timed denial and w=temporary wait
// grants identify the asking user record and expire when either user leaves - xlinka
public static class SessionEditConsent
{
    public const int AskDepth = 4;
    public const int RecordDepth = 24;
    public const int DeniedSeconds = 180;
    public const int WaitSeconds = 60;
    public const int OpenSeconds = 60;
    // distinct askers waiting on one user at once, past this the rest get held back
    public const int MaxOpenAsks = 3;
    private const int AskGapSeconds = 10;
    private const int PendingSeconds = OpenSeconds + 30;
    private const int MaxRecordChars = RecordDepth * 64;
    private const int MaxAsksChars = AskDepth * 48;

    private static IEditConsentPrompter? s_prompter;

    public static IEditConsentPrompter Prompter
    {
        get => s_prompter ??= new Components.UI.EditConsentDashboardPrompter();
        set => s_prompter = value;
    }

    // fires on the worlds thread when either record changes so edit-permission screens refresh
    public static event Action<World, User>? Changed;

    public static long Now() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    private static ulong IdOf(User user) => user.ReferenceID.RawValue;


    private readonly record struct Reply(char Kind, ulong Id, long Until, int Number);

    private readonly record struct AskLine(int Number, ulong Id, long At);

    private static List<Reply> ReadAnswers(string? text)
    {
        var lines = new List<Reply>();
        if (string.IsNullOrEmpty(text) || text.Length > MaxRecordChars)
            return lines;
        foreach (var raw in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = raw.Split(' ');
            if (parts.Length != 4 || parts[0].Length != 1 || parts[0][0] is not ('g' or 'd' or 'w' or 'v')
                || !ulong.TryParse(parts[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong id) || id == 0
                || !long.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out long until)
                || !int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int number))
                continue;
            lines.Add(new Reply(parts[0][0], id, until, number));
        }
        return lines;
    }

    private static string WriteAnswers(List<Reply> lines)
    {
        var text = new StringBuilder();
        foreach (var line in lines)
            text.Append(line.Kind).Append(' ').Append(line.Id.ToString("X", CultureInfo.InvariantCulture)).Append(' ')
                .Append(line.Until.ToString(CultureInfo.InvariantCulture)).Append(' ')
                .Append(line.Number.ToString(CultureInfo.InvariantCulture)).Append('\n');
        return text.ToString();
    }

    private static List<AskLine> ReadAsks(string? text, out int highest)
    {
        highest = 0;
        var asks = new List<AskLine>();
        if (string.IsNullOrEmpty(text) || text.Length > MaxAsksChars)
            return asks;
        foreach (var raw in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = raw.Split(' ');
            if (parts.Length != 3 || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int number) || number <= 0
                || !ulong.TryParse(parts[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong id) || id == 0
                || !long.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out long at))
                continue;
            asks.Add(new AskLine(number, id, at));
            if (number > highest)
                highest = number;
        }
        return asks;
    }

    // replace parsed consent records atomically because validation reads them from multiple threads - xlinka
    private sealed class Parsed
    {
        public readonly string Text;
        public readonly ulong[] Granted;
        public readonly ulong[] Shown;

        public Parsed(string text, ulong[] granted, ulong[] shown)
        {
            Text = text;
            Granted = granted;
            Shown = shown;
        }
    }

    private sealed class GrantCache
    {
        public volatile Parsed? Last;
    }

    private static readonly ConditionalWeakTable<User, GrantCache> Grants = new();

    private static Parsed? ParsedOf(User owner)
    {
        var text = owner.EditGrants.Value;
        if (string.IsNullOrEmpty(text))
            return null;
        var cache = Grants.GetOrCreateValue(owner);
        var parsed = cache.Last;
        if (parsed == null || !ReferenceEquals(parsed.Text, text))
        {
            var granted = new List<ulong>();
            var shown = new List<ulong>();
            foreach (var line in ReadAnswers(text))
            {
                if (line.Kind == 'g')
                    granted.Add(line.Id);
                else if (line.Kind == 'v')
                    shown.Add(line.Id);
            }
            parsed = new Parsed(text, granted.ToArray(), shown.ToArray());
            cache.Last = parsed;
        }
        return parsed;
    }

    public static bool Allows(User? owner, ulong actorId)
    {
        if (owner == null || owner.IsDestroyed || actorId == 0)
            return false;
        if (ParsedOf(owner) is not { } parsed)
            return false;
        foreach (var id in parsed.Granted)
        {
            if (id == actorId)
                return true;
        }
        return false;
    }

    // LOOKING WITHOUT EDITING
    // a v line names an inspector its owner shows to everyone here, view only. it is never a yes, every edit stays
    // refused, and it goes when that panel does. written by the owner's own machine like every other line - xlinka
    public const int MaxShown = 4;

    public static bool Shows(User? owner, IWorldElement? panel)
    {
        if (owner == null || owner.IsDestroyed || panel == null || panel.IsDestroyed)
            return false;
        ulong panelId = panel.ReferenceID.RawValue;
        if (panelId == 0 || ParsedOf(owner) is not { } parsed)
            return false;
        foreach (var id in parsed.Shown)
        {
            if (id == panelId)
                return true;
        }
        return false;
    }

    // call on the world's own update
    public static bool SetShown(World? world, IWorldElement? panel, bool shown)
    {
        var me = world?.LocalUser;
        if (world == null || me == null || me.IsDestroyed || panel == null || panel.IsDestroyed || panel.World != world
            || world.IsUserspace)
            return false;
        ulong panelId = panel.ReferenceID.RawValue;
        if (panelId == 0)
            return false;
        var lines = ReadAnswers(me.EditGrants.Value);
        lines.RemoveAll(l => l.Kind == 'v' && l.Id == panelId);
        if (shown)
        {
            while (lines.FindAll(l => l.Kind == 'v').Count >= MaxShown)
                lines.RemoveAt(lines.FindIndex(l => l.Kind == 'v'));
            lines.Add(new Reply('v', panelId, 0, 0));
        }
        var text = WriteAnswers(lines);
        if (me.EditGrants.Value != text)
            me.EditGrants.Value = text;
        return true;
    }

    private static bool PanelLives(World world, ulong id)
        => world.ReferenceController?.GetObjectOrNull(new RefID(id)) is { IsDestroyed: false };

    public static bool Allows(User? owner, User? actor) => actor != null && Allows(owner, IdOf(actor));

    public static User? PersonOf(Slot? slot, User? viewer)
    {
        var person = slot?.ActiveUserRoot?.ActiveUser;
        if ((person == null || person.IsDestroyed || ReferenceEquals(person, viewer) || Allows(person, viewer)) && slot?.World is { } world
            && Security.ItemSeals.JudgeInside(slot, Security.ItemSeals.AccountOf(viewer), Security.SealRule.Inspect, out _, out var seal)
                == Security.SealVerdict.Refused && seal != null)
        {
            person = null;
            foreach (var user in world.GetAllUsers())
            {
                if (user != null && !user.IsDestroyed && string.Equals(Security.ItemSeals.AccountOf(user), seal.Owner, StringComparison.Ordinal))
                {
                    person = user;
                    break;
                }
            }
        }
        return person == null || person.IsDestroyed || ReferenceEquals(person, viewer) ? null : person;
    }

    // slot is part of a user without consent for viewer
    public static bool Refuses(Slot? slot, User? viewer)
    {
        var person = PersonOf(slot, viewer);
        if (person == null)
            return false;
        return viewer == null || !Allows(person, viewer);
    }

    // THE ASKER'S SIDE

    // askers state with owner read off both records, same result on every machine
    public static EditAskState StateOf(User? asker, User? owner)
    {
        if (asker == null || owner == null || asker.IsDestroyed || owner.IsDestroyed || ReferenceEquals(asker, owner))
            return EditAskState.None;
        ulong me = IdOf(asker);
        long now = Now();
        Reply? answer = null;
        foreach (var line in ReadAnswers(owner.EditGrants.Value))
        {
            if (line.Id == me && line.Kind != 'v')
                answer = line;
        }
        if (answer is { Kind: 'g' })
            return EditAskState.Granted;
        if (answer is { } held && held.Until > now)
            return held.Kind == 'd' ? EditAskState.Denied : EditAskState.Waiting;

        AskLine? latest = null;
        ulong them = IdOf(owner);
        foreach (var ask in ReadAsks(asker.EditAsks.Value, out _))
        {
            if (ask.Id == them && (latest == null || ask.Number > latest.Value.Number))
                latest = ask;
        }
        if (latest is not { } open || open.Number <= (answer?.Number ?? 0) || now - open.At > PendingSeconds)
            return EditAskState.None;
        // opened while a no or a wait still stood so its never put to this user
        if (answer is { } old && open.At < old.Until)
            return EditAskState.None;
        return EditAskState.Pending;
    }

    public static EditAskState StateOf(World? world, User? owner) => StateOf(world?.LocalUser, owner);

    // seconds until a deny or wait expires, 0 when none
    public static long SecondsLeft(User? asker, User? owner)
    {
        if (asker == null || owner == null)
            return 0;
        ulong me = IdOf(asker);
        long now = Now();
        foreach (var line in ReadAnswers(owner.EditGrants.Value))
        {
            if (line.Id == me && line.Kind != 'g' && line.Until > now)
                return line.Until - now;
        }
        return 0;
    }

    // call on the world's own update
    public static bool Ask(World? world, User? owner)
    {
        var me = world?.LocalUser;
        if (world == null || me == null || owner == null || me.IsDestroyed || owner.IsDestroyed || ReferenceEquals(me, owner)
            || owner.World != world || world.IsUserspace)
            return false;
        if (StateOf(me, owner) != EditAskState.None)
            return false;
        var asks = ReadAsks(me.EditAsks.Value, out int highest);
        asks.Add(new AskLine(highest + 1, IdOf(owner), Now()));
        while (asks.Count > AskDepth)
            asks.RemoveAt(0);
        var text = new StringBuilder();
        foreach (var ask in asks)
            text.Append(ask.Number.ToString(CultureInfo.InvariantCulture)).Append(' ')
                .Append(ask.Id.ToString("X", CultureInfo.InvariantCulture)).Append(' ')
                .Append(ask.At.ToString(CultureInfo.InvariantCulture)).Append('\n');
        me.EditAsks.Value = text.ToString();
        SideOf(world).Known[IdOf(owner)] = EditAskState.Pending;
        return true;
    }


    private sealed class Side
    {
        public readonly Dictionary<ulong, int> LastSeen = new();
        public readonly Dictionary<ulong, long> LastPutAt = new();
        public readonly List<(User Asker, int Number, long Opened)> Open = new();
        public readonly Dictionary<ulong, EditAskState> Known = new();
    }

    private static readonly ConditionalWeakTable<World, Side> Sides = new();

    private static Side SideOf(World world) => Sides.GetValue(world, static _ => new Side());

    public static IReadOnlyList<User> PendingAskers(World? world)
    {
        var list = new List<User>();
        if (world == null || !Sides.TryGetValue(world, out var side))
            return list;
        foreach (var open in side.Open)
            list.Add(open.Asker);
        return list;
    }

    public static List<User> GrantedBy(User? owner)
    {
        var list = new List<User>();
        var world = owner?.World;
        if (owner == null || world == null || owner.IsDestroyed)
            return list;
        foreach (var user in world.GetAllUsers())
        {
            if (user != null && !user.IsDestroyed && !ReferenceEquals(user, owner) && Allows(owner, IdOf(user)))
                list.Add(user);
        }
        return list;
    }

    internal static void AsksChanged(User asker)
    {
        var world = asker?.World;
        if (world == null || world.IsDestroyed || world.IsDisposed || world.IsUserspace)
            return;
        world.RunSynchronously(() =>
        {
            if (asker!.IsDestroyed || world.IsDestroyed)
                return;
            TakeAsks(world, asker);
            Changed?.Invoke(world, asker);
        });
    }

    internal static void GrantsChanged(User owner)
    {
        var world = owner?.World;
        if (world == null || world.IsDestroyed || world.IsDisposed || world.IsUserspace)
            return;
        // revoking a grant also drops the drives and scripts that relied on it
        world.DataModelPermissions?.RightsChanged();
        world.RunSynchronously(() =>
        {
            if (owner!.IsDestroyed || world.IsDestroyed)
                return;
            TellAsker(world, owner);
            Changed?.Invoke(world, owner);
        });
    }

    private static void TakeAsks(World world, User asker)
    {
        var me = world.LocalUser;
        if (me == null || me.IsDestroyed || ReferenceEquals(asker, me))
            return;
        var side = SideOf(world);
        ulong them = IdOf(asker);
        side.LastSeen.TryGetValue(them, out int seen);
        int newest = 0;
        ulong mine = IdOf(me);
        foreach (var ask in ReadAsks(asker.EditAsks.Value, out _))
        {
            if (ask.Number <= seen)
                continue;
            seen = System.Math.Max(seen, ask.Number);
            if (ask.Id == mine)
                newest = System.Math.Max(newest, ask.Number);
        }
        side.LastSeen[them] = seen;
        if (newest > 0)
            Consider(world, me, asker, newest, side);
    }

    private static void Consider(World world, User me, User asker, int number, Side side)
    {
        ulong them = IdOf(asker);
        long now = Now();
        if (Allows(me, them))
            return;
        foreach (var line in ReadAnswers(me.EditGrants.Value))
        {
            if (line.Id == them && line.Kind != 'g' && line.Until > now)
                return;
        }
        foreach (var open in side.Open)
        {
            if (ReferenceEquals(open.Asker, asker))
                return;
        }
        bool tooSoon = side.LastPutAt.TryGetValue(them, out long last) && now - last < AskGapSeconds;
        if (tooSoon || side.Open.Count >= MaxOpenAsks)
        {
            Put(world, me, them, 'w', now + WaitSeconds, number);
            return;
        }
        side.LastPutAt[them] = now;
        side.Open.Add((asker, number, now));
        Prompter.Show(world, asker);
    }

    // call on the world's own update
    public static bool Answer(World? world, User? asker, bool allow, bool remember = false)
    {
        var me = world?.LocalUser;
        if (world == null || me == null || asker == null || asker.IsDestroyed || ReferenceEquals(asker, me) || asker.World != world)
            return false;
        if (remember && (!allow || !RememberedEditConsent.Remember(world, asker)))
            return false;
        if (!allow)
            RememberedEditConsent.Forget(me, asker.AccountId.Value);
        int number = TakeOpen(world, asker);
        if (number == 0)
            number = LatestAskFrom(asker, me);
        Put(world, me, IdOf(asker), allow ? 'g' : 'd', allow ? 0 : Now() + DeniedSeconds, number);
        return true;
    }

    // the owner's own yes without being asked, the same session grant an answered request gives. call on the world's
    // own update - xlinka
    public static bool Grant(World? world, User? grantee)
    {
        var me = world?.LocalUser;
        if (world == null || me == null || grantee == null || me.IsDestroyed || grantee.IsDestroyed || ReferenceEquals(grantee, me)
            || grantee.World != world || world.IsUserspace)
            return false;
        if (Allows(me, IdOf(grantee)))
            return true;
        int number = TakeOpen(world, grantee);
        if (number == 0)
            number = LatestAskFrom(grantee, me);
        Put(world, me, IdOf(grantee), 'g', 0, number);
        return true;
    }

    public static void Unanswered(World? world, User? asker)
    {
        var me = world?.LocalUser;
        if (world == null || me == null || asker == null || ReferenceEquals(asker, me))
            return;
        int number = TakeOpen(world, asker);
        if (number == 0 || asker.IsDestroyed)
            return;
        Put(world, me, IdOf(asker), 'w', Now() + WaitSeconds, number);
    }

    public static bool Revoke(World? world, User? grantee)
    {
        var me = world?.LocalUser;
        if (world == null || me == null || grantee == null || ReferenceEquals(grantee, me) || !Allows(me, IdOf(grantee)))
            return false;
        RememberedEditConsent.Forget(me, grantee.AccountId.Value);
        Put(world, me, IdOf(grantee), 'w', Now() + WaitSeconds, LatestAskFrom(grantee, me));
        return true;
    }

    // sign-out or account switch stops restored grants but keeps the former accounts remembered choices -xlinka
    internal static void RevokeRememberedSession(World world, User grantee)
    {
        var me = world.LocalUser;
        if (me != null && !grantee.IsDestroyed && grantee.World == world && Allows(me, IdOf(grantee)))
            Put(world, me, IdOf(grantee), 'w', Now() + WaitSeconds, LatestAskFrom(grantee, me));
    }

    private static int TakeOpen(World world, User asker)
    {
        if (!Sides.TryGetValue(world, out var side))
            return 0;
        int number = 0;
        for (int i = side.Open.Count - 1; i >= 0; i--)
        {
            if (!ReferenceEquals(side.Open[i].Asker, asker))
                continue;
            number = System.Math.Max(number, side.Open[i].Number);
            side.Open.RemoveAt(i);
        }
        if (number > 0)
            Prompter.Withdraw(world, asker);
        return number;
    }

    private static int LatestAskFrom(User asker, User owner)
    {
        int number = 0;
        ulong them = IdOf(owner);
        foreach (var ask in ReadAsks(asker.EditAsks.Value, out _))
        {
            if (ask.Id == them)
                number = System.Math.Max(number, ask.Number);
        }
        return number;
    }

    private static void Put(World world, User me, ulong id, char kind, long until, int number)
    {
        if (!ReferenceEquals(me, world.LocalUser))
            return;
        long now = Now();
        var present = PresentIds(world);
        var lines = new List<Reply>();
        foreach (var line in ReadAnswers(me.EditGrants.Value))
        {
            if (line.Kind == 'v')
            {
                if (PanelLives(world, line.Id))
                    lines.Add(line);
                continue;
            }
            if (line.Id == id || (line.Kind != 'g' && line.Until <= now) || !present.Contains(line.Id))
                continue;
            lines.Add(line);
        }
        lines.Add(new Reply(kind, id, until, number));
        while (lines.Count > RecordDepth)
        {
            int drop = lines.FindIndex(l => l.Kind is 'd' or 'w');
            if (drop < 0)
                drop = lines.FindIndex(l => l.Kind != 'g');
            lines.RemoveAt(drop >= 0 ? drop : 0);
        }
        var text = WriteAnswers(lines);
        if (me.EditGrants.Value != text)
            me.EditGrants.Value = text;
    }

    private static HashSet<ulong> PresentIds(World world)
    {
        var ids = new HashSet<ulong>();
        foreach (var user in world.GetAllUsers())
        {
            if (user != null && !user.IsDestroyed)
                ids.Add(IdOf(user));
        }
        return ids;
    }

    internal static void Upkeep(World world)
    {
        var me = world.LocalUser;
        if (me == null || me.IsDestroyed || world.IsUserspace)
            return;
        long now = Now();
        var present = PresentIds(world);
        if (Sides.TryGetValue(world, out var side))
        {
            for (int i = side.Open.Count - 1; i >= 0; i--)
            {
                var (asker, _, opened) = side.Open[i];
                if (asker.IsDestroyed || asker.World != world || !present.Contains(IdOf(asker)))
                {
                    side.Open.RemoveAt(i);
                    Prompter.Withdraw(world, asker);
                }
                else if (now - opened > OpenSeconds)
                {
                    Unanswered(world, asker);
                }
            }
        }

        RememberedEditConsent.Apply(world);
        var text = me.EditGrants.Value;
        if (string.IsNullOrEmpty(text))
            return;
        foreach (var line in ReadAnswers(text))
        {
            if (line.Kind == 'v' ? !PanelLives(world, line.Id) : !present.Contains(line.Id) || (line.Kind != 'g' && line.Until <= now))
            {
                var kept = new List<Reply>();
                foreach (var keep in ReadAnswers(text))
                {
                    if (keep.Kind == 'v' ? PanelLives(world, keep.Id) : present.Contains(keep.Id) && (keep.Kind == 'g' || keep.Until > now))
                        kept.Add(keep);
                }
                me.EditGrants.Value = WriteAnswers(kept);
                return;
            }
        }
    }

    private static void TellAsker(World world, User owner)
    {
        var me = world.LocalUser;
        if (me == null || me.IsDestroyed || ReferenceEquals(me, owner))
            return;
        var side = SideOf(world);
        var state = StateOf(me, owner);
        ulong them = IdOf(owner);
        side.Known.TryGetValue(them, out var was);
        side.Known[them] = state;
        if (state == was)
            return;
        bool answered = was == EditAskState.Pending && state is EditAskState.Granted or EditAskState.Denied or EditAskState.Waiting;
        bool lost = was == EditAskState.Granted;
        if (answered || lost || state == EditAskState.Granted)
            Prompter.Answered(world, owner, was, state);
    }
}
