// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Net;
using System.Threading.Tasks;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// SERVERS
// the keys a dedicated server signs in with. a new or reset key shows once in its own panel and is let go when the
// panel closes, a typed password lives only as long as the ask it was typed into. the service decides who may make
// keys, this page reads the account the way the service does and says why not - xlinka
public sealed partial class SettingsScreen
{
    private const string ServersPath = "servers";
    private const long HostStatusOrder = 10, HostNewOrder = 20, HostPatreonOrder = 30, HostRefreshOrder = 40, HostKeysOrder = 1000;
    private const double HostStaleSeconds = 30;
    // the service's floor is HostKeys:MinimumCents, $10 unless it was moved there - xlinka
    private const int HostKeyCents = 1000;
    private const int HostNameMax = 48;
    private const int HostPasswordMax = 128;
    private const int HostGraceHours = 24;
    private const float HostWordHeight = 20f;
    private const float HostFieldHeight = 40f;
    private const float HostGap = 10f;
    private const float HostProblemHeight = 40f;
    private const float HostKeyHeight = 64f;
    private const float HostCopyWidth = 108f;
    private const float HostKeySize = 15f;

    private static readonly LocaleText HostSignedOut =
        "Settings.Servers.SignedOut".AsLocale("Sign in to make keys for your servers.");
    private static readonly LocaleText HostAsking = "Settings.Servers.Asking".AsLocale("Asking your account");
    private static readonly LocaleText HostUnreachable =
        "Settings.Servers.Unreachable".AsLocale("The account service could not be reached. Try again in a moment.");
    private static readonly LocaleText HostStillWorking =
        "Settings.Servers.StillWorking".AsLocale("Still working on the last change. Try again in a moment.");
    private static readonly LocaleText HostNewLabel = "Settings.Servers.New".AsLocale("New Key");
    private static readonly LocaleText HostNeedsPatreon = "Settings.Servers.Cant.Patreon".AsLocale(
        "Server keys need Patreon support at $10 a month or more on this account. Keys you already have work again once it is back.");
    private static readonly LocaleText HostNeedsEmail = "Settings.Servers.Cant.Email".AsLocale(
        "Verify this account's email address first. Your account card on the dash sends the link again.");
    private static readonly LocaleText HostRestricted =
        "Settings.Servers.Cant.Restricted".AsLocale("This account can't host servers right now.");
    private static readonly LocaleText HostBadName = "Settings.Servers.Error.BadName".AsLocale("A server name is 1 to 48 characters.");
    private static readonly LocaleText HostNoPassword = "Settings.Servers.Error.NoPassword".AsLocale("Type your account password.");
    private static readonly LocaleText HostCopyWord = "Settings.Row.Copy".AsLocale("Copy");
    private static readonly LocaleText HostCopiedWord = "Settings.Row.Copied".AsLocale("Copied");
    private static readonly LocaleText HostCopyFailedWord = "Settings.Row.CopyFailed".AsLocale("Copy failed");
    private static readonly LocaleText HostCancel = "Modal.Cancel".AsLocale("Cancel");

    private enum HostStanding { Unknown, Allowed, NotSupporter, Unverified, Sanctioned }

    private readonly List<ListingItem> _hostRows = new();
    private readonly HashSet<string> _hostOpen = new(StringComparer.Ordinal);
    private List<HostKeyInfo> _hostKeys = new();
    private HostStanding _hostStanding;
    // what the service said to a refused make, kept while the account reads the same as it did then - xlinka
    private HostStanding _hostRefused;
    private string _hostRefusedFor = string.Empty;
    private string _hostSeenFor = string.Empty;
    private string? _hostSeenAccount;
    // a read for this account came back, the New Key row waits for it so it doesn't flicker - xlinka
    private bool _hostKnown;
    private int _hostAsk;
    private double _hostLoadedAt = double.NegativeInfinity;
    private bool _hostBusy;
    private LocaleText _hostStatus = HostSignedOut;
    private ListingAction? _hostRefreshRow;

    // what the open ask has typed, emptied when it is answered - xlinka
    private string _hostAskName = string.Empty;
    private string _hostAskPassword = string.Empty;
    private int _hostAskChoice;

    // the one time key, null once its panel closes - xlinka
    private string? _hostKeyShown;
    private SettingsChip? _hostCopyChip;
    private long _hostCopiedUntil;
    private bool _hostCopyFailed;

    // BUILD

