// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Components.UI.Worlds;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.WorldBrowsing;

namespace Lumora.Core.Components.UI;

[ComponentCategory("Hidden")]
[UserspaceOnly]
public sealed partial class QuickWorldPage : QuickPage
{
    private const float CardPad = 14f;
    private const float PlaceRow = 40f;
    private const float PlaceHead = 22f;
    private const int PlaceFaces = 3;

    private sealed class PlaceLine
    {
        public Slot Slot = null!;
        public Text Host = null!;
        public Text People = null!;
        public BigAction Go = null!;
        public LiveSession? Session;
        public readonly List<(Slot Slot, QuickFace Face)> Faces = new();
    }

    private QuickWorldEntry? _entry;
    private BigTitleRow? _head;
    private BigPane? _pane;
    private Slot? _art;
    private Slot? _standIn;
    private Slot? _imageSlot;
    private RawImage? _image;
    private Slot? _mature;
    private Text? _by;
    private Text? _people;
    private Image? _peopleGlyph;
    private Text? _warnings;
    private Text? _description;
    private BigGoButton? _go;
    private Slot? _places;
    private readonly List<PlaceLine> _placeLines = new();
    private Slot? _own;
    private Text? _ownHead;
    private QuickAccessPicker? _access;
    private BigAction? _start;
    private Slot? _actions;
    private BigAction? _save;
    private BigAction? _pin;
    private BigAction? _more;
    private Text? _status;

    private readonly object _gate = new();
    private Task<string?>? _starting;
    private string _startingName = string.Empty;
    private string? _startFailure;
    private Task<ListAnswer>? _saving;
    private string? _saveFailure;
    private DateTime _joinedAt = DateTime.MaxValue;
    private bool _underWay;
    private string _joiningHost = string.Empty;
    private string? _refusal;
    private bool _pinFull;

    // set by BigWorldsPage, it owns the list and the search box
    internal Action? GoBack;
    internal Action<string>? SearchFor;

    public override LocaleText Title => LocaleText.Plain(_entry?.Name ?? string.Empty);

    internal QuickWorldEntry? Entry => _entry;
    internal BigTitleRow? Head => _head;
    internal BigPane? Pane => _pane;
    internal BigGoButton? GoButton => _go;
    internal QuickAccessPicker? AccessPicker => _access;
    internal BigAction? StartButton => _start;
    internal BigAction? SaveButton => _save;
    internal BigAction? PinButton => _pin;
    internal BigAction? MoreButton => _more;
    public string StatusShown => _status != null && _status.Slot.ActiveSelf.Value ? _status.Content.Value : string.Empty;
    public string DescriptionShown => _description?.Content.Value ?? string.Empty;
    public string PeopleShown => _people?.Content.Value ?? string.Empty;
    public bool PictureShown => _imageSlot?.ActiveSelf.Value == true;
    public int PlacesShown => _placeLines.FindAll(p => p.Slot.ActiveSelf.Value).Count;
    public bool OwnShown => _own?.ActiveSelf.Value == true;

    internal Slot? PlaceButton(int index) => index < _placeLines.Count ? _placeLines[index].Go.Slot : null;

    internal void Open(QuickWorldEntry entry)
    {
        if (_entry == null || !string.Equals(_entry.Key, entry.Key, StringComparison.Ordinal))
        {
            _refusal = null;
            _joinedAt = DateTime.MaxValue;
            _underWay = false;
            _pinFull = false;
            lock (_gate)
            {
                _startFailure = null;
                _saveFailure = null;
            }
            CloseMore();
            _keepPanel?.Close();
            _form?.Close();
            _sessionOrder.Clear();
            _pane?.ToTop();
        }
        _entry = entry;
        _relay = true;
        if (entry.Published)
            _ = WorldDirectory.GetWorldAsync(entry.WorldId!);
    }

