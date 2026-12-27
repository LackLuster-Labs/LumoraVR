// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Components.UI.Worlds;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Security;
using Lumora.Nexus.Cloud;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI.Market;

// puts one of your own avatars, accessories or objects on the market. everything is free for now, the paid rows are
// there greyed so nobody is surprised when they open - xlinka
internal sealed class MarketPublishPage : MarketSheet
{
    public static readonly LocaleText Title = "Market.Publish.Title".AsLocale("Publish to Market");
    private static readonly LocaleText SectionItem = "Market.Publish.Section.Item".AsLocale("The item");
    private static readonly LocaleText SectionProtect = "Market.Publish.Section.Protect".AsLocale("Protection");
    private static readonly LocaleText SectionPrice = "Market.Publish.Section.Price".AsLocale("Price");
    private static readonly LocaleText SectionFind = "Market.Publish.Section.Find".AsLocale("Finding it");
    private static readonly LocaleText DescriptionHint = "Market.Publish.Description.Hint".AsLocale("What is it, and what comes with it?");
    private static readonly LocaleText Turntable = "Market.Publish.Turntable".AsLocale("Turntable");
    private static readonly LocaleText TurntableLine = "Market.Publish.Turntable.Line".AsLocale("36 sides of it, made on this machine. People drag it round on the item page and never get the model itself until they take it.");
    private static readonly LocaleText TurntableGoing = "Market.Publish.Turntable.Going".AsLocale("Going round it…");
    private static readonly LocaleText TurntableAgain = "Market.Publish.Turntable.Again".AsLocale("Go round again");
    private static readonly LocaleText TurntableWait = "Market.Publish.Turntable.Wait".AsLocale("Publish is ready once it has gone all the way round.");
    private static readonly LocaleText KindLabel = "Market.Publish.Kind".AsLocale("What it is");
    private static readonly LocaleText KindAvatarLine = "Market.Publish.Kind.Avatar.Line".AsLocale("Someone to be. People wear it.");
    private static readonly LocaleText KindAccessoryLine = "Market.Publish.Kind.Accessory.Line".AsLocale("Goes on an avatar, like a hat, wings or a tail.");
    private static readonly LocaleText KindObjectLine = "Market.Publish.Kind.Object.Line".AsLocale("A thing to put in a world.");
    private static readonly LocaleText KindShaderLine = "Market.Publish.Kind.Shader.Line".AsLocale("A material orb with a shader of its own.");
    private static readonly LocaleText KindMaterialLine = "Market.Publish.Kind.Material.Line".AsLocale("A material orb to paint things with.");
    private static readonly LocaleText KindToolLine = "Market.Publish.Kind.Tool.Line".AsLocale("Something to equip and use.");
    private static readonly LocaleText KindScriptLine = "Market.Publish.Kind.Script.Line".AsLocale("A packed Loom graph that does something.");
    private static readonly LocaleText KindAudioLine = "Market.Publish.Kind.Audio.Line".AsLocale("A sound or a song on an audio orb.");
    private static readonly LocaleText LockLocked = "Market.Publish.Lock.Locked".AsLocale("Locked");
    private static readonly LocaleText LockLockedLine = "Market.Publish.Lock.Locked.Line".AsLocale("People can wear it and save it. Nobody can export it or take its parts out.");
    private static readonly LocaleText LockOpen = "Market.Publish.Lock.Open".AsLocale("Open");
    private static readonly LocaleText LockOpenLine = "Market.Publish.Lock.Open.Line".AsLocale("No lock. Whoever takes it can change it, take it apart and export it.");
    private static readonly LocaleText AddParts = "Market.Publish.AddParts".AsLocale("Let people add their own accessories");
    private static readonly LocaleText AddPartsHint = "Market.Publish.AddParts.Hint".AsLocale("What they put on stays theirs. Your parts stay locked.");
    private static readonly LocaleText AddPartsOpen = "Market.Publish.AddParts.Open".AsLocale("An open item takes anything already.");
    private static readonly LocaleText PriceLabel = "Market.Publish.Price".AsLocale("Price");
    private static readonly LocaleText PricePaid = "Market.Publish.Price.Paid".AsLocale("Paid");
    private static readonly LocaleText PriceLater = "Market.Publish.Price.Later".AsLocale("Everything is free for now. Paid items open later.");
    private static readonly LocaleText TrialLabel = "Market.Publish.Trial".AsLocale("Try on before buying");
    private static readonly LocaleText TrialHint = "Market.Publish.Trial.Hint".AsLocale("Comes with paid items. People wear it this long, they can't save, spawn or change it.");
    private static readonly LocaleText TrialDays = "Market.Publish.Trial.Days".AsLocale("{0, plural, one {# day} other {# days}}");
    private static readonly LocaleText VisibilityLabel = "Market.Publish.Visibility".AsLocale("Who can find it");
    private static readonly LocaleText ListedHint = "Market.Publish.Visibility.Listed.Hint".AsLocale("Anyone can find it in the Market and on your store");
    private static readonly LocaleText UnlistedHint = "Market.Publish.Visibility.Unlisted.Hint".AsLocale("Only people with a link to it can open it. It isn't on any list");
    private static readonly LocaleText PrivateHint = "Market.Publish.Visibility.Private.Hint".AsLocale("Only you can see it");
    private static readonly LocaleText MatureHint = "Market.Publish.Mature.Hint".AsLocale("Only for accounts with a verified age, and left out of searches unless they ask");
    private static readonly LocaleText Rights = "Market.Publish.Rights".AsLocale("I made this, or I have the right to share it");
    private static readonly LocaleText RightsHint = "Market.Publish.Rights.Hint".AsLocale("Needed to publish. Things shared without the right get taken down.");
    private static readonly LocaleText Publish = "Market.Publish.Button".AsLocale("Publish");
    private static readonly LocaleText SaveDetails = "Market.Publish.SaveDetails".AsLocale("Save details");
    private static readonly LocaleText Saved = "Market.Publish.Saved".AsLocale("Details saved.");
    private static readonly LocaleText SavedReview = "Market.Publish.Saved.Review".AsLocale("Sent for review. Everyone sees the old details until a moderator has looked.");
    private static readonly LocaleText EditNote = "Market.Publish.EditNote".AsLocale("Protection and the item itself change with a new version: press Update on My store.");
    private static readonly LocaleText Facts = "Market.Publish.Facts".AsLocale("Version {0} · {1} · {2, plural, one {# get} other {# gets}}");
    private static readonly LocaleText Checking = "Market.Publish.Checking".AsLocale("Checking it's all yours…");
    private static readonly LocaleText ReadyNote = "Market.Publish.Ready.Review".AsLocale("A moderator looks at it before it goes up. You can change everything but the item itself later.");
    private static readonly LocaleText NeedsRights = "Market.Publish.NeedsRights".AsLocale("Tick the rights box to publish.");
    private static readonly LocaleText Sending = "Market.Publish.Sending".AsLocale("Sending it up…");
    private static readonly LocaleText Done = "Market.Publish.Done.Review".AsLocale("Sent for review. It goes up once a moderator has looked at it.");
    private static readonly LocaleText SignedOut = "Market.Publish.SignedOut".AsLocale("Sign in to publish to the Market.");
    private static readonly LocaleText NotVerified = "Market.Publish.NotVerified".AsLocale("Verify your email first. Publishing needs a verified account, the link went to {0}.");
    private static readonly LocaleText NoStore = "Market.Publish.NoStore".AsLocale("You need a store first. It's where everything you publish lives, and it takes a minute.");
    private static readonly LocaleText MakeStore = "Market.Publish.MakeStore".AsLocale("Make my store");
    private static readonly LocaleText NotYours = "Market.Publish.NotYours".AsLocale("Only things that are all yours can go on the Market. {0}");
    private static readonly LocaleText SharedIn = "Market.Publish.SharedIn".AsLocale("This one was shared with you.");
    private static readonly LocaleText GroupItem = "Market.Publish.GroupItem".AsLocale("This one belongs to a group, and stores are for people for now.");