    private void BuildServers()
    {
        Describe(ServersPath, "Settings.Page.Servers.Blurb".AsLocale(
            "Keys that let your own Lumora server host worlds for you. They need Patreon support at $10 a month or more"));
        HostRow(new ListingLabel("servers.status", "Settings.Servers.Status".AsLocale("Account"), () => _hostStatus.Resolve())
        {
            Kind = KindProse,
        }, HostStatusOrder);
        _hostRefreshRow = HostRow(new ListingAction("servers.refresh", "Settings.Servers.Refresh".AsLocale("Refresh"))
        {
            DetailText = "Settings.Servers.Refresh.Hint".AsLocale("Ask your account again, to see whether a server came up"),
            ButtonLabel = "Settings.Servers.Refresh.Button".AsLocale("Refresh"),
            Invoke = () => LoadHostKeys(force: true),
        }, HostRefreshOrder);
        _hostRows.Clear();
        RebuildHostRows();
    }

    private T HostRow<T>(T item, long order) where T : ListingItem
    {
        item.Order = order;
        return _entries.Add(ServersPath, item);
    }

    // ROWS

    private HostStanding HostStandingNow
        => _hostRefused != HostStanding.Unknown && _hostRefusedFor == _hostSeenFor ? _hostRefused : _hostStanding;

    private void RebuildHostRows()
    {
        foreach (var row in _hostRows)
        {
            if (row is SettingsOpener opener)
            {
                if (opener.Open)
                    _hostOpen.Add(opener.Key);
                else
                    _hostOpen.Remove(opener.Key);
                _entries.Clear(opener.Inside);
            }
            _entries.Remove(ServersPath, row.Key);
        }
        _hostRows.Clear();
        bool signedIn = CloudAccount != null;
        if (_hostRefreshRow != null)
            _hostRefreshRow.Interactable = signedIn;

        var standing = HostStandingNow;
        if (signedIn && _hostKnown && standing is HostStanding.Allowed or HostStanding.Unknown)
        {
            _hostRows.Add(HostRow(new ListingAction("servers.new", HostNewLabel)
            {
                DetailText = "Settings.Servers.New.Hint".AsLocale("A key for one more server. Each server signs in with its own"),
                ButtonLabel = "Settings.Servers.New.Button".AsLocale("New Key"),
                Invoke = () => AskNewHostKey(LocaleText.Empty, fresh: true),
            }, HostNewOrder));
        }
        else if (signedIn && _hostKnown)
        {
            var why = HostCant(standing);
            _hostRows.Add(HostRow(new ListingLabel("servers.cant", HostNewLabel, () => why.Resolve()) { Kind = KindProse }, HostNewOrder));
            if (standing == HostStanding.NotSupporter)
            {
                _hostRows.Add(HostRow(new ListingAction("servers.patreon", PeopleLocale.SupportPatreon)
                {
                    DetailText = "Settings.Servers.Patreon.Hint".AsLocale("Join at $10 a month or more with this account's email address"),
                    ButtonLabel = "Settings.Servers.Patreon.Button".AsLocale("Open"),
                    Invoke = () => Lumora.Core.Components.Utility.WebLink.AskToOpen(ProfileScreen.PatreonPage, "Settings.Servers.Patreon.Reason".AsLocale(
                        "Lumora's Patreon page. Join at $10 a month or more with this account's email address to make server keys.").Resolve()),
                }, HostPatreonOrder));
            }
        }

        // a revoked key never works again, so it isn't listed - xlinka
        long order = HostKeysOrder;
        foreach (var key in _hostKeys)
        {
            var shown = key;
            if (shown.Revoked)
                continue;
            string rowKey = "servers.key." + shown.KeyId;
            var opener = HostRow(new SettingsOpener(rowKey, shown.Name)
            {
                Inside = ServersPath + "/" + rowKey,
                DetailText = HostKeyLine(shown),
                Now = () => HostNow(shown),
                NowInk = () => shown.Live ? DashTheme.Positive : BigPaint.RowWord,
                Open = _hostOpen.Contains(rowKey),
            }, ++order);
            _hostRows.Add(opener);
            _entries.Add(opener.Inside, new ListingLabel(rowKey + ".used", "Settings.Servers.LastUsed".AsLocale("Last Used"), () => HostLastUsed(shown)));
            if (_guestKnown)
                _entries.Add(opener.Inside, HostGuestsRow(rowKey, shown));
            _entries.Add(opener.Inside, new ListingAction(rowKey + ".rename", "Settings.Servers.Rename".AsLocale("Rename"))
            {
                DetailText = "Settings.Servers.Rename.Hint".AsLocale("The name your server shows in the session list"),
                ButtonLabel = "Settings.Servers.Rename.Button".AsLocale("Rename"),
                Invoke = () => AskRenameHostKey(shown, shown.Name, LocaleText.Empty),
            });
            _entries.Add(opener.Inside, new ListingAction(rowKey + ".reset", "Settings.Servers.Reset".AsLocale("Reset Key"))
            {
                DetailText = "Settings.Servers.Reset.Hint".AsLocale("Gives this server a new key. Do it if the key got out"),
                ButtonLabel = "Settings.Servers.Reset.Button".AsLocale("Reset"),
                Invoke = () => AskResetHostKey(shown, LocaleText.Empty, fresh: true),
            });
            _entries.Add(opener.Inside, new ListingAction(rowKey + ".remove", "Settings.Servers.Remove".AsLocale("Remove"))
            {
                DetailText = "Settings.Servers.Remove.Hint".AsLocale("Its server stops and the key never works again"),
                ButtonLabel = "Settings.Servers.Remove.Button".AsLocale("Remove"),
                Destructive = true,
                Invoke = () => AskRemoveHostKey(shown),
            });
        }
        if (order > HostKeysOrder)
            _hostRows.Add(HostRow(new ListingHeader("servers.h.keys", "Settings.Servers.Section.Keys".AsLocale("Your Keys")), HostKeysOrder));
        AddGuestRows(signedIn);
        RefreshCloud();
    }

