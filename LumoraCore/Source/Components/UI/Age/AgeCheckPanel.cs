// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Globalization;
using System.Net;
using System.Threading.Tasks;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Components.Utility;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// the age check, over the dash. Start asks our api for a check page, a screen opens it in the browser and shows the
// QR beside it for a phone, a headset shows the QR big because the camera is on the phone. while open it asks the api
// every 3 s how the check went, the result itself only ever comes from the server - xlinka
[ComponentCategory("Hidden")]
[UserspaceOnly]
public sealed class AgeCheckPanel : Component
{
    public enum Stage { Loading, Idle, Starting, Waiting, Passed, Failed, Revoked, Refused }

    // canvas units
    private const float ScreenWidth = 660f;
    private const float ScreenHeight = 350f;
    private const float ScreenQr = 196f;
    private const float HeadsetWidth = 720f;
    private const float HeadsetHeight = 460f;
    private const float HeadsetQr = 300f;
    private const float Pad = 24f;
    private const float QrGap = 22f;
    private const float CaptionHeight = 20f;
    private const float ButtonHeight = 40f;
    private const float ButtonGap = 10f;
    private const float CloseWidth = 120f;
    private const float PrimaryWidth = 190f;
    private const float SecondaryWidth = 190f;
    private const float PollSeconds = 3f;
    private const long ScrimOrder = 9500L;
    private const long CardOrder = 9501L;

    private static AgeCheckPanel? _current;

    private Slot? _scrim;
    private RectTransform? _cardRect;
    private Text? _title;
    private Text? _body;
    private Text? _hint;
    private Text? _state;
    private Slot? _qrCard;
    private Text? _qrCaption;
    private QrTextureProvider? _qr;
    private SettingsChip? _close;
    private SettingsChip? _primary;
    private SettingsChip? _secondary;
    private bool _built;
    private bool _headset;
    private float _clock = PollSeconds;
    private bool _asking;
    private int _serial;
    private string? _url;
    private string? _shortUrl;
    private string _shownCode = string.Empty;
    private LocaleText _line;
    private color _lineInk = DashTheme.TextDim;
    private bool _passedOnce;
    private bool _opened;

    public static AgeCheckPanel? Current => _current is { IsDestroyed: false } panel ? panel : null;

    public static bool Offered => AccountEmail.AgeCheckAvailable && !AccountEmail.AgeFlag;

    public Stage Showing { get; private set; } = Stage.Loading;
    public bool CanRetry { get; private set; }
    public bool Locked { get; private set; }
    public string StateText => _state?.Content.Value ?? string.Empty;
    public string ShownCode => _shownCode;
    public string? CheckUrl => _url;
    public bool Headset => _headset;
    public string PrimaryText => _primary?.Text.Content.Value ?? string.Empty;
    public bool PrimaryShown => _primary?.Slot.ActiveSelf.Value == true;
    public string SecondaryText => _secondary?.Text.Content.Value ?? string.Empty;
    public bool SecondaryShown => _secondary?.Slot.ActiveSelf.Value == true;
    public int OpenedHere { get; private set; }

    // userspace thread only, opens the dash first if its shut
    public static AgeCheckPanel? Open(Slot? context = null)
    {
        var dash = UserspaceDashboard.LocalInstance;
        // opening can put the menu on another panel, so first that and then where it draws
        if (dash != null && !dash.IsDestroyed && !dash.IsOpen.Value)
            dash.Open();
        var host = dash?.Dashboard is { IsDestroyed: false } board ? board.FaceSlot
            : context?.GetComponentInParents<Canvas>()?.Slot;
        if (host == null || host.IsDestroyed)
            return null;
        // the account popover the button sits in would cover half the panel
        dash?.Dashboard?.TopBar?.SetPopover(false);
        return OpenOn(host);
    }

