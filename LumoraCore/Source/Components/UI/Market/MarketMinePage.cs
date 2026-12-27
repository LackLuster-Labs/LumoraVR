// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Components.UI.Worlds;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI.Market;

// your own store: what's on it, its discount codes and its details, one tab each
internal sealed class MarketMinePage : MarketSheet
{
    public enum Part
    {
        Listings,
        Codes,
        Details,
    }

    private static readonly LocaleText TabListings = "Market.Mine.Tab.Listings".AsLocale("Listings");
    private static readonly LocaleText TabCodes = "Market.Mine.Tab.Codes".AsLocale("Codes");
    private static readonly LocaleText TabDetails = "Market.Mine.Tab.Details".AsLocale("Store details");
    private static readonly LocaleText Loading = "Market.Mine.Loading".AsLocale("Reading your store…");
    private static readonly LocaleText Empty = "Market.Mine.Empty".AsLocale("Nothing on your store yet. Pick an avatar or object in your inventory and press Publish to Market.");
    private static readonly LocaleText StateUnlisted = "Market.Mine.State.Unlisted".AsLocale("Unlisted");
    private static readonly LocaleText StatePrivate = "Market.Mine.State.Private".AsLocale("Private");
    private static readonly LocaleText StateHidden = "Market.Mine.State.Hidden".AsLocale("Hidden by staff");
    private static readonly LocaleText Facts = "Market.Mine.Facts".AsLocale("{0} · version {1} · {2, plural, one {# get} other {# gets}} · updated {3}");
    private static readonly LocaleText LockedFact = "Market.Mine.Locked".AsLocale("locked");
    private static readonly LocaleText LockedPartsFact = "Market.Mine.LockedParts".AsLocale("locked, accessories welcome");
    private static readonly LocaleText OpenFact = "Market.Mine.Open".AsLocale("open");
    private static readonly LocaleText Edit = "Market.Mine.Edit".AsLocale("Edit");
    private static readonly LocaleText Update = "Market.Mine.Update".AsLocale("Update");
    private static readonly LocaleText Unlist = "Market.Mine.Unlist".AsLocale("Unlist");
    private static readonly LocaleText ListAgain = "Market.Mine.List".AsLocale("List");
    private static readonly LocaleText UpdateHow = "Market.Mine.UpdateHow.Review".AsLocale("Open the newer save of \"{0}\" in your inventory and press Publish to Market. It goes to a moderator as version {1}.");
    private static readonly LocaleText Summary = "Market.Mine.Summary".AsLocale("{0, plural, one {# listed} other {# listed}} · {1, plural, one {# get} other {# gets}} in all");
    private static readonly LocaleText DidUnlist = "Market.Mine.DidUnlist".AsLocale("\"{0}\" is off the lists. Links to it still work.");
    private static readonly LocaleText DidList = "Market.Mine.DidList".AsLocale("\"{0}\" is listed again.");