    private static string HostKeyLine(HostKeyInfo key)
        => "Settings.Servers.KeyLine".AsLocale("{0}…, made {1}", key.Prefix, PlayerCulture.Day(key.CreatedAt)).Resolve();

    private static string HostNow(HostKeyInfo key)
        => key.Live ? "● " + "Settings.Servers.Running".AsLocale("Running").Resolve()
            : key.LastUsedAt is { } used ? "Settings.Servers.UsedAgo".AsLocale("Used {0}", PeopleFormat.Ago(used)).Resolve()
            : "Settings.Servers.NeverUsed".AsLocale("Never used").Resolve();

    private static string HostLastUsed(HostKeyInfo key)
    {
        if (key.LastUsedAt is not { } used)
            return "Settings.Servers.Never".AsLocale("Never").Resolve();
        string ago = key.Live ? "Settings.Servers.Now".AsLocale("Right now").Resolve() : PeopleFormat.Ago(used);
        return string.IsNullOrEmpty(key.LastUsedIp) ? ago : "Settings.Servers.LastUsedFrom".AsLocale("{0}, from {1}", ago, key.LastUsedIp).Resolve();
    }

    private static LocaleText HostCant(HostStanding standing) => standing switch
    {
        HostStanding.NotSupporter => HostNeedsPatreon,
        HostStanding.Unverified => HostNeedsEmail,
        _ => HostRestricted,
    };

    private LocaleText HostSummary()
    {
        int keys = 0, running = 0;
        foreach (var key in _hostKeys)
        {
            if (key.Revoked)
                continue;
            keys++;
            running += key.Live ? 1 : 0;
        }
        return keys == 0 ? "Settings.Servers.NoKeys".AsLocale("No server keys yet.")
            : "Settings.Servers.Summary".AsLocale("Keys: {0}. Running now: {1}.", keys, running);
    }

    private void SetHostStatus(LocaleText status)
    {
        _hostStatus = status;
        RefreshCloud();
    }

    // LOADING

    // the refresh tick. an account signing in or out starts the page over, the copy chip's word goes back after a while - xlinka
    private void ServersTick()
    {
        string? account = CloudAccount;
        if (!string.Equals(account, _hostSeenAccount, StringComparison.Ordinal))
        {
            _hostSeenAccount = account;
            // a read still out for the account before never lands on this one - xlinka
            _hostAsk++;
            _hostKeys = new();
            _hostStanding = HostStanding.Unknown;
            _hostRefused = HostStanding.Unknown;
            _hostKnown = false;
            _hostLoadedAt = double.NegativeInfinity;
            _hostOpen.Clear();
            ForgetGuests();
            if (_activeCategory == ServersPath)
                LoadHostKeys(force: true);
            else
            {
                _hostStatus = account == null ? HostSignedOut : LocaleText.Empty;
                RebuildHostRows();
            }
        }
        if (_hostCopiedUntil != 0 && Environment.TickCount64 >= _hostCopiedUntil)
        {
            _hostCopiedUntil = 0;
            PaintHostCopy();
        }
        _guestPicker?.Step(RefreshInterval);
    }

