// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;
using Lumora.Core.Management;

namespace Lumora.Core.Networking.Session;

public enum InviteWay
{
    Open,
    Grant,
    Closed,
}

public enum InviteBar
{
    None,
    NoSession,
    Home,
    SignedOut,
    HostOnly,
    // Friends and members-only worlds, the host and co-hosts
    HostTeam,
    // Friends+ = the host, co-hosts and the hosts friends, since the level is meant to take friends of friends
    HostsFriends,
}

public enum InviteAnswer
{
    Pending,
    Granted,
    Refused,
}

public readonly struct InviteRight
{
    public readonly InviteWay Way;
    public readonly InviteBar Bar;
    // the asker is the host itself, so a grant goes straight onto the book
    public readonly bool ByHost;
    // a world no directory lists, its host lists it hidden before the first invite can name it
    public readonly bool NeedsListing;

    public InviteRight(InviteWay way, InviteBar bar, bool byHost, bool needsListing)
    {
        Way = way;
        Bar = bar;
        ByHost = byHost;
        NeedsListing = needsListing;
    }

    public bool Allowed => Way != InviteWay.Closed;

    public static InviteRight No(InviteBar bar) => new(InviteWay.Closed, bar, false, false);
}

// ByAccountId is the guest who passed AccountId on and cant let them in alone
public readonly record struct WaitingJoin(string AccountId, string ByAccountId, int Number);

// host revalidates every invite and the join gate reads only its book using wall-clock expiry - xlinka
public static class SessionInvites
{
    // matches the services SocialLimits.InviteMinutes so the card and the door run out together
    public const int GrantMinutes = 60;
    public const int AskDepth = 8;
    public const int BookDepth = 64;
    public const int AsksPerUser = 16;
    private const int RefusedSeconds = 120;
    // a no from the host team holds the same person off this long, whichever friend passes them on
    private const int TurnedDownSeconds = 300;
    private const int WaitMinSeconds = 20;
    private const int WaitMaxSeconds = 300;
    public const int WaitsPerUser = 3;
    private const int WaitDepth = 12;
    private const int MaxIdLength = 64;
    private const int MaxRecordChars = BookDepth * (MaxIdLength * 2 + 40);
    // the roles identifier, screens call it Co-host
    public const string CoHostRole = "Admin";
    private const string NoOne = "-";

    // a line in InviteAsks is "number account", an invite. a third word makes it something else, and a reader that
    // doesnt know the word drops the line instead of taking it for an invite
    private const string PassOnWord = "ask";
    private const string LetInWord = "yes";
    private const string TurnDownWord = "no";

    // last word of a line in InviteBook, unknown words get dropped here too. only Granted lets anyone in
    private const char Granted = 'g';
    private const char Refused = 'r';
    private const char Waits = 'w';
    private const char TurnedDown = 'n';

    private sealed class AskerState
    {
        public int LastSeen;
    }

    private static readonly ConditionalWeakTable<User, AskerState> Askers = new();

    public static long Now() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    // RULES

    public static InviteRight RightOf(World? world, User? user)
    {
        if (world == null || world.IsDestroyed || world.IsDisposed || world.IsUserspace || world.Session == null)
            return InviteRight.No(InviteBar.NoSession);
        if (WorldManager.IsLocalHome(world))
            return InviteRight.No(InviteBar.Home);
        if (user == null || user.IsDestroyed || string.IsNullOrEmpty(user.AccountId?.Value))
            return InviteRight.No(InviteBar.SignedOut);

        var config = world.Configuration;
        var level = config?.AccessLevel.Value ?? World.WorldAccessLevel.Private;
        bool host = user.IsHost;
        bool coHost = !host && IsCoHost(world, user);
        switch (level)
        {
            case World.WorldAccessLevel.Anyone:
            case World.WorldAccessLevel.GroupPublic:
            case World.WorldAccessLevel.RegisteredUsers:
                return new InviteRight(InviteWay.Open, InviteBar.None, host, false);
            case World.WorldAccessLevel.Contacts:
            case World.WorldAccessLevel.GroupMembers:
            case World.WorldAccessLevel.GroupPlus:
                return host || coHost ? new InviteRight(InviteWay.Grant, InviteBar.None, host, false) : InviteRight.No(InviteBar.HostTeam);
            case World.WorldAccessLevel.ContactsPlus:
                return host || coHost || IsHostsFriend(world, user)
                    ? new InviteRight(InviteWay.Grant, InviteBar.None, host, false)
                    : InviteRight.No(InviteBar.HostsFriends);
            case World.WorldAccessLevel.LAN:
                return host ? new InviteRight(InviteWay.Open, InviteBar.None, true, true) : InviteRight.No(InviteBar.HostOnly);
            default:
                // Private has a door and the hosts book is the way past it
                return host ? new InviteRight(InviteWay.Grant, InviteBar.None, true, true) : InviteRight.No(InviteBar.HostOnly);
        }
    }