    public static AgeCheckPanel? OpenOn(Slot host)
    {
        var panel = Current;
        if (panel != null && ReferenceEquals(panel.Slot.Parent, host))
        {
            panel.AskNow();
            return panel;
        }
        panel?.Close();
        var card = host.AddSlot("Age Check");
        card.Persistent.Value = false;
        card.OrderOffset.Value = CardOrder;
        panel = card.AttachComponent<AgeCheckPanel>();
        _current = panel;
        panel.Build(host);
        return panel;
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (!_built)
            return;
        if (Engine.Current?.CDNClient is not { IsAuthenticated: true })
        {
            Close();
            return;
        }
        bool headset = Engine.Current?.InputInterface?.IsVRActive == true;
        if (headset != _headset)
        {
            _headset = headset;
            Layout();
            Refresh();
        }
        _clock += delta;
        if (_clock >= PollSeconds && !_asking && Showing != Stage.Starting)
        {
            _clock = 0f;
            Ask();
        }
    }

    public override void OnDestroy()
    {
        if (_scrim is { IsDestroyed: false })
            _scrim.Destroy();
        if (ReferenceEquals(_current, this))
            _current = null;
        base.OnDestroy();
    }

    public void Close()
    {
        _serial++;
        if (!Slot.IsDestroyed)
            Slot.Destroy();
    }

    public void StartCheck()
    {
        var client = Engine.Current?.CDNClient;
        if (client == null || Showing == Stage.Starting)
            return;
        int serial = ++_serial;
        Show(Stage.Starting, LocaleText.Plain(string.Empty), DashTheme.TextDim);
        string locale = LocaleManager.CurrentLocale;
        var world = World;
        _ = Task.Run(async () =>
        {
            var started = await client.StartAgeCheck(locale).ConfigureAwait(false);
            world?.RunSynchronously(() =>
            {
                if (IsDestroyed || serial != _serial)
                    return;
                Started(started);
            });
        });
    }

    // our own check page, the exact link start just handed back, on our api's host over https, opens straight in the
    // browser. the press that got here was the yes, asking again is just noise. any other link still asks first - xlinka
    public void OpenInBrowser()
    {
        if (string.IsNullOrEmpty(_url) || !Uri.TryCreate(_url, UriKind.Absolute, out var url))
            return;
        if (!OurPage(url))
        {
            WebLink.AskToOpen(url, AgeCheckLocale.OpenReason.Resolve());
            return;
        }
        WebLink.Launch(url);
        OpenedHere++;
        _opened = true;
        if (Showing == Stage.Waiting)
            Show(Stage.Waiting, Waiting(), DashTheme.TextDim);
    }

    private static bool OurPage(Uri url)
        => url.Scheme == Uri.UriSchemeHttps && url.AbsolutePath is "/age/verify" or "/age/go"
            && Uri.TryCreate(ServiceConfig.Current.ApiBase, UriKind.Absolute, out var api)
            && string.Equals(url.Host, api.Host, StringComparison.OrdinalIgnoreCase);

    private void Started(ApiResponse<AgeCheckStart> started)
    {
        _clock = 0f;
        if (started.Success && started.Data is { } check && check.Url.Length > 0)
        {
            _opened = false;
            _url = check.Url;
            _shortUrl = check.ShortUrl.Length > 0 ? check.ShortUrl : check.Url;
            ShowCode(_shortUrl);
            Show(Stage.Waiting, Waiting(), DashTheme.TextDim);
            // a screen goes straight to the browser, so does a standalone headset or a phone, they have no PC beside them.
            // a PC headset shows the code first and opens here only on its own press
            if (!_headset || OperatingSystem.IsAndroid())
                OpenInBrowser();
            return;
        }

        string when = started.RetryAfterSeconds > 0 ? When(DateTime.UtcNow.AddSeconds(started.RetryAfterSeconds)) : string.Empty;
        switch (started.Error)
        {
            case AgeCheckCodes.AlreadyVerified:
                Pass();
                return;
            case AgeCheckCodes.EmailNotVerified:
                Refuse(AgeCheckLocale.RefusedEmail, retry: true);
                return;
            case AgeCheckCodes.TooManyStarts:
                Refuse(AgeCheckLocale.RefusedLimit(when), retry: false);
                return;
            case AgeCheckCodes.Locked:
                Locked = true;
                Refuse(Join(AgeCheckLocale.FailedFraud, when.Length > 0 ? AgeCheckLocale.RetryAt(when) : AgeCheckLocale.RetryStaff), retry: false);
                return;
            case AgeCheckCodes.NoPlace:
                Refuse(AgeCheckLocale.RefusedPlace, retry: true);
                return;
            case AgeCheckCodes.Unavailable:
                Refuse(AgeCheckLocale.RefusedOff, retry: false);
                return;
            default:
                Logging.Logger.Warn($"Age check: start refused ({(int)started.Status} {started.Error ?? started.Message})");
                Refuse(AgeCheckLocale.RefusedService, retry: true);
                return;
        }
    }