    // after is what to say once the list is back, the result of the change that asked for the reload - xlinka
    private void LoadHostKeys(bool force, LocaleText after = default)
    {
        var client = CloudClient;
        string? account = CloudAccount;
        if (client == null || account == null)
        {
            _hostAsk++;
            _hostKeys = new();
            _hostKnown = false;
            _guestKnown = false;
            SetHostStatus(HostSignedOut);
            RebuildHostRows();
            return;
        }
        double now = World?.Time.TotalTime ?? 0.0;
        if (!force && now - _hostLoadedAt < HostStaleSeconds)
            return;
        _hostLoadedAt = now;
        int ask = ++_hostAsk;
        SetHostStatus(HostAsking);
        _ = Task.Run(async () =>
        {
            ApiResponse<List<HostKeyInfo>>? keys = null;
            ApiResponse<UserProfile>? me = null;
            ApiResponse<PublicUserInfo>? card = null;
            ApiResponse<AccountRolesInfo>? roles = null;
            ApiResponse<List<GuestListInfo>>? lists = null;
            try
            {
                var keysCall = client.ListHostKeys();
                var meCall = client.GetCurrentUser();
                var cardCall = client.GetPublicUser(account);
                var rolesCall = client.GetOwnRoles();
                var listsCall = client.ListGuestLists();
                await Task.WhenAll(keysCall, meCall, cardCall, rolesCall, listsCall).ConfigureAwait(false);
                keys = keysCall.Result;
                me = meCall.Result;
                card = cardCall.Result;
                roles = rolesCall.Result;
                lists = listsCall.Result;
            }
            catch (Exception ex)
            {
                Logging.Logger.Warn($"Settings: server keys could not be read: {ex.Message}");
            }
            OnCloudWorld(() =>
            {
                if (ask != _hostAsk)
                    return;
                if (me is { Success: true, Data: { } profile })
                {
                    var seen = card is { Success: true } ? card.Data : null;
                    var team = roles is { Success: true } ? roles.Data?.Roles : null;
                    _hostStanding = HostStandingOf(profile, seen, team);
                    _hostSeenFor = HostSignature(profile, seen, team);
                }
                if (keys is { Success: true })
                    _hostKeys = keys.Data ?? new();
                // a read that failed keeps the lists it had, a service without them shows none - xlinka
                if (lists is { Success: true })
                {
                    _guestLists = lists.Data ?? new();
                    _guestLists.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
                    _guestKnown = true;
                }
                else if (lists?.Status == HttpStatusCode.NotFound)
                    _guestKnown = false;
                _hostKnown = true;
                _hostStatus = keys == null ? HostUnreachable : !keys.Success ? HostExplain(keys) : after.IsEmpty ? HostSummary() : after;
                RebuildHostRows();
            });
        });
    }

    // the service's own order: sanctioned, then unverified, then not a supporter. the team passes the email check,
    // owner, admin and staff pass the tier too - xlinka
    private static HostStanding HostStandingOf(UserProfile me, PublicUserInfo? card, AccountRoles? roles)
    {
        if (me.IsLocked || card is { IsAccountBanned: true } or { IsPublicBanned: true })
            return HostStanding.Sanctioned;
        bool staff = roles is { Owner: true } or { Admin: true } or { Staff: true } || card?.IsStaff == true;
        if (!me.IsVerified && !staff && roles is not { Moderator: true })
            return HostStanding.Unverified;
        if (!staff && me.PatreonData is not { IsActiveSupporter: true, LastTierCents: >= HostKeyCents })
            return HostStanding.NotSupporter;
        return HostStanding.Allowed;
    }

    private static string HostSignature(UserProfile me, PublicUserInfo? card, AccountRoles? roles)
        => $"{me.IsLocked}|{me.IsVerified}|{me.PatreonData?.IsActiveSupporter}|{me.PatreonData?.LastTierCents}|{card?.IsStaff}|{card?.IsAccountBanned}|{card?.IsPublicBanned}|{roles}";

    private static HostStanding HostStandingFor(string? reason) => reason switch
    {
        "not_supporter" => HostStanding.NotSupporter,
        "unverified" => HostStanding.Unverified,
        "sanctioned" => HostStanding.Sanctioned,
        _ => HostStanding.Unknown,
    };

    // the service said no to who the account is, not to what was typed. the page shows why in place of New Key - xlinka
    private bool TookHostRefusal(ApiResponse? answer)
    {
        var standing = HostStandingFor(answer?.Error);
        if (standing == HostStanding.Unknown)
            return false;
        _hostRefused = standing;
        _hostRefusedFor = _hostSeenFor;
        _hostStatus = HostCant(standing);
        RebuildHostRows();
        return true;
    }

    // CHANGES

    private bool HostCanAsk()
    {
        if (CloudClient == null || CloudAccount == null)
        {
            SetHostStatus(HostSignedOut);
            return false;
        }
        if (_hostBusy)
        {
            SetHostStatus(HostStillWorking);
            return false;
        }
        return true;
    }