    public enum Gate
    {
        Checking,
        Ready,
        SignedOut,
        NotVerified,
        NoStore,
        NotYours,
    }

    private static readonly string[] Visibilities = { MarketVisibility.Listed, MarketVisibility.Unlisted, MarketVisibility.Private };

    public Action? MakeStorePressed;
    public Action<MarketDetail>? Published;

    private readonly BigAction _publish;
    private readonly ImageProvider _turnPicture;
    private Slot? _held;
    private string _itemName = string.Empty;
    private string? _itemPicture;
    private string _facts = string.Empty;
    private string _name = string.Empty;
    private string _description = string.Empty;
    private string _freeTag = string.Empty;
    private string _kind = MarketKinds.Avatar;
    private bool _kindPicked;
    // an avatar only goes up as an avatar and anything else never does, the service holds the item to that
    private bool _avatarItem;
    private bool _done;
    private string _lock = MarketLock.Locked;
    private bool _parts = true;
    private bool _mature;
    private bool _rights;
    private string _visibility = MarketVisibility.Listed;
    private readonly List<string> _tags = new();
    private MarketDetail? _listing;
    private string? _picture;
    private IAssetProvider<TextureAsset>? _spin;
    private int _spinMade;
    private MarketSpinSheet? _spinSheet;
    private bool _filming;
    // the core's own look at the thing, on its world. a protection still being checked asks again a second later
    private bool _judging;
    private double _judgeAt = -1;
    private Gate _gate = Gate.Checking;
    private string _refusal = string.Empty;
    private bool _busy;
    private int _ticket;