    private void AskNow() => _clock = PollSeconds;

    private void Ask()
    {
        var client = Engine.Current?.CDNClient;
        if (client == null)
            return;
        _asking = true;
        int serial = _serial;
        var world = World;
        _ = Task.Run(async () =>
        {
            var status = await client.GetAgeCheckStatus().ConfigureAwait(false);
            world?.RunSynchronously(() =>
            {
                _asking = false;
                if (IsDestroyed || serial != _serial || Showing == Stage.Starting)
                    return;
                if (status.Success && status.Data != null)
                    Apply(status.Data);
                else if (Showing == Stage.Loading)
                    Show(Stage.Idle, AgeCheckLocale.Ready, DashTheme.TextDim);
            });
        });
    }

    private void Apply(AgeCheckStatus status)
    {
        Locked = status.Locked;
        // the account's flag decides, a passed check staff has since cleared is just history and the account starts over
        if (status.Verified)
        {
            Pass();
            return;
        }
        // a refusal stays up until the next press, polling would wipe it with the old check's state
        if (Showing == Stage.Refused)
            return;
        switch (status.State)
        {
            case AgeCheckCodes.Pending:
                if (_url == null)
                    Show(Stage.Idle, AgeCheckLocale.Ready, DashTheme.TextDim);
                else
                    Show(Stage.Waiting, Waiting(), DashTheme.TextDim);
                return;
            case AgeCheckCodes.Failed:
                Settled(Stage.Failed, Reason(status.Reason), status);
                return;
            case AgeCheckCodes.Revoked:
                Settled(Stage.Revoked, AgeCheckLocale.Revoked, status);
                return;
            default:
                ForgetCode();
                Show(Stage.Idle, AgeCheckLocale.Ready, DashTheme.TextDim);
                return;
        }
    }

    private void Settled(Stage stage, LocaleText what, AgeCheckStatus status)
    {
        ForgetCode();
        LocaleText retry;
        if (status.RetryAt is DateTime at && at > DateTime.UtcNow)
            retry = AgeCheckLocale.RetryAt(When(at));
        else if (status.Locked)
            retry = AgeCheckLocale.RetryStaff;
        else
            retry = AgeCheckLocale.RetryNow;
        CanRetry = !status.Locked && !(status.RetryAt is DateTime later && later > DateTime.UtcNow);
        Show(stage, Join(what, retry), DashTheme.Warning);
    }

    private void Pass()
    {
        ForgetCode();
        Show(Stage.Passed, AgeCheckLocale.Passed, DashTheme.Positive);
        if (_passedOnce)
            return;
        _passedOnce = true;
        // read the account again so mature worlds open now, not at the next sign in
        _ = AccountEmail.RecheckAsync(force: true);
    }

    private void Refuse(LocaleText line, bool retry)
    {
        CanRetry = retry;
        Show(Stage.Refused, line, DashTheme.Warning);
    }

    private static LocaleText Reason(string? code) => code switch
    {
        AgeCheckCodes.CriteriaNotMet => AgeCheckLocale.FailedCriteria,
        AgeCheckCodes.TooManyAttempts => AgeCheckLocale.FailedAttempts,
        AgeCheckCodes.Fraud => AgeCheckLocale.FailedFraud,
        _ => AgeCheckLocale.FailedOther,
    };

    private LocaleText Waiting() => _opened ? AgeCheckLocale.Opened : _headset ? AgeCheckLocale.WaitingHeadset : AgeCheckLocale.WaitingScreen;