    // runs the call off the update thread and comes back to it with the answer, null when it threw - xlinka
    private void HostCall<T>(Func<LumoraClient, Task<ApiResponse<T>>> call, Action<ApiResponse<T>?> done)
    {
        var client = CloudClient;
        if (client == null)
            return;
        _hostBusy = true;
        SetHostStatus(HostAsking);
        _ = Task.Run(async () =>
        {
            ApiResponse<T>? answer = null;
            try
            {
                answer = await call(client).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Logging.Logger.Warn($"Settings: a server key change did not go through: {ex.Message}");
            }
            OnCloudWorld(() =>
            {
                _hostBusy = false;
                done(answer);
            });
        });
    }

    private void AskNewHostKey(LocaleText problem, bool fresh = false)
    {
        if (!HostCanAsk() || ModalHost.For(Slot) is not { } modal)
            return;
        if (fresh)
        {
            _hostAskName = string.Empty;
            _hostAskList = null;
        }
        _hostAskPassword = string.Empty;
        var request = new ModalRequest
        {
            Title = "Settings.Servers.New.Title".AsLocale("New Server Key"),
            Message = "Settings.Servers.New.Message".AsLocale(
                "Name it after the server it's for. Players see that name in the session list. Your password makes sure it's you."),
            Invoker = Slot,
            CancelIndex = 0,
            BodyHeight = HostFormHeight(name: true, guests: _guestKnown, problem: !problem.IsEmpty),
            BuildBody = (body, host) => BuildHostForm(body, host, name: true, guests: _guestKnown, problem),
            Completed = result =>
            {
                if (result.Index == 1)
                    MakeHostKey();
                else
                    _hostAskPassword = string.Empty;
            },
        };
        request.AddOption(HostCancel);
        request.AddOption("Settings.Servers.New.Make".AsLocale("Make Key"), ModalOptionStyle.Accent);
        modal.Open(request);
    }

    private void MakeHostKey()
    {
        string name = _hostAskName.Trim();
        string password = _hostAskPassword;
        _hostAskPassword = string.Empty;
        if (name.Length == 0 || name.Length > HostNameMax)
        {
            AskNewHostKey(HostBadName);
            return;
        }
        if (password.Length == 0)
        {
            AskNewHostKey(HostNoPassword);
            return;
        }
        string? guests = _hostAskList;
        HostCall(client => client.CreateHostKey(name, password, guests), answer =>
        {
            if (answer is { Success: true, Data: { Key.Length: > 0 } made })
            {
                _hostAskName = string.Empty;
                _hostRefused = HostStanding.Unknown;
                ShowHostKey(made.Name, made.Key, null);
                LoadHostKeys(force: true, "Settings.Servers.Made".AsLocale("{0} is ready. Put its key on your server.", made.Name));
                return;
            }
            if (TookHostRefusal(answer))
                return;
            SetHostStatus(LocaleText.Empty);
            AskNewHostKey(HostExplain(answer));
        });
    }

    private void AskResetHostKey(HostKeyInfo key, LocaleText problem, bool fresh = false)
    {
        if (!HostCanAsk() || ModalHost.For(Slot) is not { } modal)
            return;
        if (fresh)
        {
            _hostAskChoice = 0;
            _hostAskList = key.GuestListId;
        }
        _hostAskPassword = string.Empty;
        var request = new ModalRequest
        {
            Title = "Settings.Servers.Reset.Title".AsLocale("Reset Key for {0}", key.Name),
            Message = "Settings.Servers.Reset.Message".AsLocale(
                "Your server gets a new key. It keeps its name and its place in the session list."),
            Invoker = Slot,
            CancelIndex = 0,
            SelectedChoice = _hostAskChoice,
            ChoiceChanged = index => _hostAskChoice = index,
            BodyHeight = HostFormHeight(name: false, guests: _guestKnown, problem: !problem.IsEmpty),
            BuildBody = (body, host) => BuildHostForm(body, host, name: false, guests: _guestKnown, problem),
            Completed = result =>
            {
                if (result.Index == 1)
                    ResetHostKey(key, result.Choice == 1 ? HostGraceHours : 0);
                else
                    _hostAskPassword = string.Empty;
            },
        };
        request.AddChoice("Settings.Servers.Reset.Now".AsLocale("It leaked, stop the old key now"),
            "Settings.Servers.Reset.Now.Hint".AsLocale("Old key stops now"));
        request.AddChoice("Settings.Servers.Reset.Swap".AsLocale("Swap keys without downtime"),
            "Settings.Servers.Reset.Swap.Hint".AsLocale("Old key lasts 24 h"));
        request.AddOption(HostCancel);
        request.AddOption("Settings.Servers.Reset.Do".AsLocale("Reset Key"), ModalOptionStyle.Accent);
        modal.Open(request);
    }