    protected override void Build(Slot root, Dashboard dash)
    {
        var head = SettingsUI.Child(root, "Head", new float2(0f, 1f), new float2(1f, 1f), new float2(Side, -(PadTop + HeadHeight)), new float2(-Side, -PadTop));
        _head = new BigTitleRow(dash, head, () => Back());
        _pane = new BigPane(SettingsUI.Fill(root, "Body", Side, 0f, Side, PadTop + HeadHeight + HeadGap), Rich ? DashWindow.GripSize : 0f);
        var body = _pane.Content;

        BuildPicture(dash, body);
        _by = Words(body, "By", Semibold(dash), DashTheme.FontBody, DashTheme.Text);
        _people = Words(body, "People", Semibold(dash), DashTheme.FontSmall, DashTheme.TextDim);
        _peopleGlyph = Part(body, "PeopleGlyph").AttachComponent<Image>();
        _peopleGlyph.Texture.Target = dash.IconProvider("avatar");
        _peopleGlyph.PreserveAspect.Value = true;
        _peopleGlyph.HitTarget.Value = false;
        _peopleGlyph.Tint.Value = DashTheme.TextDim;
        _warnings = Words(body, "Warnings", Semibold(dash), 12.5f, DashTheme.Warning);
        _description = Wrapped(Words(body, "Description", Regular(dash), 13.5f, DashTheme.Text));

        _go = new BigGoButton(dash, Part(body, "Go"), "worlds", ActionColour.Of(ActionColour.Join), PressGo, PressCancel);

        _places = Part(body, "Places");
        _places.AttachComponent<DrawBatchRoot>();
        SettingsUI.Panel(_places, BigPaint.Card, BigPaint.CardRim, DashTheme.RadiusCard);
        var placesHead = SettingsUI.Label(_places, "Head", Semibold(dash), DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(CardPad, -(10f + 18f)), new float2(-CardPad, -10f)).Shrinks();
        placesHead.HitTarget.Value = false;
        LocaleTextRegistry.Bind(placesHead, QuickWorldLocale.AlsoOpen);
        _places.ActiveSelf.Value = false;

        _own = Part(body, "Own");
        _own.AttachComponent<DrawBatchRoot>();
        SettingsUI.Panel(_own, BigPaint.Card, BigPaint.CardRim, DashTheme.RadiusCard);
        _ownHead = SettingsUI.Label(_own, "Head", Semibold(dash), DashTheme.FontBody, DashTheme.Text, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(CardPad, -(CardPad + 20f)), new float2(-CardPad, -CardPad)).Shrinks();
        _ownHead.HitTarget.Value = false;
        LocaleTextRegistry.Bind(_ownHead, QuickWorldLocale.OwnTitle);
        _access = new QuickAccessPicker(dash, Part(_own, "Who"), () => Poll());
        _start = new BigAction(dash, Part(_own, "Start"), "plus", QuickWorldLocale.StartMine, ActionColour.Of(ActionColour.Host), BigAction.Look.Main, PressStart, centred: true);

        _actions = Part(body, "Actions");
        _save = new BigAction(dash, Part(_actions, "Save"), "save", QuickWorldLocale.Save, ActionColour.Of(ActionColour.Keep), BigAction.Look.Plain, PressSave, centred: true);
        _pin = new BigAction(dash, Part(_actions, "Pin"), "pin", QuickWorldLocale.PinOn, ActionColour.Of(ActionColour.Workspace), BigAction.Look.Plain, PressPin, centred: true);
        _more = new BigAction(dash, Part(_actions, "More"), "more", QuickWorldLocale.More, DashTheme.TextDim, BigAction.Look.Plain, PressMore, centred: true);
        BuildMore(dash, body);
        if (Rich)
            BuildRich(dash, body);

        _status = Wrapped(Words(body, "Status", Regular(dash), 12.5f, DashTheme.Warning));
        _status.Slot.ActiveSelf.Value = false;
    }