    private static LocaleText Join(LocaleText first, LocaleText second) => LocaleText.Plain(first.Resolve() + " " + second.Resolve());

    private static string When(DateTime utc)
    {
        var local = utc.ToLocalTime();
        var culture = CultureInfo.CurrentCulture;
        return local.Date == DateTime.Now.Date
            ? local.ToString("t", culture)
            : local.ToString("d MMM", culture) + " " + local.ToString("t", culture);
    }

    private void Show(Stage stage, LocaleText line, in color ink)
    {
        Showing = stage;
        _line = line;
        _lineInk = ink;
        if (stage is not (Stage.Failed or Stage.Revoked or Stage.Refused))
            CanRetry = stage is Stage.Idle;
        Refresh();
    }

    private void ShowCode(string text)
    {
        _shownCode = text;
        var qr = _qr;
        // a frame later so the image is already listening for the texture
        World?.RunInUpdates(1, () =>
        {
            if (qr is { IsDestroyed: false } && _shownCode == text)
                qr.Show(text);
        });
    }

    private void ForgetCode()
    {
        _opened = false;
        _url = null;
        _shortUrl = null;
        _shownCode = string.Empty;
    }

    private void Build(Slot host)
    {
        _headset = Engine.Current?.InputInterface?.IsVRActive == true;

        _scrim = host.AddSlot("Age Check Scrim");
        _scrim.Persistent.Value = false;
        _scrim.OrderOffset.Value = ScrimOrder;
        var back = _scrim.AttachComponent<RectTransform>();
        back.AnchorMin.Value = float2.Zero;
        back.AnchorMax.Value = float2.One;
        back.OffsetMin.Value = float2.Zero;
        back.OffsetMax.Value = float2.Zero;
        _scrim.AttachComponent<DrawBatchRoot>().OverlayLevel = 1;
        // nothing drawn, same as the dash's other dialogs. it only catches presses, block first so the close below wins.
        // a press beside the card closes it, nothing typed here gets lost and the check carries on regardless
        _scrim.AttachComponent<PointerBlocker>();
        _scrim.AttachComponent<Button>().Clicked += (_, _) => Close();

        _cardRect = Slot.AttachComponent<RectTransform>();
        _cardRect.AnchorMin.Value = new float2(0.5f, 0.5f);
        _cardRect.AnchorMax.Value = new float2(0.5f, 0.5f);
        Slot.AttachComponent<DrawBatchRoot>().OverlayLevel = 2;
        var card = SettingsUI.Panel(Slot, DashTheme.Panel, DashTheme.OutlineStrong, DashTheme.RadiusPanel);
        // solid like the dash's popovers, through glass the screen behind reads as ghosts in the text
        if (UserspaceDashboard.LocalInstance?.Dashboard is { IsDestroyed: false } board && ReferenceEquals(board.World, World) && board.BackingMaterial != null)
            card.Material.Target = board.BackingMaterial;
        Slot.AttachComponent<Button>();

        var top = new float2(0f, 1f);
        _title = SettingsUI.Label(Slot, "Title", Font(2), 22f, DashTheme.Text, TextHorizontalAlignment.Left, top, float2.One, float2.Zero, float2.Zero, shrinkToFit: true);
        _body = Wrapped("Body", Font(0), DashTheme.FontBody + 1f, DashTheme.TextDim);
        _hint = Wrapped("Hint", Font(0), DashTheme.FontSmall, DashTheme.TextMuted);
        _state = Wrapped("State", Font(1), DashTheme.FontBody + 1f, DashTheme.TextDim);

        _qrCard = SettingsUI.Child(Slot, "Qr", top, top, float2.Zero, float2.Zero);
        // phone cameras want black on white whatever the theme is
        SettingsUI.Panel(_qrCard, color.White, color.Transparent, 10f);
        var code = SettingsUI.Child(_qrCard, "Code", float2.Zero, float2.One, new float2(8f, 8f), new float2(-8f, -8f));
        _qr = code.AttachComponent<QrTextureProvider>();
        var image = code.AttachComponent<Image>();
        image.Texture.Target = _qr;
        image.Tint.Value = color.White;
        _qrCaption = SettingsUI.Label(Slot, "QrCaption", Font(1), DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Center,
            top, top, float2.Zero, float2.Zero, shrinkToFit: true);

        var corner = float2.Zero;
        _close = Chip("Close", corner, Close);
        _close.SetPaint(DashTheme.Surface, DashTheme.SurfaceHover, DashTheme.Outline, DashTheme.Text);
        var right = new float2(1f, 0f);
        _primary = Chip("Primary", right, PressPrimary);
        _primary.SetPaint(DashTheme.Accent, DashTheme.AccentHover, DashTheme.Accent, DashTheme.OnAccent);
        _secondary = Chip("Secondary", right, OpenInBrowser);
        _secondary.SetPaint(DashTheme.Surface, DashTheme.SurfaceHover, DashTheme.Outline, DashTheme.Text);

        _built = true;
        Layout();
        Show(Stage.Loading, LocaleText.Plain(string.Empty), DashTheme.TextDim);
    }