    public Gate Shown => _gate;
    public BigAction PublishButton => _publish;

    public MarketPublishPage(MarketScreen screen, Dashboard dash, Slot host) : base(screen, dash, host, "MarketPublish")
    {
        _publish = AddButton("market", Publish, Hue, BigAction.Look.Main, PublishPressed);
        var turntable = screen.Slot.AddSlot("MarketTurntable");
        turntable.ActiveSelf.Value = false;
        _turnPicture = turntable.AttachComponent<ImageProvider>();
    }

    // OPENING

    // from = the inventory row it was spawned from, for its picture and size
    public void OpenForSlot(Slot held, InventoryEntry? from = null)
    {
        Reset();
        _held = held;
        _itemName = _name = from?.Name ?? held.Name.Value ?? string.Empty;
        _itemPicture = from?.ThumbnailHash;
        _facts = from is { } entry ? Lumora.Core.Inventory.FormatBytes(entry.SizeBytes) : string.Empty;
        _avatarItem = held.GetComponent<Lumora.Core.Components.Avatar.AvatarForm>() != null;
        _kind = _avatarItem ? MarketKinds.Avatar : MarketKinds.Object;
        GuessKind();
        ReadGate();
        JudgeHeld();
        TakeTurntable();
        Apply();
    }

    // one of your listings, its details only. the item and its protection go up as a new version instead
    public void OpenForListing(MarketDetail listing)
    {
        Reset();
        _listing = listing;
        _itemName = _name = listing.Name;
        _description = listing.Description;
        _kind = listing.Kind;
        _avatarItem = listing.Kind == MarketKinds.Avatar;
        _lock = listing.Locked ? MarketLock.Locked : MarketLock.Open;
        _parts = listing.PartsAllowed;
        _mature = listing.Mature;
        _visibility = listing.Visibility;
        _tags.AddRange(listing.Tags);
        _facts = F(Facts, listing.Version, Lumora.Core.Inventory.FormatBytes(listing.Size), listing.Gets);
        if (!string.IsNullOrEmpty(listing.SpinHash) && QuickWorldFeed.Of(Dash) is { } feed)
        {
            _spin = feed.Pictures.For(new QuickWorldEntry { Key = "spin-" + listing.Id, PictureHash = listing.SpinHash }, large: true);
            _spinMade = listing.SpinFrames;
        }
        _gate = listing.CanEdit ? Gate.Ready : Gate.NotYours;
        _rights = true;
        Apply();
    }

    private void Reset()
    {
        _ticket++;
        _held = null;
        _itemPicture = null;
        _itemName = _name = _description = _freeTag = _facts = _refusal = string.Empty;
        _kind = MarketKinds.Avatar;
        _kindPicked = _done = _avatarItem = false;
        _lock = MarketLock.Locked;
        _parts = true;
        _mature = _rights = _busy = false;
        _visibility = MarketVisibility.Listed;
        _tags.Clear();
        _listing = null;
        _picture = null;
        _spin = null;
        _spinMade = 0;
        _spinSheet = null;
        _filming = _judging = false;
        _judgeAt = -1;
        _gate = Gate.Checking;
        Hush();
        if (!Root.ActiveSelf.Value)
            Show();
    }