    private static readonly LocaleText CodesLater = "Market.Codes.Later".AsLocale("Codes take money off paid items, so they do nothing until paid items open. Set them up now and they work from then.");
    private static readonly LocaleText SectionNew = "Market.Codes.Section.New".AsLocale("New code");
    private static readonly LocaleText SectionYours = "Market.Codes.Section.Yours".AsLocale("Your codes");
    private static readonly LocaleText CodeLabel = "Market.Codes.Code".AsLocale("Code");
    private static readonly LocaleText CodeHint = "Market.Codes.Code.Hint".AsLocale("Letters and digits. People type it when they buy, one use each");
    private static readonly LocaleText OffLabel = "Market.Codes.Off".AsLocale("Discount");
    private static readonly LocaleText OffWord = "Market.Codes.Off.Word".AsLocale("{0}%");
    private static readonly LocaleText WorksOn = "Market.Codes.WorksOn".AsLocale("Works on");
    private static readonly LocaleText WholeStore = "Market.Codes.WholeStore".AsLocale("Whole store");
    private static readonly LocaleText Chosen = "Market.Codes.Chosen".AsLocale("Chosen items");
    private static readonly LocaleText ItemsLabel = "Market.Codes.Items".AsLocale("Items");
    private static readonly LocaleText MostUses = "Market.Codes.MostUses".AsLocale("Most uses");
    private static readonly LocaleText NoLimit = "Market.Codes.NoLimit".AsLocale("No limit");
    private static readonly LocaleText Starts = "Market.Codes.Starts".AsLocale("Starts");
    private static readonly LocaleText StartsNow = "Market.Codes.StartsNow".AsLocale("Right away");
    private static readonly LocaleText Ends = "Market.Codes.Ends".AsLocale("Ends");
    private static readonly LocaleText Never = "Market.Codes.Never".AsLocale("Never");
    private static readonly LocaleText DateHint = "Market.Codes.Date.Hint".AsLocale("Year, month, day, like 2027-01-31");
    private static readonly LocaleText Create = "Market.Codes.Create".AsLocale("Create code");
    private static readonly LocaleText NoCodes = "Market.Codes.None".AsLocale("No codes yet.");
    private static readonly LocaleText CodeActive = "Market.Codes.State.Active".AsLocale("On");
    private static readonly LocaleText CodePaused = "Market.Codes.State.Paused".AsLocale("Paused");
    private static readonly LocaleText CodeEnded = "Market.Codes.State.Ended".AsLocale("Ended");
    private static readonly LocaleText CodeUsedUp = "Market.Codes.State.UsedUp".AsLocale("Used up");
    private static readonly LocaleText CodeFacts = "Market.Codes.Facts".AsLocale("{0}% off · {1} · {2}");
    private static readonly LocaleText CodeWhole = "Market.Codes.Facts.Whole".AsLocale("whole store");
    private static readonly LocaleText CodeSome = "Market.Codes.Facts.Some".AsLocale("{0, plural, one {# item} other {# items}}");
    private static readonly LocaleText CodeUses = "Market.Codes.Facts.Uses".AsLocale("{0} of {1} used");
    private static readonly LocaleText CodeUsesOpen = "Market.Codes.Facts.UsesOpen".AsLocale("{0, plural, one {# use} other {# uses}}");
    private static readonly LocaleText CodeUntil = "Market.Codes.Facts.Until".AsLocale("until {0}");
    private static readonly LocaleText CodeFrom = "Market.Codes.Facts.From".AsLocale("from {0}");
    private static readonly LocaleText Pause = "Market.Codes.Pause".AsLocale("Pause");
    private static readonly LocaleText TurnOn = "Market.Codes.TurnOn".AsLocale("Turn on");
    private static readonly LocaleText Delete = "Market.Codes.Delete".AsLocale("Delete");
    private static readonly LocaleText BadCode = "Market.Codes.Bad".AsLocale("A code is 3 to 24 letters or digits.");
    private static readonly LocaleText BadDate = "Market.Codes.BadDate".AsLocale("Write dates as year-month-day, like 2027-01-31.");
    private static readonly LocaleText Created = "Market.Codes.Created".AsLocale("{0} is ready. It works once paid items open.");

    private static readonly LocaleText PictureLabel = "Market.Mine.Picture".AsLocale("Picture");
    private static readonly LocaleText BannerLabel = "Market.Mine.Banner".AsLocale("Banner");
    private static readonly LocaleText ChooseBanner = "Market.Mine.Banner.Choose".AsLocale("Choose banner");
    private static readonly LocaleText Save = "Market.Mine.Save".AsLocale("Save store");
    private static readonly LocaleText Saved = "Market.Mine.Saved".AsLocale("Store saved.");

    public Action? NoStore;
    public Action<MarketDetail>? OpenListing;

    private readonly BigAction _create;
    private readonly BigAction _save;
    private readonly MarketStoreFields _fields;
    private Part _part = Part.Listings;
    private MarketStore? _store;
    private readonly List<MarketDetail> _listings = new();
    private readonly List<MarketCode> _codes = new();
    private bool _read;
    private bool _busy;
    private int _ticket;

    private string _code = string.Empty;
    private int _off = 20;
    private bool _chosen;
    private readonly List<string> _codeListings = new();
    private string _maxUses = string.Empty;
    private string _starts = string.Empty;
    private string _ends = string.Empty;