    private Text Wrapped(string name, IAssetProvider<FontSet>? font, float size, in color ink)
    {
        var text = SettingsUI.Label(Slot, name, font, size, ink, TextHorizontalAlignment.Left, new float2(0f, 1f), float2.One, float2.Zero, float2.Zero);
        text.WordWrap.Value = true;
        text.Ellipsis.Value = false;
        text.VerticalAlignment.Value = TextVerticalAlignment.Top;
        return text;
    }

    private SettingsChip Chip(string name, in float2 anchor, Action press)
    {
        var host = SettingsUI.Child(Slot, name, anchor, anchor, float2.Zero, float2.Zero);
        var chip = SettingsChip.Build(host, Font(1), DashTheme.FontBody, DashTheme.RadiusControl);
        chip.Button.Clicked += (_, _) => press();
        return chip;
    }

    private void PressPrimary()
    {
        switch (Showing)
        {
            case Stage.Passed:
                Close();
                return;
            case Stage.Waiting:
                OpenInBrowser();
                return;
            default:
                if (CanRetry)
                    StartCheck();
                return;
        }
    }

    // 0 regular, 1 semibold, 2 bold, from the dash this sits on. a Text with no face draws nothing
    private IAssetProvider<FontSet>? Font(int weight)
    {
        var dash = UserspaceDashboard.LocalInstance?.Dashboard;
        if (dash == null || dash.IsDestroyed || !ReferenceEquals(dash.World, World))
            return null;
        return weight switch
        {
            2 => dash.FontBold.Target ?? dash.FontSemibold.Target ?? dash.Font.Target,
            1 => dash.FontSemibold.Target ?? dash.Font.Target,
            _ => dash.Font.Target,
        };
    }

    private void Layout()
    {
        if (!_built || _cardRect == null)
            return;
        float width = _headset ? HeadsetWidth : ScreenWidth;
        float height = _headset ? HeadsetHeight : ScreenHeight;
        float qr = _headset ? HeadsetQr : ScreenQr;
        SettingsUI.SetOffsets(_cardRect, new float2(-width * 0.5f, -height * 0.5f), new float2(width * 0.5f, height * 0.5f));

        bool code = _shownCode.Length > 0;
        float textRight = Pad + (code ? qr + QrGap : 0f);
        Place(_title!.Slot, Pad, textRight, Pad, 32f);
        Place(_body!.Slot, Pad, textRight, Pad + 40f, 66f);
        Place(_hint!.Slot, Pad, textRight, Pad + 110f, 40f);
        float stateTop = Pad + 156f;
        float stateBottom = Pad + ButtonHeight + 12f;
        Place(_state!.Slot, Pad, textRight, stateTop, height - stateTop - stateBottom);

        var card = SettingsUI.Rect(_qrCard!);
        SettingsUI.SetAnchors(card, new float2(1f, 1f), new float2(1f, 1f));
        SettingsUI.SetOffsets(card, new float2(-(Pad + qr), -(Pad + qr)), new float2(-Pad, -Pad));
        var caption = SettingsUI.Rect(_qrCaption!.Slot);
        SettingsUI.SetAnchors(caption, new float2(1f, 1f), new float2(1f, 1f));
        SettingsUI.SetOffsets(caption, new float2(-(Pad + qr), -(Pad + qr + 8f + CaptionHeight)), new float2(-Pad, -(Pad + qr + 8f)));

        SettingsUI.SetOffsets(SettingsUI.Rect(_close!.Slot), new float2(Pad, Pad), new float2(Pad + CloseWidth, Pad + ButtonHeight));
        SettingsUI.SetOffsets(SettingsUI.Rect(_primary!.Slot), new float2(-(Pad + PrimaryWidth), Pad), new float2(-Pad, Pad + ButtonHeight));
        float secondaryRight = _primary.Slot.ActiveSelf.Value ? Pad + PrimaryWidth + ButtonGap : Pad;
        SettingsUI.SetOffsets(SettingsUI.Rect(_secondary!.Slot), new float2(-(secondaryRight + SecondaryWidth), Pad), new float2(-secondaryRight, Pad + ButtonHeight));
    }