    // signed in, verified, a store. what fails first is what the page says
    private void ReadGate()
    {
        var client = Engine.Current?.CDNClient;
        if (client == null || !Lumora.Core.Inventory.IsSignedIn)
        {
            _gate = Gate.SignedOut;
            return;
        }
        if (AccountEmail.Known && !AccountEmail.Verified)
        {
            _gate = Gate.NotVerified;
            return;
        }
        _gate = Gate.Checking;
        int ticket = _ticket;
        Screen.StartTask(async () =>
        {
            var store = await client.GetMyMarketStore();
            await WorldContext.ToWorld();
            // a thing that isn't all yours says so whatever the store says
            if (ticket != _ticket || _gate == Gate.NotYours)
                return;
            _gate = store.Success ? Gate.Ready : store.Error == MarketErrors.NoStore ? Gate.NoStore : Gate.Checking;
            if (store.Failed && _gate == Gate.Checking)
                Say(MarketWords.Problem(store.Error, store.Message), DashTheme.Warning);
            Apply();
        });
    }

    private void Refuse(Gate gate, string why)
    {
        _gate = gate;
        _refusal = why;
    }

    // what the thing looks like it is, read on its own world. a kind picked by hand meanwhile stays
    private void GuessKind()
    {
        var held = _held;
        var world = held?.World;
        var ui = Screen.World;
        if (held == null || world == null || world.IsDestroyed || ui == null)
            return;
        int ticket = _ticket;
        world.RunSynchronously(() =>
        {
            string kind = MarketKindGuess.Of(held);
            ui.RunSynchronously(() =>
            {
                if (ticket != _ticket)
                    return;
                _avatarItem = kind == MarketKinds.Avatar;
                if (!_kindPicked || _avatarItem)
                    _kind = kind;
                Rebuild();
            });
        });
    }

    // sign in, email and store come from ReadGate, this is the part only the thing's own world can answer
    private void JudgeHeld()
    {
        var held = _held;
        var world = held?.World;
        var ui = Screen.World;
        if (held == null || world == null || world.IsDestroyed || ui == null)
            return;
        _judging = true;
        int ticket = _ticket;
        var draft = Draft() with { Rights = true };
        world.RunSynchronously(() =>
        {
            var refused = MarketPublish.RefusedHere(held, draft);
            ui.RunSynchronously(() =>
            {
                if (ticket != _ticket)
                    return;
                if (refused.Key == MarketCoreLocale.StillChecking.Key)
                {
                    _judgeAt = ui.Time.TotalTime + 1.0;
                    return;
                }
                _judging = false;
                if (!refused.IsEmpty && refused.Key != MarketCoreLocale.SignIn.Key && refused.Key != MarketCoreLocale.Verify.Key)
                    Refuse(Gate.NotYours, refused.Resolve());
                Apply();
            });
        });
    }

    public override void Tick()
    {
        base.Tick();
        if (_judgeAt < 0 || Screen.World is not { } ui || ui.Time.TotalTime < _judgeAt)
            return;
        _judgeAt = -1;
        JudgeHeld();
    }

    // a store was just made, so the page can go on
    public void StoreMade()
    {
        if (_gate == Gate.NoStore)
            _gate = Gate.Ready;
        Apply();
    }

    private void Apply()
    {
        _publish.Set(_listing != null ? SaveDetails : Publish, _listing != null ? "save" : "market");
        bool turning = _filming;
        _publish.SetAvailable(_gate == Gate.Ready && !_busy && !turning && !_judging && !_done);
        // the notice at the top says it once it's sent, the foot stays quiet
        if (_done)
            Hush();
        else if (_gate == Gate.Ready && !_busy && _listing != null)
            Hush();
        else if (_gate == Gate.Ready && turning)
            Say(TurntableWait, DashTheme.TextDim);
        else if (_gate == Gate.Ready && !_busy)
            Say(_rights ? ReadyNote : NeedsRights, DashTheme.TextMuted);
        else if (_gate == Gate.Checking || _gate == Gate.Ready && _judging)
            Say(Checking, DashTheme.TextDim);
        else if (!_busy)
            Hush();
        RelayFoot();
        Rebuild();
    }

    private QuickWorldEntry Picture() => new()
    {
        Key = "market-publish", Name = string.IsNullOrWhiteSpace(_name) ? _itemName : _name, PictureHash = _picture ?? _listing?.PictureHash ?? _itemPicture,
        Icon = MarketLook.IconOf(_kind),
    };