    // friends worlds only. the world can have gone private, hidden or 18+ since the friend asked, that blocks it too
    public static bool MayPassOn(World? world, User? user)
    {
        if (world?.Configuration is not { } config || config.Mature.Value || config.HideFromSessionLists.Value || !config.AllowJoin.Value)
            return false;
        return config.AccessLevel.Value is World.WorldAccessLevel.Contacts or World.WorldAccessLevel.ContactsPlus
            && RightOf(world, user).Bar is InviteBar.HostTeam or InviteBar.HostsFriends;
    }

    public static bool IsHostTeam(World? world, User? user)
        => world != null && user != null && !user.IsDestroyed && !string.IsNullOrEmpty(user.AccountId.Value)
           && (user.IsHost || IsCoHost(world, user));

    // Co-host or a role the host made to act like it
    public static bool IsCoHost(World? world, User? user)
    {
        var permissions = world?.DataModelPermissions;
        var role = user == null || permissions == null ? null : permissions.GetRole(user);
        return role != null && !ReferenceEquals(role, permissions!.HostRole) && ReferenceEquals(role.ActsLike, permissions.AdminRole);
    }

    // on the host its own friends list, on a users own machine that users. a friendship goes both ways
    private static bool IsHostsFriend(World world, User user)
    {
        var social = Engine.Current?.Social;
        if (social == null || !social.IsReady)
            return false;
        if (world.IsAuthority)
            return social.IsFriend(user.AccountId.Value);
        if (!ReferenceEquals(user, world.LocalUser))
            return false;
        var host = HostOf(world);
        return host != null && !string.IsNullOrEmpty(host.AccountId.Value) && social.IsFriend(host.AccountId.Value);
    }

    public static User? HostOf(World? world)
    {
        if (world == null || world.IsDestroyed)
            return null;
        if (world.IsAuthority)
            return world.LocalUser;
        foreach (var user in world.GetAllUsers())
        {
            if (user != null && !user.IsDestroyed && user.IsHost)
                return user;
        }
        return null;
    }

    // THE INVITER'S SIDE

    // adds accountId to this machines request record, returns its number, 0 on failure
    // call on the worlds own update. on the host it goes straight onto the book, granted at once
    public static int Ask(World world, string accountId)
    {
        var user = world?.LocalUser;
        if (world == null || user == null || user.IsDestroyed || !IsId(accountId))
            return 0;
        if (world.IsAuthority)
        {
            Grant(world, accountId, user.AccountId.Value, 0);
            return -1;
        }
        return AddAsk(user, accountId, string.Empty, 0);
    }

    // AnswerFor reads Pending till the host team answers, and for good when the host never shows the ask to anyone
    // call on the worlds own update
    public static int PassOn(World world, string accountId, int seconds)
    {
        var user = world?.LocalUser;
        if (world == null || user == null || user.IsDestroyed || world.IsAuthority || !IsId(accountId) || !MayPassOn(world, user))
            return 0;
        return AddAsk(user, accountId, PassOnWord, System.Math.Clamp(seconds, WaitMinSeconds, WaitMaxSeconds));
    }