    public Part Shown => _part;

    public MarketMinePage(MarketScreen screen, Dashboard dash, Slot host) : base(screen, dash, host, "MarketMine")
    {
        _create = AddButton("plus", Create, Hue, BigAction.Look.Main, CreatePressed);
        _save = AddButton("save", Save, Hue, BigAction.Look.Main, SavePressed);
        _fields = new MarketStoreFields(this, () => Screen, RebuildSoon);
    }

    public void Open(Part part)
    {
        _part = part;
        if (!Root.ActiveSelf.Value)
            Show();
        Reload();
    }

    public void Take(MarketStore store, IEnumerable<MarketDetail> listings, IEnumerable<MarketCode> codes)
    {
        _ticket++;
        _store = store;
        _fields.From(store);
        _listings.Clear();
        _listings.AddRange(listings);
        _codes.Clear();
        _codes.AddRange(codes);
        _read = true;
        Window.NameMine(store);
        Window.RepaintHead();
        Apply();
    }

    public void Reload()
    {
        var client = Engine.Current?.CDNClient;
        if (client == null)
            return;
        int ticket = ++_ticket;
        _read = false;
        Apply();
        Screen.StartTask(async () =>
        {
            var store = await client.GetMyMarketStore();
            var listings = store.Success ? await client.GetMyMarketListings() : null;
            var codes = store.Success ? await client.GetMyMarketCodes() : null;
            await WorldContext.ToWorld();
            if (ticket != _ticket)
                return;
            if (store.Error == MarketErrors.NoStore)
            {
                NoStore?.Invoke();
                return;
            }
            if (store.Failed || store.Data == null)
            {
                Say(MarketWords.Problem(store.Error, store.Message), DashTheme.Warning);
                return;
            }
            Take(store.Data, listings?.Data ?? new List<MarketDetail>(), codes?.Data ?? new List<MarketCode>());
        });
    }

    private void Apply()
    {
        Offer(_create, _part == Part.Codes && _read);
        Offer(_save, _part == Part.Details && _read);
        if (!_read)
            Say(Loading, DashTheme.TextDim);
        else if (_part == Part.Listings)
            Say(F(Summary, _listings.Count(l => l.Visibility == MarketVisibility.Listed && !l.Hidden && MarketReviewLook.Of(l) is not (MarketReviewLook.Stage.Waiting or MarketReviewLook.Stage.Rejected or MarketReviewLook.Stage.Withdrawn)),
                _listings.Sum(l => l.Gets)), DashTheme.TextMuted);
        else if (!_busy)
            Hush();
        RelayFoot();
        Rebuild();
    }

    private void Switch(int part)
    {
        if (TextInput.Focused is { IsDestroyed: false } typing)
            typing.Unfocus();
        _part = (Part)part;
        View.ResetToTop();
        Apply();
    }

    protected override void Compose()
    {
        Rows.AddRoot(new MarketTabs("tabs")
        {
            Options = new[]
            {
                ("market", TabListings.Resolve(), _read ? _listings.Count.ToString(CultureInfo.CurrentCulture) : string.Empty),
                ("key", TabCodes.Resolve(), _read ? _codes.Count.ToString(CultureInfo.CurrentCulture) : string.Empty),
                ("pencil", TabDetails.Resolve(), string.Empty),
            },
            Read = () => (int)_part, Write = Switch,
        });
        if (!_read)
            return;
        switch (_part)
        {
            case Part.Listings:
                ComposeListings();
                break;
            case Part.Codes:
                ComposeCodes();
                break;
            default:
                _fields.Compose(Rows, PictureLabel, BannerLabel, ChoosePicture, ChooseBanner,
                    () => PickPicture(hash => _fields.PictureHash = hash), () => PickPicture(hash => _fields.BannerHash = hash));
                ComposePicker();
                break;
        }
    }

    // LISTINGS