    private string KindWord(string kind) => MarketWords.Kind(kind).Resolve();

    protected override void Compose()
    {
        if (Notice() is { } notice)
            Rows.AddRoot(notice);

        Section("item", SectionItem);
        var picture = new SheetPicture("picture", LocaleText.Empty) { Read = Picture, Detail = string.Join(" · ", new[] { KindWord(_kind), _facts }.Where(x => x.Length > 0)) };
        // the picture goes up with a new version, the details of a listing don't carry one
        if (_listing == null)
            picture.Buttons.Add((ChoosePicture, "image", () => PickPicture(hash => _picture = hash)));
        Rows.AddRoot(picture);
        ComposePicker();
        var strip = new MarketSpinStrip("spin", Turntable)
        {
            Sheet = () => _spin, Frames = MarketSpinCapture.Frames, Made = _spinMade,
            DetailText = _filming ? TurntableGoing : TurntableLine,
        };
        strip.Buttons.Add((TurntableAgain, "rotate", TakeTurntable));
        Rows.AddRoot(strip);
        Rows.AddRoot(new ListingTextField("name", PublishPage.LabelName) { Read = () => _name, Write = text => { _name = text ?? string.Empty; Reread(); }, MaxLength = DashTextField.WorldNameLength });
        Rows.AddRoot(new SheetArea("description", PublishPage.LabelDescription)
        {
            Read = () => _description, Write = text => _description = text ?? string.Empty, Placeholder = DescriptionHint, MaxLength = 2048, Tall = 76f,
        });
        // the kind is set for good once it's up
        Rows.AddRoot(new SheetTiles("kind")
        {
            Options = KindTiles(), Read = () => _kind, Interactable = _listing == null && !_avatarItem,
            Write = kind => { if (_listing == null) Pick(() => { _kind = kind; _kindPicked = true; }); },
        });
        var tags = _tags.Select(tag => (tag, "#" + tag, string.Empty)).ToList();
        if (tags.Count > 0)
            Rows.AddRoot(new SheetPicks("tags", PublishPage.LabelTags) { Options = tags, Picked = _tags.Contains, Press = tag => Pick(() => _tags.Remove(tag)) });
        Rows.AddRoot(new ListingTextField("owntag", tags.Count > 0 ? MarketWords.AnotherTag : PublishPage.LabelTags)
        {
            Read = () => _freeTag, Write = AddFreeTag, Placeholder = PublishPage.MoreTagsHint.Resolve(), MaxLength = WorldTags.MaxLength, DetailText = MarketWords.TagHint,
        });
        Rows.AddRoot(new ListingToggle("mature", PublishPage.Mature) { Read = () => _mature, Write = value => _mature = value, DetailText = MatureHint });

        Section("protect", SectionProtect);
        Rows.AddRoot(new SheetTiles("lock")
        {
            Options = new[]
            {
                (MarketLock.Locked, LockLocked.Resolve(), LockLockedLine.Resolve(), "lock"),
                (MarketLock.Open, LockOpen.Resolve(), LockOpenLine.Resolve(), "unlock"),
            },
            Read = () => _lock, Write = mode => { if (_listing == null) Pick(() => _lock = mode); }, Interactable = _listing == null,
        });
        bool locked = _lock == MarketLock.Locked;
        Rows.AddRoot(new ListingToggle("parts", AddParts)
        {
            Read = () => !locked || _parts, Write = value => _parts = value, Interactable = locked && _listing == null,
            DetailText = _listing != null ? EditNote : locked ? AddPartsHint : AddPartsOpen,
        });

        Section("price", SectionPrice);
        Rows.AddRoot(new ListingChoice("price", PriceLabel)
        {
            Options = new[] { MarketWords.Free.Resolve(), PricePaid.Resolve() }, Read = () => 0, Write = _ => { }, Interactable = false, DetailText = PriceLater,
        });
        Rows.AddRoot(new ListingSlider("trial", TrialLabel)
        {
            Min = MarketLimits.TrialDaysMin, Max = MarketLimits.TrialDaysMax, Step = 1f, Read = () => MarketLimits.TrialDaysDefault, Write = _ => { },
            Format = days => TrialDays.WithArgs((int)days).Resolve(), Interactable = false, DetailText = TrialHint,
        });

        Section("find", SectionFind);
        Rows.AddRoot(new ListingChoice("visibility", VisibilityLabel)
        {
            Options = new[] { PublishPage.Listed.Resolve(), PublishPage.Unlisted.Resolve(), PublishPage.Private.Resolve() },
            Read = () => Array.IndexOf(Visibilities, _visibility), Write = index => Pick(() => _visibility = Visibilities[index]),
            DetailText = _visibility == MarketVisibility.Listed ? ListedHint : _visibility == MarketVisibility.Unlisted ? UnlistedHint : PrivateHint,
        });
        if (_listing == null)
            Rows.AddRoot(new ListingToggle("rights", Rights) { Read = () => _rights, Write = value => { _rights = value; Apply(); }, DetailText = RightsHint });
    }