    private void ResetHostKey(HostKeyInfo key, int graceHours)
    {
        string password = _hostAskPassword;
        _hostAskPassword = string.Empty;
        if (password.Length == 0)
        {
            AskResetHostKey(key, HostNoPassword);
            return;
        }
        // left out the key keeps its list, so it only goes when the ask picked another. a reset never lets more people in
        // by itself - xlinka
        string? guests = _hostAskList;
        bool moved = !string.Equals(guests, key.GuestListId, StringComparison.Ordinal);
        HostCall(client => client.RotateHostKey(key.KeyId, password, graceHours, moved, guests), answer =>
        {
            if (answer is { Success: true, Data: { Key.Length: > 0 } made })
            {
                DateTime? until = graceHours > 0 ? made.PreviousValidUntil : null;
                ShowHostKey(made.Name, made.Key, until);
                LoadHostKeys(force: true, until is { } old
                    ? "Settings.Servers.ResetGrace".AsLocale("{0} has a new key. The old one works until {1}.", made.Name, HostWhen(old))
                    : "Settings.Servers.ResetDone".AsLocale("{0} has a new key. The old one stopped.", made.Name));
                return;
            }
            if (answer?.Error is "not_found" or "revoked")
            {
                LoadHostKeys(force: true, HostExplain(answer));
                return;
            }
            SetHostStatus(LocaleText.Empty);
            AskResetHostKey(key, HostExplain(answer));
        });
    }

    private void AskRenameHostKey(HostKeyInfo key, string typed, LocaleText problem)
    {
        if (!HostCanAsk())
            return;
        ModalHost.Ask(Slot, "Settings.Servers.Rename.Title".AsLocale("Rename {0}", key.Name),
            problem.IsEmpty ? "Settings.Servers.Rename.Message".AsLocale("The name your server shows in the session list.") : problem,
            typed, text => RenameHostKey(key, text ?? string.Empty));
    }

    private void RenameHostKey(HostKeyInfo key, string typed)
    {
        string name = typed.Trim();
        if (name == key.Name)
            return;
        if (name.Length == 0 || name.Length > HostNameMax)
        {
            AskRenameHostKey(key, typed, HostBadName);
            return;
        }
        HostCall(client => client.RenameHostKey(key.KeyId, name), answer =>
        {
            if (answer is { Success: true })
            {
                LoadHostKeys(force: true, "Settings.Servers.Renamed".AsLocale("Renamed to {0}.", name));
                return;
            }
            if (answer?.Error is "not_found" or "revoked")
            {
                LoadHostKeys(force: true, HostExplain(answer));
                return;
            }
            SetHostStatus(LocaleText.Empty);
            AskRenameHostKey(key, typed, HostExplain(answer));
        });
    }

    private void AskRemoveHostKey(HostKeyInfo key)
    {
        if (!HostCanAsk())
            return;
        ModalHost.Confirm(Slot, "Settings.Servers.Remove.Title".AsLocale("Remove {0}?", key.Name),
            "Settings.Servers.Remove.Message".AsLocale("Its server stops within a minute and this key never works again. You can't undo this."),
            "Settings.Servers.Remove.Do".AsLocale("Remove Key"), () => RemoveHostKey(key));
    }

    private void RemoveHostKey(HostKeyInfo key)
    {
        HostCall(client => client.RevokeHostKey(key.KeyId), answer =>
        {
            if (answer is { Success: true } || answer?.Error is "not_found" or "revoked")
            {
                _hostOpen.Remove("servers.key." + key.KeyId);
                LoadHostKeys(force: true, "Settings.Servers.RemovedDone".AsLocale("{0} is removed. Its server stops within a minute.", key.Name));
                return;
            }
            SetHostStatus(HostExplain(answer));
        });
    }

    private static string HostWhen(DateTime utc)
        => PlayerCulture.Day(utc) + " " + PeopleFormat.ClockTime(utc.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(utc, DateTimeKind.Utc) : utc);

    // ASK FORMS

    private static float HostFormHeight(bool name, bool guests, bool problem)
        => (name ? HostWordHeight + HostFieldHeight + HostGap : 0f) + (guests ? HostWordHeight + HostFieldHeight + HostGap : 0f)
            + HostWordHeight + HostFieldHeight + (problem ? HostGap + HostProblemHeight : 0f);