    private void ComposeListings()
    {
        if (_listings.Count == 0)
        {
            Rows.AddRoot(new MarketNotice("empty", Empty) { Icon = "market", Ink = Hue });
            return;
        }
        foreach (var listing in _listings)
        {
            var stage = MarketReviewLook.Of(listing);
            var (chip, ink) = listing.Hidden ? (StateHidden.Resolve(), DashTheme.Negative) : MarketReviewLook.Chip(stage);
            var (also, alsoInk) = StateOf(listing);
            string protection = !listing.Locked ? OpenFact.Resolve() : listing.PartsAllowed ? LockedPartsFact.Resolve() : LockedFact.Resolve();
            string facts = F(Facts, MarketWords.Kind(listing.Kind).Resolve(), listing.Version, listing.Gets, MarketWords.Ago(listing.VersionAt ?? listing.Updated))
                + " · " + protection;
            var row = listing;
            var line = new MarketLine("l." + listing.Id, listing.Name, facts)
            {
                Picture = listing.PictureHash ?? string.Empty, Icon = MarketLook.IconOf(listing.Kind), Chip = chip, ChipInk = ink, Also = also, AlsoInk = alsoInk,
                Note = MarketReviewLook.Line(listing), NoteInk = MarketReviewLook.LineInk(stage), Open = () => OpenListing?.Invoke(row),
            };
            // first so it sits left of the rest, the other buttons keep one column each down the list
            if (MarketReviewLook.Pending(listing))
                line.Buttons.Add((MarketLocale.Withdraw, "undo", () => Withdraw(row)));
            line.Buttons.Add((Edit, "pencil", () => Window.OpenEdit(row)));
            line.Buttons.Add((Update, "refresh", () => Say(F(UpdateHow, row.Name, row.Version + 1), DashTheme.TextDim)));
            bool listed = listing.Visibility == MarketVisibility.Listed;
            if (!listing.Hidden)
            {
                line.Buttons.Add((listed ? Unlist : ListAgain, "eye", () => SetListed(row, !listed)));
                line.OtherWord[line.Buttons.Count - 1] = listed ? ListAgain : Unlist;
            }
            Rows.AddRoot(line);
        }
    }

    // who can find it, only when that isn't everyone. listed is what live already says
    private static (string Word, color Ink) StateOf(MarketDetail listing) => listing.Visibility switch
    {
        MarketVisibility.Unlisted => (StateUnlisted.Resolve(), DashTheme.Warning),
        MarketVisibility.Private => (StatePrivate.Resolve(), DashTheme.TextDim),
        _ => (string.Empty, DashTheme.TextDim),
    };

    private void Withdraw(MarketDetail listing)
    {
        var client = Engine.Current?.CDNClient;
        if (_busy || client == null)
            return;
        _busy = true;
        int ticket = _ticket;
        Screen.StartTask(async () =>
        {
            var done = await client.WithdrawMarketListing(listing.Id);
            await WorldContext.ToWorld();
            _busy = false;
            if (ticket != _ticket)
                return;
            if (done.Failed)
            {
                Say(MarketWords.Problem(done.Error, done.Message), DashTheme.Warning);
                return;
            }
            if (done.Data != null && _listings.FindIndex(l => l.Id == listing.Id) is var at and >= 0)
                _listings[at] = done.Data;
            Apply();
            Say(MarketLocale.Withdrawn(listing.Name), DashTheme.Positive);
        });
    }

    private void SetListed(MarketDetail listing, bool listed)
    {
        var client = Engine.Current?.CDNClient;
        if (_busy || client == null)
            return;
        _busy = true;
        int ticket = _ticket;
        Screen.StartTask(async () =>
        {
            var done = await client.SetMarketListingVisibility(listing.Id, listed ? MarketVisibility.Listed : MarketVisibility.Unlisted);
            await WorldContext.ToWorld();
            _busy = false;
            if (ticket != _ticket)
                return;
            if (done.Failed || done.Data == null)
            {
                Say(MarketWords.Problem(done.Error, done.Message), DashTheme.Warning);
                return;
            }
            int at = _listings.FindIndex(l => l.Id == listing.Id);
            if (at >= 0)
                _listings[at] = done.Data;
            Apply();
            Say(F(listed ? DidList : DidUnlist, listing.Name), DashTheme.Positive);
        });
    }

    // CODES