    private (string Id, string Name, string Line, string Icon)[] KindTiles()
    {
        if (_avatarItem)
            return new[] { (MarketKinds.Avatar, KindWord(MarketKinds.Avatar), KindAvatarLine.Resolve(), MarketLook.IconOf(MarketKinds.Avatar)) };
        return new[]
        {
            (MarketKinds.Accessory, KindWord(MarketKinds.Accessory), KindAccessoryLine.Resolve(), MarketLook.IconOf(MarketKinds.Accessory)),
            (MarketKinds.Object, KindWord(MarketKinds.Object), KindObjectLine.Resolve(), MarketLook.IconOf(MarketKinds.Object)),
            (MarketKinds.Shader, KindWord(MarketKinds.Shader), KindShaderLine.Resolve(), MarketLook.IconOf(MarketKinds.Shader)),
            (MarketKinds.Material, KindWord(MarketKinds.Material), KindMaterialLine.Resolve(), MarketLook.IconOf(MarketKinds.Material)),
            (MarketKinds.Tool, KindWord(MarketKinds.Tool), KindToolLine.Resolve(), MarketLook.IconOf(MarketKinds.Tool)),
            (MarketKinds.Script, KindWord(MarketKinds.Script), KindScriptLine.Resolve(), MarketLook.IconOf(MarketKinds.Script)),
            (MarketKinds.Audio, KindWord(MarketKinds.Audio), KindAudioLine.Resolve(), MarketLook.IconOf(MarketKinds.Audio)),
        };
    }

    private MarketNotice? Notice()
    {
        if (_done)
        {
            var sent = new MarketNotice("done", Done) { Icon = "shield", Ink = Hue };
            sent.Buttons.Add((MarketLocale.MyStore, "market", () => Window.OpenMine()));
            return sent;
        }
        switch (_gate)
        {
            case Gate.SignedOut:
                return new MarketNotice("gate", SignedOut) { Icon = "lock" };
            case Gate.NotVerified:
            {
                var notice = new MarketNotice("gate", NotVerified.WithArgs(AccountEmail.Address ?? string.Empty)) { Icon = "alert" };
                notice.Buttons.Add((AccountEmailLocale.SendAgain, "refresh", () => _ = AccountEmail.ResendAsync()));
                return notice;
            }
            case Gate.NoStore:
            {
                var notice = new MarketNotice("gate", NoStore) { Icon = "market", Ink = Hue };
                notice.Buttons.Add((MakeStore, "plus", () => MakeStorePressed?.Invoke()));
                return notice;
            }
            case Gate.NotYours:
                return new MarketNotice("gate", NotYours.WithArgs(_refusal)) { Icon = "lock" };
            default:
                return null;
        }
    }

    private void Pick(Action write)
    {
        write();
        Rebuild();
    }

    private void AddFreeTag(string typed)
    {
        _freeTag = string.Empty;
        if (string.IsNullOrWhiteSpace(typed))
            return;
        var tag = WorldTags.Normalize(typed);
        if (tag == null || WorldTags.IsSystem(typed))
        {
            _freeTag = typed;
            Say(PublishPage.BadTag, DashTheme.Warning);
            return;
        }
        // the row is still writing its own text here, so removing it has to wait an update
        Screen.World?.RunInUpdates(1, () =>
        {
            if (!_tags.Contains(tag) && _tags.Count < WorldTags.MaxTags)
                Pick(() => _tags.Add(tag));
        });
    }