    private static int AddAsk(User user, string accountId, string word, int seconds)
    {
        var asks = Parse(user.InviteAsks.Value, out int highest);
        int number = highest + 1;
        asks.Add(new AskLine(number, accountId, word, seconds));
        while (asks.Count > AskDepth)
            asks.RemoveAt(0);
        var text = new StringBuilder();
        foreach (var ask in asks)
        {
            text.Append(ask.Number).Append(' ').Append(ask.AccountId);
            if (ask.Word.Length > 0)
                text.Append(' ').Append(ask.Word);
            if (ask.Seconds > 0)
                text.Append(' ').Append(ask.Seconds);
            text.Append('\n');
        }
        user.InviteAsks.Value = text.ToString();
        return number;
    }

    // hosts reply to request `number` of this machines user, -1 is the hosts own and always granted
    // numbers start over when they rejoin and a granted line lives an hour, so the account has to match too
    public static InviteAnswer AnswerFor(World world, int number, string accountId)
    {
        if (number == -1)
            return InviteAnswer.Granted;
        var me = world?.LocalUser;
        var host = HostOf(world);
        if (me == null || host == null || number <= 0)
            return InviteAnswer.Pending;
        string mine = me.AccountId.Value ?? string.Empty;
        foreach (var line in ReadBook(host.InviteBook.Value))
        {
            if (line.Number != number || !string.Equals(line.By, mine, StringComparison.Ordinal)
                || !string.Equals(line.AccountId, accountId, StringComparison.Ordinal))
                continue;
            return line.State switch
            {
                Granted => InviteAnswer.Granted,
                Waits => InviteAnswer.Pending,
                _ => InviteAnswer.Refused,
            };
        }
        return InviteAnswer.Pending;
    }

    // empty for anyone but the host and co-hosts
    public static List<WaitingJoin> WaitingFor(World? world)
    {
        var waiting = new List<WaitingJoin>();
        var host = HostOf(world);
        if (world == null || host == null || !IsHostTeam(world, world.LocalUser))
            return waiting;
        long now = Now();
        foreach (var line in ReadBook(host.InviteBook.Value))
        {
            // the guest who passed them on is the one that sends the invite, so with that user gone a yes would do nothing
            if (line.State == Waits && line.Until > now && UserOf(world, line.By) != null && UserOf(world, line.AccountId) == null)
                waiting.Add(new WaitingJoin(line.AccountId, line.By, line.Number));
        }
        return waiting;
    }

    public static User? UserOf(World? world, string? accountId)
    {
        if (world == null || world.IsDestroyed || string.IsNullOrEmpty(accountId))
            return null;
        foreach (var user in world.GetAllUsers())
        {
            if (user != null && !user.IsDestroyed && string.Equals(user.AccountId.Value, accountId, StringComparison.Ordinal))
                return user;
        }
        return null;
    }

    // the first answer from the team settles it for everyone who passed this account on. call on the worlds own update
    public static bool Decide(World world, string accountId, bool letIn)
    {
        var user = world?.LocalUser;
        if (world == null || !IsHostTeam(world, user) || !IsId(accountId))
            return false;
        if (world.IsAuthority)
            return Settle(world, accountId, letIn);
        return AddAsk(user!, accountId, letIn ? LetInWord : TurnDownWord, 0) > 0;
    }

    // THE HOST'S SIDE

    public static void TakeAsks(World world, User asker)
    {
        if (world == null || !world.IsAuthority || asker == null || asker.IsDestroyed || ReferenceEquals(asker, world.LocalUser))
            return;
        var state = Askers.GetOrCreateValue(asker);
        var asks = Parse(asker.InviteAsks.Value, out _);
        string by = asker.AccountId.Value ?? string.Empty;
        foreach (var (number, accountId, word, seconds) in asks)
        {
            if (number <= state.LastSeen)
                continue;
            state.LastSeen = number;
            switch (word)
            {
                case LetInWord:
                case TurnDownWord:
                    if (IsCoHost(world, asker))
                        Settle(world, accountId, word == LetInWord);
                    continue;
                case PassOnWord:
                    TakePassedOn(world, asker, by, number, accountId, seconds);
                    continue;
            }
            var right = RightOf(world, asker);
            bool ok = right.Way == InviteWay.Grant && by.Length > 0 && LiveGrantsBy(world, by) < AsksPerUser && !KeptOut(accountId, world);
            if (ok)
                Grant(world, accountId, by, number);
            else
                Refuse(world, accountId, by, number);
        }
    }