    private void ComposeCodes()
    {
        Rows.AddRoot(new MarketNotice("later", CodesLater) { Icon = "key", Ink = Hue });
        Section("new", SectionNew);
        Rows.AddRoot(new ListingTextField("code", CodeLabel) { Read = () => _code, Write = text => _code = (text ?? string.Empty).Trim().ToUpperInvariant(), Placeholder = "WINTER25", MaxLength = 24, DetailText = CodeHint });
        Rows.AddRoot(new ListingSlider("off", OffLabel)
        {
            Min = 1f, Max = 100f, Step = 1f, Read = () => _off, Write = value => _off = (int)value, Format = value => F(OffWord, (int)value),
        });
        Rows.AddRoot(new ListingChoice("works", WorksOn)
        {
            Options = new[] { WholeStore.Resolve(), Chosen.Resolve() }, Read = () => _chosen ? 1 : 0, Write = index => { _chosen = index == 1; Rebuild(); },
        });
        if (_chosen)
        {
            var picks = _listings.Select(l => (l.Id, l.Name, string.Empty)).ToList();
            Rows.AddRoot(new SheetPicks("items", ItemsLabel)
            {
                Options = picks, Picked = _codeListings.Contains, Press = id => { if (!_codeListings.Remove(id)) _codeListings.Add(id); Rebuild(); },
            });
        }
        Rows.AddRoot(new ListingTextField("uses", MostUses) { Read = () => _maxUses, Write = text => _maxUses = text ?? string.Empty, Placeholder = NoLimit.Resolve(), MaxLength = 7 });
        Rows.AddRoot(new ListingTextField("starts", Starts) { Read = () => _starts, Write = text => _starts = text ?? string.Empty, Placeholder = StartsNow.Resolve(), MaxLength = 10, DetailText = DateHint });
        Rows.AddRoot(new ListingTextField("ends", Ends) { Read = () => _ends, Write = text => _ends = text ?? string.Empty, Placeholder = Never.Resolve(), MaxLength = 10, DetailText = DateHint });

        Section("yours", SectionYours);
        if (_codes.Count == 0)
        {
            Rows.AddRoot(new ListingLabel("none", NoCodes));
            return;
        }
        foreach (var code in _codes)
        {
            var (chip, ink, live) = CodeState(code);
            var line = new MarketLine("c." + code.Id, code.Code, CodeFactsOf(code)) { Chip = chip, ChipInk = ink };
            var row = code;
            if (live)
            {
                line.Buttons.Add((code.Active ? Pause : TurnOn, code.Active ? "media-pause" : "media-play", () => SetActive(row, !row.Active)));
                line.OtherWord[line.Buttons.Count - 1] = code.Active ? TurnOn : Pause;
            }
            line.Buttons.Add((Delete, "trash", () => DeleteCode(row)));
            Rows.AddRoot(line);
        }
    }

    private static (string Word, color Ink, bool Live) CodeState(MarketCode code)
    {
        if (code.EndsAt is { } end && end < DateTime.UtcNow)
            return (CodeEnded.Resolve(), DashTheme.TextMuted, false);
        if (code.MaxUses is { } most && code.Uses >= most)
            return (CodeUsedUp.Resolve(), DashTheme.TextMuted, false);
        return code.Active ? (CodeActive.Resolve(), DashTheme.Positive, true) : (CodePaused.Resolve(), DashTheme.Warning, true);
    }

    private static string CodeFactsOf(MarketCode code)
    {
        string where = code.Listings is { Count: > 0 } some ? F(CodeSome, some.Count) : CodeWhole.Resolve();
        string uses = code.MaxUses is { } most ? F(CodeUses, code.Uses, most) : F(CodeUsesOpen, code.Uses);
        string facts = F(CodeFacts, code.PercentOff, where, uses);
        if (code.StartsAt is { } start && start > DateTime.UtcNow)
            facts += " · " + F(CodeFrom, PlayerCulture.Day(start));
        if (code.EndsAt is { } end)
            facts += " · " + F(CodeUntil, PlayerCulture.Day(end));
        return facts;
    }