    // filmed on this machine from the thing itself. no frames come early, the strip keeps its placeholders until the
    // whole sheet is in, and the same sheet goes up with the listing
    private void TakeTurntable()
    {
        var held = _held;
        if (held == null || held.IsDestroyed || _filming)
            return;
        int ticket = _ticket;
        _filming = true;
        _spin = null;
        _spinSheet = null;
        _spinMade = 0;
        Screen.StartTask(async () =>
        {
            var sheet = await MarketSpinCapture.CaptureAsync(held);
            // the page shows it off this machine's own store, it only goes to the service with the listing
            string? local = sheet != null && Engine.Current?.LocalDB is { } db ? await db.SaveAssetAsync(sheet.Bytes, sheet.Extension) : null;
            await WorldContext.ToWorld();
            if (ticket != _ticket)
                return;
            _filming = false;
            _spinSheet = sheet;
            if (sheet != null && !string.IsNullOrEmpty(local))
            {
                _turnPicture.URL.Value = new Uri(local);
                _spin = _turnPicture;
                _spinMade = sheet.Frames;
            }
            Apply();
        });
    }

    // ACTIONS

    private void SaveDetailsPressed(MarketDetail listing)
    {
        var client = Engine.Current?.CDNClient;
        if (client == null)
            return;
        _busy = true;
        Apply();
        int ticket = _ticket;
        var edit = new MarketListingEdit
        {
            Name = string.IsNullOrWhiteSpace(_name) ? listing.Name : _name.Trim(), Description = _description.Trim(), Tags = _tags.ToList(), Mature = _mature,
        };
        // what shoppers read waits for staff, who can find it is the creator's own call. marking it mature only hides it
        // from more people, so that one goes up at once
        bool reviewed = edit.Name != listing.Name || edit.Description != listing.Description.Trim() || !edit.Tags!.SequenceEqual(listing.Tags)
            || listing.Mature && !_mature;
        bool moved = _visibility != listing.Visibility;
        string wanted = _visibility;
        Screen.StartTask(async () =>
        {
            var edited = await client.EditMarketListing(listing.Id, edit);
            if (edited.Success && moved)
                edited = await client.SetMarketListingVisibility(listing.Id, wanted);
            await WorldContext.ToWorld();
            if (ticket != _ticket)
                return;
            _busy = false;
            if (edited.Failed || edited.Data == null)
            {
                Apply();
                Say(MarketWords.Problem(edited.Error, edited.Message), DashTheme.Warning);
                return;
            }
            _listing = edited.Data;
            Apply();
            Say(reviewed ? SavedReview : Saved, DashTheme.Positive);
            Published?.Invoke(edited.Data);
        });
    }

    private MarketPublishDraft Draft() => new()
    {
        Kind = _kind,
        Name = string.IsNullOrWhiteSpace(_name) ? _itemName : _name.Trim(),
        Description = _description.Trim(),
        Tags = _tags.ToList(),
        Mature = _mature,
        Lock = _lock,
        PartsAllowed = _lock == MarketLock.Locked && _parts,
        Price = 0,
        Visibility = _visibility,
        PictureHash = _picture,
        Rights = _rights,
        Spin = _spinSheet,
    };

    private void PublishPressed()
    {
        if (_gate != Gate.Ready || _busy)
            return;
        if (_listing != null)
        {
            SaveDetailsPressed(_listing);
            return;
        }
        if (!_rights)
        {
            Say(NeedsRights, DashTheme.Warning);
            return;
        }
        var held = _held;
        var ui = Screen.World;
        if (held == null || held.IsDestroyed || ui == null)
        {
            Say(MarketCoreLocale.NothingThere, DashTheme.Warning);
            return;
        }
        _busy = true;
        Apply();
        Say(Sending, DashTheme.TextDim);
        int ticket = _ticket;
        MarketPublish.Start(ui, held, Draft(), report =>
        {
            if (ticket != _ticket)
                return;
            if (!report.Ended)
            {
                Say(report.Words, DashTheme.TextDim);
                return;
            }
            _busy = false;
            if (report.Step == MarketPublishStep.Refused)
            {
                if (report.Words.Key == MarketCoreLocale.NoStore.Key)
                    _gate = Gate.NoStore;
                Apply();
                Say(report.Words, DashTheme.Warning);
                return;
            }
            _done = true;
            View.ResetToTop();
            Apply();
            if (report.Listing is { } listing)
                Published?.Invoke(listing);
        });
    }
}