    // turned away quietly, the line never shows up and the ask runs out by itself. an instant no would tell the friend
    // whos on the hosts block or ban list
    private static void TakePassedOn(World world, User asker, string by, int number, string accountId, int seconds)
    {
        if (by.Length == 0 || KeptOut(accountId, world))
            return;
        // the asker can have been made co-host since, then its a normal invite
        if (RightOf(world, asker).Way == InviteWay.Grant)
        {
            Grant(world, accountId, by, number);
            return;
        }
        if (!MayPassOn(world, asker))
            return;
        long now = Now();
        int theirs = 0;
        int all = 0;
        foreach (var line in ReadBook(world.LocalUser?.InviteBook.Value))
        {
            if (line.Until <= now)
                continue;
            bool same = string.Equals(line.AccountId, accountId, StringComparison.Ordinal);
            if (same && line.State == TurnedDown)
                return;
            if (same && line.State == Granted)
            {
                Grant(world, accountId, by, number);
                return;
            }
            if (line.State != Waits)
                continue;
            all++;
            if (string.Equals(line.By, by, StringComparison.Ordinal))
                theirs++;
        }
        if (theirs >= WaitsPerUser || all >= WaitDepth)
            return;
        Write(world, accountId, by, number, now + System.Math.Clamp(seconds, WaitMinSeconds, WaitMaxSeconds), Waits);
    }

    private static bool Settle(World world, string accountId, bool letIn)
    {
        long now = Now();
        letIn &= !KeptOut(accountId, world);
        var lines = ReadBook(world.LocalUser?.InviteBook.Value);
        bool any = false;
        for (int i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (line.State != Waits || line.Until <= now || !string.Equals(line.AccountId, accountId, StringComparison.Ordinal))
                continue;
            lines[i] = letIn
                ? line with { State = Granted, Until = now + GrantMinutes * 60L }
                : line with { State = TurnedDown, Until = now + TurnedDownSeconds };
            any = true;
        }
        if (any)
            Save(world, lines);
        return any;
    }

    // the hosts own block and ban lists, the join gate checks the same two
    private static bool KeptOut(string accountId, World world)
        => Engine.Current?.Social?.IsBlocked(accountId) == true || Security.BanManager.IsBanned(accountId, null, world);

    // host only. replaces any existing line for the account
    public static void Grant(World world, string accountId, string? by, int number)
        => Write(world, accountId, by, number, Now() + GrantMinutes * 60L, Granted);

    private static void Refuse(World world, string accountId, string? by, int number)
        => Write(world, accountId, by, number, Now() + RefusedSeconds, Refused);

    private static void Write(World world, string accountId, string? by, int number, long until, char state)
    {
        var host = world?.LocalUser;
        if (world == null || !world.IsAuthority || host == null || host.IsDestroyed || !IsId(accountId))
            return;
        string asker = IsId(by) ? by! : NoOne;
        long now = Now();
        var lines = new List<BookLine>();
        foreach (var line in ReadBook(host.InviteBook.Value))
        {
            if (line.Until <= now)
                continue;
            if (state == Granted && line.State == Granted && string.Equals(line.AccountId, accountId, StringComparison.Ordinal))
                continue;
            lines.Add(line);
        }
        lines.Add(new BookLine(accountId, until, asker, number, state));
        while (lines.Count > BookDepth)
        {
            int drop = lines.FindIndex(l => l.State != Granted);
            lines.RemoveAt(drop >= 0 ? drop : 0);
        }
        Save(world, lines);
    }