    // a name and a password for a new key, the password alone for a reset, both with who counts as friends. what is
    // typed goes into the two strings above and nowhere else, the password field shows dots and never offers its text
    // to a typing strip - xlinka
    private void BuildHostForm(Slot body, ModalHost modal, bool name, bool guests, LocaleText problem)
    {
        float top = 0f;
        TextInput? first = null;
        if (name)
        {
            HostWord(body, "NameWord", "Settings.Servers.Field.Name".AsLocale("Server Name"), top);
            top += HostWordHeight;
            first = HostField(body, "Name", top, "Settings.Servers.Field.Name.Placeholder".AsLocale("Friday Hangout"), HostNameMax,
                secret: false, _hostAskName, text => _hostAskName = text ?? string.Empty);
            top += HostFieldHeight + HostGap;
        }
        _hostAskDrop = null;
        if (guests)
        {
            HostWord(body, "GuestsWord", GuestPickLabel, top);
            top += HostWordHeight;
            _hostAskDrop = SettingsDropButton.Build(HostBand(body, "Guests", top, HostFieldHeight), _fonts.Medium, AskHostGuests);
            _hostAskDrop.Show(GuestNameOf(_hostAskList), true);
            top += HostFieldHeight + HostGap;
        }
        HostWord(body, "PasswordWord", "Settings.Servers.Field.Password".AsLocale("Your Account Password"), top);
        top += HostWordHeight;
        var password = HostField(body, "Password", top, LocaleText.Empty, HostPasswordMax, secret: true, _hostAskPassword,
            text => _hostAskPassword = text ?? string.Empty);
        top += HostFieldHeight;
        if (!problem.IsEmpty)
        {
            var line = HostBand(body, "Problem", top + HostGap, HostProblemHeight);
            var words = SettingsUI.FillLabel(line, "Text", _fonts.Medium, DashTheme.FontSmall, DashTheme.Negative, TextHorizontalAlignment.Left);
            words.WordWrap.Value = true;
            words.Ellipsis.Value = false;
            words.VerticalAlignment.Value = TextVerticalAlignment.Top;
            LocaleTextRegistry.Bind(words, in problem);
        }
        // Enter only, a click away from the password must never make or reset a key - xlinka
        if (first != null)
            first.EditingFinished += (field, _) => { if (field.Submitting) password.Focus(); };
        password.EditingFinished += (field, _) => { if (field.Submitting) modal.Complete(1); };
        (first != null && _hostAskName.Length == 0 ? first : password).Focus();
    }

    private static Slot HostBand(Slot parent, string name, float top, float height)
        => SettingsUI.Child(parent, name, new float2(0f, 1f), float2.One, new float2(0f, -(top + height)), new float2(0f, -top));

    private void HostWord(Slot body, string name, in LocaleText label, float top)
    {
        var words = SettingsUI.FillLabel(HostBand(body, name, top, HostWordHeight), "Text", _fonts.Medium, DashTheme.FontSmall,
            DashTheme.TextDim, TextHorizontalAlignment.Left, shrinkToFit: true);
        LocaleTextRegistry.Bind(words, in label);
    }

    private TextInput HostField(Slot body, string name, float top, in LocaleText placeholder, int max, bool secret, string typed,
        Action<string?> keep)
    {
        var input = DashTextField.Attach(HostBand(body, name, top, HostFieldHeight), _fonts.Body, DashTheme.FontBody,
            placeholder.Resolve(), max, BigPaint.CardRim);
        input.Mask.Value = secret;
        input.Text.Value = typed;
        input.EditingChanged += (_, text) => keep(text);
        return input;
    }

    // THE ONE TIME KEY

    private void ShowHostKey(string name, string key, DateTime? oldUntil)
    {
        if (ModalHost.For(Slot) is not { } modal)
            return;
        _hostKeyShown = key;
        _hostCopiedUntil = 0;
        _hostCopyFailed = false;
        var request = new ModalRequest
        {
            Title = "Settings.Servers.Key.Title".AsLocale("Key for {0}", name),
            Message = oldUntil is { } until
                ? "Settings.Servers.Key.MessageGrace".AsLocale(
                    "You won't see this again. Put it in your server's host.key file or LUMORA_HOST_KEY. The old key works until {0}.", HostWhen(until))
                : "Settings.Servers.Key.Message".AsLocale(
                    "You won't see this again. Put it in your server's host.key file or LUMORA_HOST_KEY."),
            Invoker = Slot,
            // only Done closes it, a stray click beside it or a screen switch would lose the key for good - xlinka
            DismissOnScrim = false,
            StaysUntilChosen = true,
            CancelIndex = 0,
            BodyHeight = HostKeyHeight,
            BuildBody = BuildHostKeyBody,
            Completed = _ => ForgetHostKey(),
        };
        request.AddOption("Settings.Servers.Key.Done".AsLocale("Done"));
        modal.Open(request);
    }