    private static bool ReadDate(string typed, out DateTime? date)
    {
        date = null;
        if (string.IsNullOrWhiteSpace(typed))
            return true;
        if (!DateTime.TryParseExact(typed.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var day))
            return false;
        date = day;
        return true;
    }

    private void CreatePressed()
    {
        var client = Engine.Current?.CDNClient;
        if (_busy || client == null)
            return;
        if (_code.Length < 3 || !_code.All(char.IsAsciiLetterOrDigit))
        {
            Say(BadCode, DashTheme.Warning);
            return;
        }
        if (!ReadDate(_starts, out var starts) || !ReadDate(_ends, out var ends))
        {
            Say(BadDate, DashTheme.Warning);
            return;
        }
        var draft = new MarketCodeDraft
        {
            Code = _code, PercentOff = _off, Listings = _chosen && _codeListings.Count > 0 ? _codeListings.ToList() : null,
            MaxUses = int.TryParse(_maxUses, NumberStyles.None, CultureInfo.InvariantCulture, out int most) && most > 0 ? most : null,
            StartsAt = starts, EndsAt = ends, Active = true,
        };
        _busy = true;
        int ticket = _ticket;
        Screen.StartTask(async () =>
        {
            var made = await client.CreateMarketCode(draft);
            await WorldContext.ToWorld();
            _busy = false;
            if (ticket != _ticket)
                return;
            if (made.Failed || made.Data == null)
            {
                Say(MarketWords.Problem(made.Error, made.Message), DashTheme.Warning);
                return;
            }
            _codes.Insert(0, made.Data);
            _code = _maxUses = _starts = _ends = string.Empty;
            _codeListings.Clear();
            Apply();
            Say(F(Created, made.Data.Code), DashTheme.Positive);
        });
    }

    private void SetActive(MarketCode code, bool active) => RunCode(client => client.EditMarketCode(code.Id, new MarketCodeDraft { Active = active }), code.Id);

    private void DeleteCode(MarketCode code)
    {
        var client = Engine.Current?.CDNClient;
        if (_busy || client == null)
            return;
        _busy = true;
        int ticket = _ticket;
        Screen.StartTask(async () =>
        {
            var gone = await client.DeleteMarketCode(code.Id);
            await WorldContext.ToWorld();
            _busy = false;
            if (ticket != _ticket)
                return;
            if (gone.Failed)
            {
                Say(MarketWords.Problem(gone.Error, gone.Message), DashTheme.Warning);
                return;
            }
            _codes.RemoveAll(c => c.Id == code.Id);
            Apply();
        });
    }

    private void RunCode(Func<LumoraClient, System.Threading.Tasks.Task<ApiResponse<MarketCode>>> call, string id)
    {
        var client = Engine.Current?.CDNClient;
        if (_busy || client == null)
            return;
        _busy = true;
        int ticket = _ticket;
        Screen.StartTask(async () =>
        {
            var done = await call(client);
            await WorldContext.ToWorld();
            _busy = false;
            if (ticket != _ticket)
                return;
            if (done.Failed || done.Data == null)
            {
                Say(MarketWords.Problem(done.Error, done.Message), DashTheme.Warning);
                return;
            }
            int at = _codes.FindIndex(c => c.Id == id);
            if (at >= 0)
                _codes[at] = done.Data;
            Apply();
        });
    }

    // DETAILS

    private void SavePressed()
    {
        var client = Engine.Current?.CDNClient;
        if (_busy || client == null)
            return;
        if (!_fields.Valid(out var why))
        {
            Say(why, DashTheme.Warning);
            return;
        }
        _busy = true;
        int ticket = _ticket;
        var draft = _fields.Draft();
        Screen.StartTask(async () =>
        {
            var saved = await client.SaveMyMarketStore(draft);
            await WorldContext.ToWorld();
            _busy = false;
            if (ticket != _ticket)
                return;
            if (saved.Failed || saved.Data == null)
            {
                Say(MarketWords.Problem(saved.Error, saved.Message), DashTheme.Warning);
                return;
            }
            _store = saved.Data;
            _fields.From(saved.Data);
            Window.NameMine(saved.Data);
            Window.RepaintHead();
            Apply();
            Say(Saved, DashTheme.Positive);
        });
    }
}