    private static void Save(World world, List<BookLine> lines)
    {
        var host = world.LocalUser;
        if (host == null || host.IsDestroyed)
            return;
        var text = new StringBuilder();
        foreach (var line in lines)
            text.Append(line.AccountId).Append(' ').Append(line.Until).Append(' ').Append(line.By).Append(' ')
                .Append(line.Number).Append(' ').Append(line.State).Append('\n');
        host.InviteBook.Value = text.ToString();
    }

    // host only. every granted line for the account goes, a kick or a ban closes the door their invite opened
    public static void Revoke(World? world, string? accountId)
    {
        var host = world?.LocalUser;
        if (world == null || !world.IsAuthority || host == null || host.IsDestroyed || !IsId(accountId))
            return;
        var lines = ReadBook(host.InviteBook.Value);
        int removed = lines.RemoveAll(l => l.State is Granted or Waits && string.Equals(l.AccountId, accountId, StringComparison.Ordinal));
        if (removed > 0)
            Save(world, lines);
    }

    // host only
    public static bool Admits(World? world, string? accountId)
    {
        var host = world?.LocalUser;
        if (world == null || !world.IsAuthority || host == null || !IsId(accountId))
            return false;
        long now = Now();
        foreach (var line in ReadBook(host.InviteBook.Value))
        {
            if (line.State == Granted && line.Until > now && string.Equals(line.AccountId, accountId, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    private static int LiveGrantsBy(World world, string by)
    {
        long now = Now();
        int count = 0;
        foreach (var line in ReadBook(world.LocalUser?.InviteBook.Value))
        {
            if (line.State == Granted && line.Until > now && string.Equals(line.By, by, StringComparison.Ordinal))
                count++;
        }
        return count;
    }

    private readonly record struct AskLine(int Number, string AccountId, string Word, int Seconds);

    private readonly record struct BookLine(string AccountId, long Until, string By, int Number, char State);

    private static List<BookLine> ReadBook(string? text)
    {
        var lines = new List<BookLine>();
        if (string.IsNullOrEmpty(text) || text.Length > MaxRecordChars)
            return lines;
        foreach (var raw in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = raw.Split(' ');
            if (parts.Length != 5 || !IsId(parts[0]) || !long.TryParse(parts[1], out long until)
                || !(parts[2] == NoOne || IsId(parts[2])) || !int.TryParse(parts[3], out int number)
                || parts[4].Length != 1 || parts[4][0] is not (Granted or Refused or Waits or TurnedDown))
                continue;
            lines.Add(new BookLine(parts[0], until, parts[2], number, parts[4][0]));
        }
        return lines;
    }

    private static List<AskLine> Parse(string? text, out int highest)
    {
        highest = 0;
        var asks = new List<AskLine>();
        if (string.IsNullOrEmpty(text) || text.Length > AskDepth * (MaxIdLength + 24))
            return asks;
        foreach (var raw in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = raw.Split(' ');
            if (parts.Length is < 2 or > 4 || !int.TryParse(parts[0], out int number) || number <= 0 || !IsId(parts[1]))
                continue;
            // the number counts even when the word is one from a newer build, the next ask has to come after it
            if (number > highest)
                highest = number;
            string word = parts.Length > 2 ? parts[2] : string.Empty;
            if (word is not ("" or PassOnWord or LetInWord or TurnDownWord))
                continue;
            int seconds = 0;
            if (parts.Length == 4 && !int.TryParse(parts[3], out seconds))
                continue;
            asks.Add(new AskLine(number, parts[1], word, seconds));
        }
        return asks;
    }

    private static bool IsId(string? id)
    {
        if (string.IsNullOrEmpty(id) || id.Length > MaxIdLength || id == NoOne)
            return false;
        foreach (char c in id)
        {
            if (!(char.IsAsciiLetterOrDigit(c) || c == '-' || c == '_'))
                return false;
        }
        return true;
    }
}