    private void BuildHostKeyBody(Slot body, ModalHost modal)
    {
        var box = SettingsUI.Fill(body, "Key", 0f, 0f, HostCopyWidth + HostGap, 0f);
        SettingsUI.Panel(box, DashTheme.Field, BigPaint.CardRim, DashTheme.RadiusControl);
        var words = SettingsUI.FillLabel(SettingsUI.Fill(box, "Words", 14f, 6f, 14f, 6f), "Text", _fonts.Mono, HostKeySize, DashTheme.Text,
            TextHorizontalAlignment.Left);
        words.WordWrap.Value = true;
        words.Ellipsis.Value = false;
        words.Content.Value = _hostKeyShown ?? string.Empty;
        var right = new float2(1f, 0.5f);
        var host = SettingsUI.Child(body, "Copy", right, right, new float2(-HostCopyWidth, -HostFieldHeight * 0.5f),
            new float2(0f, HostFieldHeight * 0.5f));
        _hostCopyChip = SettingsChip.Build(host, _fonts.Medium, DashTheme.FontBody, DashTheme.RadiusControl);
        _hostCopyChip.Button.Clicked += (_, _) => CopyHostKey();
        PaintHostCopy();
    }

    // the clipboard keeps it after, wiping someone's clipboard halfway through a paste is worse than leaving it - xlinka
    private void CopyHostKey()
    {
        string? key = _hostKeyShown;
        var clipboard = Engine.Current?.InputInterface?.ClipboardText;
        if (string.IsNullOrEmpty(key) || clipboard == null)
            return;
        _hostCopyFailed = false;
        try
        {
            clipboard.SetText(key);
        }
        catch (Exception ex)
        {
            _hostCopyFailed = true;
            Logging.Logger.Warn($"Settings: the server key could not be copied: {ex.GetType().Name}");
        }
        _hostCopiedUntil = Environment.TickCount64 + 2000;
        PaintHostCopy();
    }

    private void PaintHostCopy()
    {
        var chip = _hostCopyChip;
        if (chip == null || chip.Slot.IsDestroyed)
            return;
        bool can = !string.IsNullOrEmpty(_hostKeyShown) && Engine.Current?.InputInterface?.ClipboardText != null;
        var word = _hostCopiedUntil == 0 ? HostCopyWord : _hostCopyFailed ? HostCopyFailedWord : HostCopiedWord;
        ListingStyle.SetText(chip.Text, word.Resolve());
        // the one thing to do on this panel, so it wears the accent - xlinka
        chip.SetPaint(BigPaint.Mix(DashTheme.Panel, DashTheme.Accent, 0.36f), BigPaint.Mix(DashTheme.Panel, DashTheme.Accent, 0.5f),
            DashTheme.Accent, can ? DashTheme.Text : DashTheme.TextMuted);
        chip.SetInteractable(can);
    }

    private void ForgetHostKey()
    {
        _hostKeyShown = null;
        _hostCopyChip = null;
        _hostCopiedUntil = 0;
        _hostCopyFailed = false;
    }

    private void ForgetHostSecrets()
    {
        _hostAskPassword = string.Empty;
        ForgetHostKey();
    }

    private void ServersLocaleChanged() => RebuildHostRows();

    // TEXT

    private static LocaleText HostExplain(ApiResponse? answer)
    {
        if (answer == null)
            return HostUnreachable;
        switch (answer.Error)
        {
            case "bad_name":
                return HostBadName;
            case "reserved_name":
                return "Settings.Servers.Error.Reserved".AsLocale("That name could pass for Lumora or its staff. Pick another.");
            case "wrong_password":
                return "Settings.Servers.Error.Password".AsLocale("That password isn't right.");
            case "not_supporter":
                return HostNeedsPatreon;
            case "unverified":
                return HostNeedsEmail;
            case "sanctioned":
                return HostRestricted;
            case "too_many_keys":
                return "Settings.Servers.Error.TooMany".AsLocale("This account has as many keys as it can. Remove one first.");
            case "not_found":
                return "Settings.Servers.Error.Gone".AsLocale("That key isn't there any more.");
            case "revoked":
                return "Settings.Servers.Error.Revoked".AsLocale("That key was removed already.");
            case "host_keys_off":
                return "Settings.Servers.Error.Off".AsLocale("Server keys aren't available right now. Try again later.");
            case "bad_guest_list":
                return GuestGone;
        }
        if (answer.Status == HttpStatusCode.Unauthorized)
            return "Settings.Servers.Error.SignIn".AsLocale("Your sign in ran out. Sign in again, then try once more.");
        if ((int)answer.Status == 429)
            return "Settings.Servers.Error.TooFast".AsLocale("Too many tries. Wait a minute, then try again.");
        if ((int)answer.Status == 0 || answer.Status == HttpStatusCode.RequestTimeout || (int)answer.Status >= 500)
            return HostUnreachable;
        return "Settings.Servers.Error.Other".AsLocale("That didn't work ({0}). Try again in a moment.", (int)answer.Status);
    }
}