    private void BuildPicture(Dashboard dash, Slot body)
    {
        _art = Part(body, "Picture");
        _art.AttachComponent<DrawBatchRoot>();
        _standIn = SettingsUI.Fill(_art, "StandIn");
        SettingsUI.Panel(_standIn, DashTheme.Field, color.Transparent, DashTheme.RadiusCard);
        var glyph = SettingsUI.Child(_standIn, "Glyph", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f), new float2(-22f, -22f), new float2(22f, 22f))
            .AttachComponent<Image>();
        glyph.Texture.Target = dash.IconProvider("worlds");
        glyph.PreserveAspect.Value = true;
        glyph.HitTarget.Value = false;
        glyph.Tint.Value = BigPaint.Mix(DashTheme.Field, DashTheme.TextMuted, 0.6f);
        _imageSlot = SettingsUI.Fill(_art, "Image");
        _image = _imageSlot.AttachComponent<RawImage>();
        _image.Cover.Value = true;
        _image.CornerRadius.Value = DashTheme.RadiusCard;
        _image.HitTarget.Value = false;
        _imageSlot.ActiveSelf.Value = false;
        _mature = SettingsUI.Child(_art, "Mature", new float2(0f, 1f), new float2(0f, 1f), new float2(10f, -32f), new float2(54f, -10f));
        SettingsUI.Panel(_mature, DashTheme.Backdrop.WithAlpha(0.8f), color.Transparent, 11f);
        var word = SettingsUI.FillLabel(_mature, "Text", Bold(dash), DashTheme.FontSmall, DashTheme.Negative);
        word.HitTarget.Value = false;
        LocaleTextRegistry.Bind(word, QuickWorldLocale.Mature);
        _mature.ActiveSelf.Value = false;
    }

    private static Slot Part(Slot body, string name) => SettingsUI.Child(body, name, float2.Zero, float2.Zero, float2.Zero, float2.Zero);

    private static Text Words(Slot body, string name, IAssetProvider<FontSet>? font, float size, in color ink)
    {
        var text = SettingsUI.Label(body, name, font, size, ink, TextHorizontalAlignment.Left, float2.Zero, float2.Zero, float2.Zero, float2.Zero).Shrinks();
        text.HitTarget.Value = false;
        return text;
    }

    private static Text Wrapped(Text text)
    {
        text.AutoSizeHorizontal.Value = false;
        text.WordWrap.Value = true;
        text.VerticalAlignment.Value = TextVerticalAlignment.Top;
        return text;
    }

    private void PressGo()
    {
        var entry = _entry;
        if (entry == null)
            return;
        if (entry.Open is { } world)
            Worlds?.FocusWorld(world);
        else if (TargetOf(entry) is { } session)
            Join(session);
        else
            PressStart();
    }

    private void Join(LiveSession session)
    {
        lock (_gate)
            _startFailure = null;
        _refusal = QuickWorldJoin.Join(session);
        _joiningHost = QuickWorldWords.HostOf(session);
        _joinedAt = _refusal == null ? DateTime.UtcNow : DateTime.MaxValue;
        _underWay = false;
        if (_refusal == null && session.IsOpenHere)
        {
            // already open in the background, nothing to wait for
            _joinedAt = DateTime.MaxValue;
            StepAside();
        }
        Poll();
    }

    // the menu would block the view of the world, a dash window doesnt
    private void StepAside()
    {
        if (!Rich)
            QuickActions.CloseDash();
    }

    private static LiveSession? TargetOf(QuickWorldEntry entry, bool friendsFirst)
        => (friendsFirst ? BestFor(entry) : entry.Busiest) ?? entry.Here ?? entry.FullOne;

    private LiveSession? TargetOf(QuickWorldEntry entry) => TargetOf(entry, Rich);

    private void PressCancel()
    {
        JoinFlow.Cancel();
        _joinedAt = DateTime.MaxValue;
        _underWay = false;
        Poll();
    }

    private void PressStart()
    {
        var entry = _entry;
        if (entry == null || _access == null || _starting is { IsCompleted: false })
            return;
        _refusal = null;
        _joinedAt = DateTime.MaxValue;
        _startingName = entry.Name;
        lock (_gate)
            _startFailure = null;
        var ui = World;
        _starting = Worlds is { } window ? window.StartAsync(entry, _access.Level) : QuickWorldJoin.Open(entry, _access.Level);
        _starting.ContinueWith(task =>
        {
            string? why = task.IsCompletedSuccessfully ? task.Result : PublishedWorldWords.Failed.Resolve();
            if (why != null)
            {
                lock (_gate)
                    _startFailure = QuickWorldLocale.StartFailed(why).Resolve();
                return;
            }
            ui?.RunSynchronously(StepAside);
        }, TaskScheduler.Default);
        Poll();
    }

    private void PressSave()
    {
        var entry = _entry;
        if (entry?.WorldId == null || !entry.Published || _saving is { IsCompleted: false })
            return;
        string worldId = entry.WorldId;
        lock (_gate)
            _saveFailure = null;
        _saving = WorldDirectory.IsSaved(worldId) ? Unsave(worldId) : Save(worldId);
        _saving.ContinueWith(task =>
        {
            var answer = task.IsCompletedSuccessfully ? task.Result : null;
            if (answer is { Ok: true })
                return;
            string why = answer?.Error is { } code ? PublishedWorldWords.Problem(code, null) : QuickWorldLocale.NoAnswer.Resolve();
            lock (_gate)
                _saveFailure = QuickWorldLocale.SaveFailed(why).Resolve();
        }, TaskScheduler.Default);
        Poll();
    }

    // into the first of my lists, a person with none gets one made for it
    private static async Task<ListAnswer> Save(string worldId)
    {
        var lists = WorldDirectory.Lists;
        string? listId = lists.Count > 0 ? lists[0].Id : null;
        if (listId == null)
        {
            var made = await WorldDirectory.CreateListAsync(QuickWorldLocale.DefaultList.Resolve()).ConfigureAwait(false);
            if (!made.Ok || made.List == null)
                return made;
            listId = made.List.Id;
        }
        return await WorldDirectory.SaveAsync(listId, worldId).ConfigureAwait(false);
    }

    // out of every list it is in, so Saved never stays lit after a press
    private static async Task<ListAnswer> Unsave(string worldId)
    {
        ListAnswer? last = null;
        foreach (var list in WorldDirectory.ListsHolding(worldId))
        {
            last = await WorldDirectory.UnsaveAsync(list.Id, worldId).ConfigureAwait(false);
            if (!last.Ok)
                return last;
        }
        return last ?? new ListAnswer(null, null);
    }

    private void PressPin()
    {
        if (_entry is not { } entry || !Pinnable(entry))
            return;
        _pinFull = false;
        if (QuickPins.Has(QuickPins.Kind.World, entry.Key))
            QuickPins.Remove(QuickPins.Kind.World, entry.Key);
        else
            _pinFull = !QuickPins.Add(QuickPins.Kind.World, entry.Key, entry.Name, entry.PictureHash);
        Poll();
    }

    // a pin to an unpublished session would be dead as soon as it ends
    private static bool Pinnable(QuickWorldEntry entry) => entry.Published || entry.IsSave;

    protected override void OnShown()
    {
        WorldDirectory.Wake();
        _relay = true;
    }

    protected override void OnHidden() => CloseMore();

    protected internal override bool Back()
    {
        if (CloseMore())
            Poll();
        else
            GoBack?.Invoke();
        return true;
    }

    protected override void Poll()
    {
        var feed = Frame?.WorldFeed;
        if (_entry == null || feed == null || _go == null)
            return;
        _ = feed.Version;
        var entry = feed.Reread(_entry);
        _entry = entry;
        if (Rich)
        {
            PollRich(feed, entry);
            return;
        }
        _head!.Set(entry.Name, string.Empty, back: true);
        ListingStyle.SetText(_by!, entry.IsSave ? QuickWorldLocale.YourSave.Resolve() : QuickWorldWords.CreatorLine(entry));
        ListingStyle.SetText(_people!, QuickWorldWords.People(entry.People));
        Show(_people!.Slot, !entry.IsSave);
        Show(_peopleGlyph!.Slot, !entry.IsSave);
        string warnings = string.Join("  ·  ", QuickWorldWords.Warnings(entry));
        ListingStyle.SetText(_warnings!, warnings);
        Show(_warnings!.Slot, warnings.Length > 0);
        Describe(entry);
        Show(_mature!, entry.Mature);
        ShowPicture(feed, entry);

        _access!.Refresh();
        ShowGo(entry, feed.SignedIn);
        ShowPlaces(entry);
        ShowOwn(entry, feed.SignedIn);
        ShowActions(entry, feed.SignedIn);
        PollMore(entry);

        string? said;
        lock (_gate)
            said = _saveFailure;
        if (said == null && _pinFull)
            said = QuickEditLocale.Full.Resolve();
        ListingStyle.SetText(_status!, said ?? string.Empty);
        Show(_status!.Slot, said != null);
        if (_relay && _laidFor.x > 1f)
            Lay(_laidFor.x, _laidFor.y);
    }

    private void Show(Slot slot, bool shown)
    {
        if (slot.ActiveSelf.Value == shown)
            return;
        slot.ActiveSelf.Value = shown;
        _relay = true;
    }

    private void Describe(QuickWorldEntry entry)
    {
        bool own = entry.Description.Length > 0;
        string words = own ? entry.Description : entry.IsSave ? string.Empty
            : entry.Published ? QuickWorldLocale.NoDescription.Resolve() : QuickWorldLocale.NotPublished.Resolve();
        if (_description!.Content.Value != words)
        {
            _description.Content.Value = words;
            _relay = true;
        }
        ListingStyle.SetTextColor(_description, own ? DashTheme.Text : DashTheme.TextMuted);
    }

    private void ShowPicture(QuickWorldFeed feed, QuickWorldEntry entry)
    {
        var large = feed.Pictures.For(entry, large: true);
        var texture = PeoplePictureCache.Ready(large) ? large : feed.Pictures.For(entry);
        if (!ReferenceEquals(_image!.Texture.Target, texture))
            _image.Texture.Target = texture!;
        bool art = PeoplePictureCache.Ready(texture);
        ListingStyle.SetActive(_imageSlot!, art);
        ListingStyle.SetActive(_standIn!, !art);
    }

    // only one join or start at a time, the rest wait until it lands, fails or is cancelled
    private bool Going => _starting is { IsCompleted: false } || (_joinedAt != DateTime.MaxValue && JoinFlow.Stage == JoinStage.Joining);

    private void ShowGo(QuickWorldEntry entry, bool signedIn)
    {
        // only a join pressed on this page speaks here, the shared flow also carries orb and invite joins
        bool mine = _joinedAt != DateTime.MaxValue;
        var stage = mine ? JoinFlow.Stage : JoinStage.Idle;
        if (stage is JoinStage.Joining or JoinStage.Waiting)
        {
            _underWay = true;
            bool joining = stage == JoinStage.Joining;
            string far = joining && JoinFlow.Progress > 0f ? $"  {JoinFlow.Progress * 100f:0}%" : string.Empty;
            _go!.Set((joining ? QuickWorldLocale.Joining(_joiningHost) : QuickWorldLocale.WaitingAt(_joiningHost)).Resolve(), JoinFlow.StageText + far,
                available: false, cancels: true, progress: joining ? JoinFlow.Progress : -1f);
            return;
        }
        if (mine && _underWay && stage == JoinStage.Idle)
        {
            _joinedAt = DateTime.MaxValue;
            _underWay = false;
            if (entry.Here is { } arrived && QuickWorldJoin.InFront(arrived))
                StepAside();
        }
        if (_starting is { IsCompleted: false })
        {
            _go!.Set(QuickWorldLocale.Starting(_startingName).Resolve(), QuickWorldWords.AccessHint(_access!.Level), available: false);
            return;
        }
        string? trouble = _refusal;
        var loader = Engine.Current?.WorldLoadingService;
        if (trouble == null && stage == JoinStage.Failed && JoinFlow.Failure is { } failure && loader != null && loader.LastFailedAt >= _joinedAt)
            trouble = failure.Hint.Length > 0 ? QuickWorldLocale.JoinFailed(failure.Title, failure.Hint).Resolve() : failure.Title;
        if (trouble == null)
        {
            lock (_gate)
                trouble = _startFailure;
        }
        var (note, available) = Way(entry, signedIn);
        _go!.Set((entry.IsSave ? QuickWorldLocale.OpenIt : QuickWorldLocale.GoThere).Resolve(), trouble ?? note, available, warning: trouble != null);
    }

    private (string Note, bool Available) Way(QuickWorldEntry entry, bool signedIn)
    {
        if (entry.IsSave)
            return ((signedIn ? QuickWorldLocale.AsSaved : PublishedWorldWords.SignedOut).Resolve(), signedIn);
        if ((Rich ? BestFor(entry) : entry.Busiest) is { } busiest)
            return (QuickWorldLocale.InsideWith(QuickWorldWords.HostOf(busiest), busiest.People, busiest.Capacity).Resolve(), true);
        if (entry.Here is { } here)
            return QuickWorldJoin.InFront(here) ? (QuickWorldLocale.HereAlready.Resolve(), false) : (QuickWorldLocale.OpenBehind.Resolve(), true);
        if (entry.FullOne != null)
            return (QuickWorldLocale.FullWait.Resolve(), true);
        if (entry.Sessions.Count > 0)
            return (QuickWorldWords.Block(WorldDirectory.CanJoin(entry.Sessions[0])), false);
        if (!entry.Published)
            return (QuickWorldLocale.Closed.Resolve(), false);
        if (WorldDirectory.RefusalOf(entry.WorldId!) is { } code)
            return (PublishedWorldWords.Problem(code, null), false);
        return ((signedIn ? QuickWorldLocale.NobodyYet : QuickWorldLocale.NobodySignIn).Resolve(), signedIn);
    }

    // leaves out the session Go there already picks
    private void ShowPlaces(QuickWorldEntry entry)
    {
        var taken = entry.Busiest ?? entry.Here ?? entry.FullOne;
        int shown = 0;
        foreach (var session in entry.Sessions)
        {
            if (ReferenceEquals(session, taken))
                continue;
            if (shown == _placeLines.Count)
                _placeLines.Add(BuildPlace(Dash!));
            FillPlace(_placeLines[shown++], session);
        }
        for (int i = shown; i < _placeLines.Count; i++)
        {
            _placeLines[i].Session = null;
            Show(_placeLines[i].Slot, false);
        }
        Show(_places!, shown > 0 && !_moreOpen);
    }

    private void FillPlace(PlaceLine line, LiveSession session)
    {
        line.Session = session;
        Show(line.Slot, true);
        ListingStyle.SetText(line.Host, QuickWorldWords.HostOf(session));
        ListingStyle.SetText(line.People, QuickWorldLocale.PeopleOf(session.People, session.Capacity).Resolve());
        var block = WorldDirectory.CanJoin(session);
        line.Go.Set(block switch
        {
            JoinBlock.Full => QuickWorldLocale.Wait,
            JoinBlock.AlreadyHere => QuickWorldLocale.Here,
            _ => QuickWorldLocale.Go,
        });
        bool open = block is JoinBlock.None or JoinBlock.Full || (block == JoinBlock.AlreadyHere && !QuickWorldJoin.InFront(session));
        line.Go.SetAvailable(open && !Going, QuickWorldWords.Block(block));
        int face = 0;
        foreach (var friend in session.Friends)
        {
            if (face >= PlaceFaces)
                break;
            ListingStyle.SetActive(line.Faces[face].Slot, true);
            line.Faces[face].Face.Bind(friend);
            face++;
        }
        for (; face < PlaceFaces; face++)
        {
            if (!line.Faces[face].Slot.ActiveSelf.Value)
                continue;
            line.Faces[face].Face.Clear();
            ListingStyle.SetActive(line.Faces[face].Slot, false);
        }
    }

    private PlaceLine BuildPlace(Dashboard dash)
    {
        int index = _placeLines.Count;
        float top = 10f + PlaceHead + index * PlaceRow;
        var line = new PlaceLine
        {
            Slot = SettingsUI.Child(_places!, "Place" + index, new float2(0f, 1f), new float2(1f, 1f), new float2(CardPad, -(top + PlaceRow)), new float2(-CardPad, -top)),
        };
        line.Host = SettingsUI.Label(line.Slot, "Host", Semibold(dash), DashTheme.FontSmall, DashTheme.Text, TextHorizontalAlignment.Left,
            new float2(0f, 0.5f), new float2(1f, 0.5f), new float2(0f, 1f), new float2(-150f, 18f)).Shrinks();
        line.Host.HitTarget.Value = false;
        line.People = SettingsUI.Label(line.Slot, "People", Regular(dash), 12f, DashTheme.TextMuted, TextHorizontalAlignment.Left,
            new float2(0f, 0.5f), new float2(1f, 0.5f), new float2(0f, -16f), new float2(-150f, 0f)).Shrinks();
        line.People.HitTarget.Value = false;
        for (int i = 0; i < PlaceFaces; i++)
        {
            float right = 88f + i * 17f;
            var slot = SettingsUI.Child(line.Slot, "Face" + i, new float2(1f, 0.5f), new float2(1f, 0.5f), new float2(-(right + 22f), -11f), new float2(-right, 11f));
            line.Faces.Add((slot, new QuickFace(dash, slot, 22f, dot: false, behind: BigPaint.Card)));
            slot.ActiveSelf.Value = false;
        }
        var go = SettingsUI.Child(line.Slot, "Go", new float2(1f, 0.5f), new float2(1f, 0.5f), new float2(-78f, -15f), new float2(0f, 15f));
        line.Go = new BigAction(dash, go, string.Empty, QuickWorldLocale.Go, ActionColour.Of(ActionColour.Join), BigAction.Look.Main, () =>
        {
            if (line.Session is { } session)
                Join(session);
        }, centred: true);
        line.Slot.ActiveSelf.Value = false;
        return line;
    }

    // with a session running this offers starting your own as well, without one it only says who Go there lets in
    private void ShowOwn(QuickWorldEntry entry, bool signedIn)
    {
        bool can = signedIn && (entry.IsSave || (entry.Published && WorldDirectory.RefusalOf(entry.WorldId!) == null));
        bool other = entry.Sessions.Count > 0;
        Show(_own!, can && !_moreOpen);
        Show(_ownHead!.Slot, other);
        Show(_start!.Slot, other);
        _start.SetAvailable(!Going);
    }

    private void ShowActions(QuickWorldEntry entry, bool signedIn)
    {
        bool saved = entry.Published && WorldDirectory.IsSaved(entry.WorldId!);
        Show(_save!.Slot, entry.Published);
        _save.Set(saved ? QuickWorldLocale.Saved : QuickWorldLocale.Save, saved ? "check" : "save");
        _save.SetAvailable(signedIn && _saving is not { IsCompleted: false },
            (!signedIn ? QuickWorldLocale.SaveSignedOut : saved ? QuickWorldLocale.SavedTip : QuickWorldLocale.SaveTip).Resolve());
        Show(_pin!.Slot, Pinnable(entry));
        _pin.Set(QuickPins.Has(QuickPins.Kind.World, entry.Key) ? QuickWorldLocale.PinOff : QuickWorldLocale.PinOn);
        Show(_more!.Slot, entry.Published || UrlOf(entry) != null);
        Show(_actions!, Pinnable(entry));
    }
}