    private static void Place(Slot slot, float left, float right, float top, float height)
    {
        var rect = SettingsUI.Rect(slot);
        SettingsUI.SetAnchors(rect, new float2(0f, 1f), new float2(1f, 1f));
        SettingsUI.SetOffsets(rect, new float2(left, -(top + height)), new float2(-right, -top));
    }

    private void Refresh()
    {
        if (!_built)
            return;
        bool code = Showing == Stage.Waiting && _shownCode.Length > 0;
        if (!code && _shownCode.Length > 0 && Showing != Stage.Waiting)
            _shownCode = string.Empty;

        SetText(_title, AgeCheckLocale.Title.Resolve(), DashTheme.Text);
        SetText(_body, AgeCheckLocale.Body.Resolve(), DashTheme.TextDim);
        SetText(_hint, (_headset ? AgeCheckLocale.HintHeadset : AgeCheckLocale.HintScreen).Resolve(), DashTheme.TextMuted);
        SetText(_state, _line.Resolve(), _lineInk);
        SetText(_qrCaption, AgeCheckLocale.Scan.Resolve(), DashTheme.TextDim);
        ListingStyle.SetActive(_qrCard!, code);
        ListingStyle.SetActive(_qrCaption!.Slot, code);

        ListingStyle.SetText(_close!.Text, AgeCheckLocale.Close.Resolve());

        LocaleText? primary = Showing switch
        {
            Stage.Passed => AgeCheckLocale.Done,
            Stage.Waiting => _headset ? null : (LocaleText?)AgeCheckLocale.OpenBrowser,
            Stage.Starting => AgeCheckLocale.Starting,
            Stage.Idle => AgeCheckLocale.Start,
            Stage.Failed or Stage.Revoked or Stage.Refused => CanRetry ? AgeCheckLocale.TryAgain : AgeCheckLocale.Start,
            _ => AgeCheckLocale.Start,
        };
        ListingStyle.SetActive(_primary!.Slot, primary != null);
        if (primary is { } label)
            ListingStyle.SetText(_primary.Text, label.Resolve());
        _primary.SetInteractable(Showing switch
        {
            Stage.Passed or Stage.Waiting => true,
            Stage.Starting or Stage.Loading => false,
            _ => CanRetry,
        });

        bool secondary = Showing == Stage.Waiting && _headset && !string.IsNullOrEmpty(_url);
        ListingStyle.SetActive(_secondary!.Slot, secondary);
        ListingStyle.SetText(_secondary.Text, (OperatingSystem.IsAndroid() ? AgeCheckLocale.OpenBrowser : AgeCheckLocale.OpenHere).Resolve());
        Layout();
    }

    private static void SetText(Text? text, string value, in color ink)
    {
        if (text == null || text.IsDestroyed)
            return;
        ListingStyle.SetText(text, value);
        ListingStyle.SetTextColor(text, ink);
    }
}
