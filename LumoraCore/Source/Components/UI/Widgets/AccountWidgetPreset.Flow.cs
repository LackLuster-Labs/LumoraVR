// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Files;
using Lumora.Core.Input;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

public sealed partial class AccountWidgetPreset
{
    private const float CreateLinkWidth = 190f;
    private const float AccountRowHeight = 44f;
    private const float AccountRowTop = 138f;
    private const float FlowWidth = 520f;
    private const float FlowFieldBlock = 92f;
    private const float QrSize = 236f;
    private const int NameMin = 3;
    private const int NameMax = 32;
    private const int PasswordMin = 8;
    private const int PasswordMax = 100;
    private const float VerifyPollSeconds = 4f;
    private const float BadgeGrowSeconds = 0.45f;

    private static readonly Regex NamePattern = new(@"^[a-zA-Z0-9\s_-]+$", RegexOptions.Compiled);

    private enum FlowPage { None, Register, TwoFactorOffer, TwoFactorAgain, TwoFactorSetup, RecoveryCodes, VerifyEmail, Verified }

    private Pill? _createPill;
    private Slot? _accountRow;
    private Pill? _sendPill;
    private Pill? _checkPill;
    private Pill? _lockPill;
    private Pill? _agePill;
    private bool _profileVerified;
    private bool _twoFactorOn;
    private bool _profileKnown;
    private bool _cooldownTicking;
    private bool _checking;
    private bool _sending;
    public bool HasAccountRow { get; private set; }

    private Slot? _flowBackdrop;
    private Slot? _flowPanel;
    private RectTransform? _flowRect;
    private Slot? _flowContent;
    private FlowPage _page;
    private bool _flowOpen;
    private bool _flowBusy;
    private int _flowSerial;
    private Text? _flowStatus;
    private string _newName = string.Empty;
    private string _newEmail = string.Empty;
    private string _newPassword = string.Empty;
    private string _newConfirm = string.Empty;
    private string _totp = string.Empty;
    private string _currentPassword = string.Empty;
    private string _replaceCode = string.Empty;
    // recovery codes left on the account, -1 = unknown
    private int _codesLeft = -1;
    private const int CodesLowAt = 2;
    // signed in with a recovery code, so the server allows a new setup with no further code
    private bool _recoveredSignIn;
    private bool _replacing;
    private bool _startedWithNoCode;
    private readonly Dictionary<Focus, string> _flowErrors = new();
    private readonly Dictionary<Focus, (Field Field, Text Hint, LocaleText HintText)> _flowFields = new();
    private TwoFactorSetup? _setup;
    private Pill? _flowSend;
    private Text? _waitingDots;
    private Text? _codesHint;
    private int _dots;

    public bool FlowOpen => _flowOpen;

    // open flow windows across all card copies, so no other copy puts the notice over one
    private static int _flowsShowing;

    // CARD ROW

    private void BuildAccountRow(Slot parent)
    {
        _accountRow = Row(parent, "AccountRow", AccountRowTop, 32f, Pad, Pad);
        _sendPill = AttachPill(SettingsUI.Child(_accountRow, "Send", float2.Zero, new float2(0.36f, 1f), float2.Zero, new float2(-3f, 0f)),
            AccountEmailLocale.SendAgain.Resolve(), 13f, SendFromCard);
        _checkPill = AttachPill(SettingsUI.Child(_accountRow, "Check", new float2(0.36f, 0f), new float2(0.68f, 1f), new float2(3f, 0f), new float2(-3f, 0f)),
            AccountEmailLocale.Check.Resolve(), 13f, CheckFromCard);
        _lockPill = AttachPill(SettingsUI.Child(_accountRow, "TwoFactor", new float2(0.68f, 0f), float2.One, new float2(3f, 0f), float2.Zero),
            AccountFlowLocale.TwoFactorPill.Resolve(), 13f, () => OpenFlow(_twoFactorOn ? FlowPage.TwoFactorAgain : FlowPage.TwoFactorOffer));
        _agePill = AttachPill(SettingsUI.Child(_accountRow, "VerifyAge", new float2(0.36f, 0f), new float2(0.68f, 1f), new float2(3f, 0f), new float2(-3f, 0f)),
            AgeCheckLocale.Verify.Resolve(), 13f, () => AgeCheckPanel.Open(Slot));
        SetActive(_accountRow, false);
    }

    private void PlaceAccountRow()
    {
        if (_accountRow == null || _accountRow.IsDestroyed)
            return;
        float top = AccountRowTop + GiftShift + (HasGroupStorage ? GroupRowsHeight : 0f);
        SettingsUI.SetOffsets(SettingsUI.Rect(_accountRow), new float2(Pad, -(top + 32f)), new float2(-Pad, -top));
    }

    private bool EmailVerifiedNow => AccountEmail.Known ? AccountEmail.Verified : _profileVerified;

    private void OnEmailChanged() => OnUi(World, () =>
    {
        ApplyEmailState();
        if (_flowOpen && _page == FlowPage.VerifyEmail && AccountEmail.Known && AccountEmail.Verified)
            ShowPage(FlowPage.Verified);
        else if (_flowOpen)
            RefreshFlowSend();
    });

    private void ApplyEmailState()
    {
        bool signedIn = SignedIn;
        bool known = signedIn && (AccountEmail.Known || _profileKnown || ProfileName.Length > 0);
        bool verified = EmailVerifiedNow;
        if (_accountState != null && !_accountState.IsDestroyed)
        {
            // an 18+ account says so on the same line, the check button goes once it has
            ListingStyle.SetText(_accountState, !known ? AccountCardLocale.SignedIn.Resolve()
                : !verified ? AccountEmailLocale.NotVerified.Resolve()
                : AccountEmail.AgeFlag ? AccountEmailLocale.Verified.Resolve() + "  ·  " + AgeCheckLocale.Verified.Resolve()
                : AccountEmailLocale.Verified.Resolve());
            ListingStyle.SetTextColor(_accountState, known && !verified ? DashTheme.Warning : DashTheme.TextDim);
        }
        SetActive(_verified, known && verified);

        bool needsEmail = known && !verified;
        bool needsLock = known && ProfileName.Length > 0;
        SetActive(_sendPill?.Slot, needsEmail);
        SetActive(_checkPill?.Slot, needsEmail);
        SetActive(_lockPill?.Slot, needsLock);
        bool needsAge = known && verified && !AccountEmail.AgeFlag && AgeCheckPanel.Offered;
        SetActive(_agePill?.Slot, needsAge);
        if (_lockPill != null && !_lockPill.Slot.IsDestroyed)
        {
            // alone on the row it takes the left end, not the last third
            SettingsUI.SetAnchors(SettingsUI.Rect(_lockPill.Slot), needsEmail ? new float2(0.68f, 0f) : float2.Zero,
                needsEmail ? float2.One : new float2(0.36f, 1f));
            SettingsUI.SetOffsets(SettingsUI.Rect(_lockPill.Slot), needsEmail ? new float2(3f, 0f) : float2.Zero,
                needsEmail ? float2.Zero : new float2(-3f, 0f));
        }
        bool row = signedIn && (needsEmail || needsLock || needsAge);
        SetActive(_accountRow, row);
        if (HasAccountRow != row)
        {
            HasAccountRow = row;
            FitCard();
        }
        RefreshCardPills();
        Repaint();
    }

    private void RefreshCardPills()
    {
        _sendPill?.SetRamp(DashTheme.Accent, DashTheme.AccentHover, DashTheme.AccentPressed, WidgetScreen.OnFill(DashTheme.Accent));
        _checkPill?.SetRamp(DashTheme.Surface, DashTheme.SurfaceHover, DashTheme.SurfacePressed, DashTheme.Text);
        _lockPill?.SetRamp(DashTheme.Surface, DashTheme.SurfaceHover, DashTheme.SurfacePressed, DashTheme.Text);
        _agePill?.SetRamp(DashTheme.Surface, DashTheme.SurfaceHover, DashTheme.SurfacePressed, DashTheme.Text);
        int wait = AccountEmail.ResendWaitSeconds;
        if (_sendPill != null && !_sendPill.Text.IsDestroyed)
        {
            ListingStyle.SetText(_sendPill.Text, _sending ? AccountEmailLocale.Sending.Resolve()
                : wait > 0 ? AccountEmailLocale.SendAgainIn(wait).Resolve() : AccountEmailLocale.SendAgain.Resolve());
            ListingStyle.SetInteractable(_sendPill.Button, wait == 0 && !_sending);
            if (wait > 0 || _sending)
                _sendPill.SetRamp(DashTheme.Field, DashTheme.Field, DashTheme.Field, DashTheme.TextMuted);
        }
        if (_checkPill != null && !_checkPill.Text.IsDestroyed)
            ListingStyle.SetText(_checkPill.Text, _checking ? AccountEmailLocale.Checking.Resolve() : AccountEmailLocale.Check.Resolve());
        if (wait > 0)
            TickCooldown();
    }

    // resend cooldown counts down on the buttons once a second
    private void TickCooldown()
    {
        if (_cooldownTicking || World == null)
            return;
        _cooldownTicking = true;
        World.RunInSeconds(1f, () =>
        {
            _cooldownTicking = false;
            if (IsDestroyed)
                return;
            RefreshCardPills();
            RefreshFlowSend();
            Repaint();
        });
    }

    private async void SendFromCard()
    {
        if (_sending || AccountEmail.ResendWaitSeconds > 0)
            return;
        var world = World;
        _sending = true;
        RefreshCardPills();
        var outcome = await AccountEmail.ResendAsync();
        OnUi(world, () =>
        {
            _sending = false;
            SetStatus(AccountEmail.Describe(outcome).Resolve(), outcome == ResendOutcome.Sent ? DashTheme.Positive : DashTheme.Warning);
            ApplyEmailState();
        });
    }

    private async void CheckFromCard()
    {
        if (_checking)
            return;
        var world = World;
        _checking = true;
        RefreshCardPills();
        await AccountEmail.RecheckAsync(force: true);
        OnUi(world, () =>
        {
            _checking = false;
            bool verified = AccountEmail.Known && AccountEmail.Verified;
            SetStatus((verified ? AccountEmailLocale.NowVerified : AccountEmailLocale.StillNotVerified).Resolve(),
                verified ? DashTheme.Positive : DashTheme.Warning);
            ApplyEmailState();
        });
    }

    // NOTICE
    // a notice due during account creation is consumed, that page shows the same thing -xlinka
    private void PollEmailNotice()
    {
        if (!OnDashboard || !AccountEmail.TakeNotice())
            return;
        if (_flowsShowing > 0)
            return;
        var request = new ModalRequest
        {
            Title = AccountFlowLocale.NoticeTitle,
            Message = AccountFlowLocale.NoticeText(AccountEmail.SavesHeld, AccountEmail.JoinsHeld, AccountEmail.Address ?? string.Empty),
            Invoker = Slot,
            CancelIndex = 0,
            Completed = result =>
            {
                if (result.Index == 1)
                    OpenFlow(FlowPage.VerifyEmail, send: true);
            },
        };
        request.AddOption(AccountFlowLocale.Later);
        request.AddOption(AccountFlowLocale.NoticeSend, ModalOptionStyle.Accent);
        if (ModalHost.For(Slot)?.Open(request) != true)
            Logging.Logger.Log("Account: the verify-your-email notice had nowhere to show.");
    }

    // WINDOW

    private void BuildFlowShell()
    {
        var host = Dash?.FaceSlot;
        if (host == null)
            return;
        _flowBackdrop = host.AddSlot("AccountFlowBackdrop");
        var back = _flowBackdrop.AttachComponent<RectTransform>();
        back.AnchorMin.Value = float2.Zero;
        back.AnchorMax.Value = float2.One;
        back.OffsetMin.Value = float2.Zero;
        back.OffsetMax.Value = float2.Zero;
        _flowBackdrop.OrderOffset.Value = 9000L;
        _flowBackdrop.AttachComponent<DrawBatchRoot>().OverlayLevel = 1;
        // outside click does nothing, losing half a sign-up to a stray click is worse
        _flowBackdrop.AttachComponent<Button>();
        DashScrim.Attach(_flowBackdrop);
        _flowBackdrop.ActiveSelf.Value = false;

        _flowPanel = host.AddSlot("AccountFlow");
        _flowRect = _flowPanel.AttachComponent<RectTransform>();
        _flowRect.AnchorMin.Value = new float2(0.5f, 0.5f);
        _flowRect.AnchorMax.Value = new float2(0.5f, 0.5f);
        _flowPanel.OrderOffset.Value = 10000L;
        _flowPanel.AttachComponent<DrawBatchRoot>().OverlayLevel = 2;
        SettingsUI.Panel(_flowPanel, DashTheme.Panel, DashTheme.OutlineStrong, DashTheme.RadiusPanel);
        _flowPanel.AttachComponent<Button>();
        _flowPanel.ActiveSelf.Value = false;
    }

    private void DestroyFlow()
    {
        if (_flowBackdrop != null && !_flowBackdrop.IsDestroyed)
            _flowBackdrop.Destroy();
        if (_flowPanel != null && !_flowPanel.IsDestroyed)
            _flowPanel.Destroy();
        if (_flowOpen)
            _flowsShowing = System.Math.Max(0, _flowsShowing - 1);
        _flowOpen = false;
    }

    private void OpenFlow(FlowPage page, bool send = false)
    {
        if (_flowPanel == null || _flowPanel.IsDestroyed)
            return;
        if (page != FlowPage.Register && !SignedIn)
            return;
        CloseSignInDialog();
        // keys reach the window through the Home screen, and only the front screen gets keys
        HomeHost?.MakeRoomForAccount();
        if (!_flowOpen)
            _flowsShowing++;
        _flowOpen = true;
        SetActive(_flowBackdrop, true);
        SetActive(_flowPanel, true);
        ShowPage(page);
        if (send)
            SendFromFlow();
    }

    public void CloseFlow()
    {
        if (!_flowOpen)
            return;
        _flowOpen = false;
        _flowsShowing = System.Math.Max(0, _flowsShowing - 1);
        _flowSerial++;
        _page = FlowPage.None;
        ForgetTyped();
        _setup = null;
        _focus = Focus.None;
        _selectedAll = Focus.None;
        SetActive(_flowBackdrop, false);
        SetActive(_flowPanel, false);
        _flowContent?.Destroy();
        _flowContent = null;
        Repaint();
    }

    private void ForgetTyped()
    {
        _newPassword = string.Empty;
        _newConfirm = string.Empty;
        _totp = string.Empty;
        _currentPassword = string.Empty;
        _replaceCode = string.Empty;
        _flowErrors.Clear();
    }

    private void ShowPage(FlowPage page)
    {
        if (_flowPanel == null || _flowPanel.IsDestroyed || _flowRect == null)
            return;
        _flowSerial++;
        _page = page;
        _flowBusy = false;
        _flowFields.Clear();
        // asked for on these two pages and gone the moment they are left
        if (page is not (FlowPage.TwoFactorOffer or FlowPage.TwoFactorAgain))
        {
            _currentPassword = string.Empty;
            _replaceCode = string.Empty;
        }
        _flowStatus = null;
        _flowSend = null;
        _waitingDots = null;
        _codesHint = null;
        _flowContent?.Destroy();
        _flowContent = SettingsUI.Fill(_flowPanel, "Page");
        float height = page switch
        {
            FlowPage.Register => BuildRegisterPage(_flowContent),
            FlowPage.TwoFactorOffer => BuildOfferPage(_flowContent),
            FlowPage.TwoFactorAgain => BuildAgainPage(_flowContent),
            FlowPage.TwoFactorSetup => BuildSetupPage(_flowContent),
            FlowPage.RecoveryCodes => BuildCodesPage(_flowContent),
            FlowPage.VerifyEmail => BuildVerifyPage(_flowContent),
            FlowPage.Verified => BuildVerifiedPage(_flowContent),
            _ => 200f,
        };
        SettingsUI.SetOffsets(_flowRect, new float2(-FlowWidth * 0.5f, -height * 0.5f), new float2(FlowWidth * 0.5f, height * 0.5f));
        _focus = page switch
        {
            FlowPage.Register => Focus.NewName,
            FlowPage.TwoFactorOffer or FlowPage.TwoFactorAgain => _currentPassword.Length == 0 ? Focus.CurrentPassword : Focus.None,
            FlowPage.TwoFactorSetup => Focus.Totp,
            _ => Focus.None,
        };
        _selectedAll = Focus.None;
        UpdateFlowFields();
        Repaint();
    }

    // page after the account exists, 2fa while its off, then email while unverified, then done
    private void ShowAfter(FlowPage done)
    {
        if (done is FlowPage.Register && !_twoFactorOn)
        {
            ShowPage(FlowPage.TwoFactorOffer);
            return;
        }
        if (!EmailVerifiedNow)
        {
            ShowPage(FlowPage.VerifyEmail);
            return;
        }
        CloseFlow();
    }

    // PAGE PARTS

    private Text FlowTitle(Slot page, string text, float top, float left = 0f, float size = 22f)
        => Label(page, "Title", text, size, DashTheme.Text, TextHorizontalAlignment.Left, new float2(0f, 1f), new float2(1f, 1f),
            new float2(DialogPad + left, -(top + 32f)), new float2(-DialogPad, -top), BoldFont);

    private Text FlowText(Slot page, string name, string text, float top, float height, float size, in color tint,
        float left = 0f, float right = 0f, TextHorizontalAlignment align = TextHorizontalAlignment.Left)
    {
        var label = Label(page, name, text, size, tint, align, new float2(0f, 1f), new float2(1f, 1f),
            new float2(DialogPad + left, -(top + height)), new float2(-(DialogPad + right), -top));
        label.WordWrap.Value = true;
        label.Ellipsis.Value = false;
        label.VerticalAlignment.Value = TextVerticalAlignment.Top;
        return label;
    }

    private Text FlowStatusAt(Slot page, float top, float height = 40f)
    {
        _flowStatus = FlowText(page, "Status", string.Empty, top, height, DashTheme.FontSmall, DashTheme.TextDim);
        return _flowStatus;
    }

    private void SetFlowStatus(LocaleText text, in color tint)
    {
        if (_flowStatus == null || _flowStatus.IsDestroyed)
            return;
        ListingStyle.SetText(_flowStatus, text.Resolve());
        ListingStyle.SetTextColor(_flowStatus, tint);
        Repaint();
    }

    private Pill FlowButton(Slot page, string name, string label, float left, float top, float width, bool accent, Action onClick)
    {
        var slot = SettingsUI.Child(page, name, new float2(0f, 1f), new float2(0f, 1f),
            new float2(DialogPad + left, -(top + ActionHeight)), new float2(DialogPad + left + width, -top));
        var pill = AttachPill(slot, label, DashTheme.FontBody, onClick);
        if (accent)
            pill.SetRamp(DashTheme.Accent, DashTheme.AccentHover, DashTheme.AccentPressed, WidgetScreen.OnFill(DashTheme.Accent));
        else
            pill.SetRamp(DashTheme.Surface, DashTheme.SurfaceHover, DashTheme.SurfacePressed, DashTheme.Text);
        return pill;
    }

    private void FlowField(Slot page, Focus focus, LocaleText label, LocaleText hint, float top, float left = 0f, float right = 0f)
    {
        var slot = SettingsUI.Child(page, focus.ToString(), new float2(0f, 1f), new float2(1f, 1f),
            new float2(DialogPad + left, -(top + FieldHeight)), new float2(-(DialogPad + right), -top));
        CardLabel(slot, "Label", label.Resolve(), 0f, 0f, 0f, 18f, 13f, DashTheme.TextDim);
        var entry = Row(slot, "Entry", 22f, 44f, 0f, 0f);
        var field = new Field
        {
            Slot = slot,
            Panel = SettingsUI.Panel(entry, DashTheme.Field, DashTheme.Outline, DashTheme.RadiusControl),
            Button = entry.AttachComponent<Button>(),
        };
        entry.AttachComponent<Mask>().ShowShape.Value = true;
        field.Text = Label(entry, "Text", string.Empty, focus == Focus.Totp ? 24f : 16f, DashTheme.TextMuted,
            TextHorizontalAlignment.Left, float2.Zero, new float2(1f, 1f), new float2(12f, 0f), new float2(-12f, 0f),
            focus == Focus.Totp ? MonoFont : null);
        field.Text.WordWrap.Value = false;
        field.Text.KeepCaretVisible.Value = true;
        field.Text.SelectionColor.Value = DashTheme.Accent.WithAlpha(0.35f);
        field.Button.Clicked += (_, _) => SetFocus(focus);
        var hintText = Label(page, focus + "Hint", hint.Resolve(), 12f, DashTheme.TextMuted, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(DialogPad + left, -(top + FieldHeight + 20f)),
            new float2(-(DialogPad + right), -(top + FieldHeight + 2f)));
        _flowFields[focus] = (field, hintText, hint);
    }

    private IAssetProvider<FontSet>? MonoFont => Dash?.FontMono.Target ?? SemiboldFont;

    private void UpdateFlowFields()
    {
        if (!_flowOpen)
            return;
        foreach (var (focus, parts) in _flowFields)
        {
            string value = focus switch
            {
                Focus.NewName => _newName,
                Focus.NewEmail => _newEmail,
                Focus.NewPassword => new string('•', _newPassword.Length),
                Focus.NewConfirm => new string('•', _newConfirm.Length),
                Focus.Totp => Spaced(_totp),
                Focus.CurrentPassword => new string('•', _currentPassword.Length),
                Focus.ReplaceCode => _replaceCode,
                _ => string.Empty,
            };
            Paint(parts.Field, focus, value, string.Empty);
            if (_flowErrors.TryGetValue(focus, out var error))
            {
                SettingsUI.SetPaint(parts.Field.Panel, DashTheme.Field, _focus == focus ? DashTheme.Accent : DashTheme.Negative);
                ListingStyle.SetText(parts.Hint, error);
                ListingStyle.SetTextColor(parts.Hint, DashTheme.Negative);
            }
            else
            {
                ListingStyle.SetText(parts.Hint, parts.HintText.Resolve());
                ListingStyle.SetTextColor(parts.Hint, DashTheme.TextMuted);
            }
        }
    }

    private static string Spaced(string digits) => digits.Length <= 3 ? digits : digits[..3] + " " + digits[3..];

    // KEYS

    private string? FlowCopyText => _focus switch
    {
        Focus.NewName => _newName,
        Focus.NewEmail => _newEmail,
        Focus.Totp => _totp,
        _ => null,
    };

    private KeyboardField FlowKeyboardField
    {
        get
        {
            var slot = _flowFields.TryGetValue(_focus, out var parts) ? parts.Field.Slot : null;
            return _focus switch
            {
                Focus.NewName => new KeyboardField((int)_focus, KeyboardFieldKind.Email, slot, _newName.Length, NameMax),
                Focus.NewEmail => new KeyboardField((int)_focus, KeyboardFieldKind.Email, slot, _newEmail.Length, EmailMax),
                Focus.NewPassword => new KeyboardField((int)_focus, KeyboardFieldKind.Password, slot, _newPassword.Length, PasswordMax),
                Focus.NewConfirm => new KeyboardField((int)_focus, KeyboardFieldKind.Password, slot, _newConfirm.Length, PasswordMax),
                Focus.Totp => new KeyboardField((int)_focus, KeyboardFieldKind.Digits, slot, _totp.Length, TotpLength),
                Focus.CurrentPassword => new KeyboardField((int)_focus, KeyboardFieldKind.Password, slot, _currentPassword.Length, PasswordEntryMax),
                Focus.ReplaceCode => new KeyboardField((int)_focus, KeyboardFieldKind.Password, slot, _replaceCode.Length, CodeMax),
                _ => default,
            };
        }
    }

    private bool FlowChar(char c)
    {
        if (_focus == Focus.None || char.IsControl(c) || _flowBusy)
            return true;
        string? kept = TakeSelection();
        switch (_focus)
        {
            case Focus.NewName when _newName.Length < NameMax:
                _newName += c;
                break;
            case Focus.NewEmail when _newEmail.Length < EmailMax && !char.IsWhiteSpace(c):
                _newEmail += c;
                break;
            case Focus.NewPassword when _newPassword.Length < PasswordMax:
                _newPassword += c;
                break;
            case Focus.NewConfirm when _newConfirm.Length < PasswordMax:
                _newConfirm += c;
                break;
            case Focus.Totp when _totp.Length < TotpLength && c >= '0' && c <= '9':
                _totp += c;
                break;
            case Focus.CurrentPassword when _currentPassword.Length < PasswordEntryMax:
                _currentPassword += c;
                break;
            case Focus.ReplaceCode when _replaceCode.Length < CodeMax:
                _replaceCode += c;
                break;
        }
        KeepIfRefused(kept);
        _flowErrors.Remove(_focus);
        UpdateFlowFields();
        Repaint();
        return true;
    }

    private bool FlowBackspace()
    {
        if (_flowBusy)
            return true;
        if (TakeSelection() == null)
        {
            switch (_focus)
            {
                case Focus.NewName:
                    _newName = Chop(_newName);
                    break;
                case Focus.NewEmail:
                    _newEmail = Chop(_newEmail);
                    break;
                case Focus.NewPassword:
                    _newPassword = Chop(_newPassword);
                    break;
                case Focus.NewConfirm:
                    _newConfirm = Chop(_newConfirm);
                    break;
                case Focus.Totp:
                    _totp = Chop(_totp);
                    break;
                case Focus.CurrentPassword:
                    _currentPassword = Chop(_currentPassword);
                    break;
                case Focus.ReplaceCode:
                    _replaceCode = Chop(_replaceCode);
                    break;
            }
        }
        UpdateFlowFields();
        Repaint();
        return true;
    }

    // Enter moves down the form, submits from the last field
    private bool FlowEnter()
    {
        switch (_page)
        {
            case FlowPage.Register:
                if (_focus is Focus.NewName or Focus.NewEmail or Focus.NewPassword)
                    SetFocus(_focus + 1);
                else
                    SubmitRegister();
                break;
            case FlowPage.TwoFactorOffer:
                StartTwoFactor();
                break;
            case FlowPage.TwoFactorAgain:
                if (_focus == Focus.CurrentPassword)
                    SetFocus(Focus.ReplaceCode);
                else
                    SubmitAgain();
                break;
            case FlowPage.TwoFactorSetup:
                ConfirmTwoFactor();
                break;
        }
        return true;
    }

    // REGISTER

    private float BuildRegisterPage(Slot page)
    {
        FlowTitle(page, AccountFlowLocale.RegisterTitle.Resolve(), 24f);
        FlowText(page, "Subtitle", AccountFlowLocale.RegisterSubtitle.Resolve(), 58f, 20f, 14f, DashTheme.TextDim);
        FlowField(page, Focus.NewName, AccountFlowLocale.FieldName, AccountFlowLocale.FieldNameHint, 92f);
        FlowField(page, Focus.NewEmail, AccountFlowLocale.FieldEmail, AccountFlowLocale.FieldEmailHint, 92f + FlowFieldBlock);
        FlowField(page, Focus.NewPassword, AccountFlowLocale.FieldPassword, AccountFlowLocale.FieldPasswordHint, 92f + FlowFieldBlock * 2f);
        FlowField(page, Focus.NewConfirm, AccountFlowLocale.FieldConfirm, AccountFlowLocale.FieldConfirmHint, 92f + FlowFieldBlock * 3f);
        float buttons = 92f + FlowFieldBlock * 4f + 4f;
        FlowButton(page, "Submit", AccountFlowLocale.RegisterSubmit.Resolve(), 0f, buttons, 250f, true, SubmitRegister);
        FlowButton(page, "Back", AccountFlowLocale.RegisterBack.Resolve(), 250f + DashTheme.Gap + 4f, buttons, 150f, false, () =>
        {
            CloseFlow();
            OnLoginPressed();
        });
        FlowStatusAt(page, buttons + ActionHeight + 10f);
        return buttons + ActionHeight + 60f;
    }

    // same rules the account service checks, done here first so a typo costs no round trip
    private bool CheckRegister()
    {
        _flowErrors.Clear();
        string name = _newName.Trim();
        if (name.Length < NameMin || name.Length > NameMax)
            _flowErrors[Focus.NewName] = AccountFlowLocale.ErrorNameLength.Resolve();
        else if (!NamePattern.IsMatch(name))
            _flowErrors[Focus.NewName] = AccountFlowLocale.ErrorNameChars.Resolve();
        string email = _newEmail.Trim();
        int at = email.IndexOf('@');
        if (at <= 0 || at != email.LastIndexOf('@') || at == email.Length - 1)
            _flowErrors[Focus.NewEmail] = AccountFlowLocale.ErrorEmail.Resolve();
        if (!PasswordFits(_newPassword))
            _flowErrors[Focus.NewPassword] = AccountFlowLocale.ErrorPassword.Resolve();
        if (_newConfirm != _newPassword)
            _flowErrors[Focus.NewConfirm] = AccountFlowLocale.ErrorConfirm.Resolve();
        return _flowErrors.Count == 0;
    }

    private static bool PasswordFits(string password)
    {
        if (password.Length < PasswordMin || password.Length > PasswordMax)
            return false;
        bool upper = false, lower = false, digit = false, symbol = false;
        foreach (char c in password)
        {
            upper |= char.IsUpper(c);
            lower |= char.IsLower(c);
            digit |= char.IsDigit(c);
            symbol |= !char.IsLetterOrDigit(c);
        }
        return upper && lower && digit && symbol;
    }

    private async void SubmitRegister()
    {
        if (_flowBusy || _page != FlowPage.Register)
            return;
        var client = Client;
        if (client == null || !Connectivity.IsOnline)
        {
            SetFlowStatus(AccountFlowLocale.Offline, DashTheme.Warning);
            return;
        }
        if (!CheckRegister())
        {
            foreach (var focus in new[] { Focus.NewName, Focus.NewEmail, Focus.NewPassword, Focus.NewConfirm })
            {
                if (_flowErrors.ContainsKey(focus))
                {
                    _focus = focus;
                    break;
                }
            }
            UpdateFlowFields();
            Repaint();
            return;
        }

        var world = World;
        int serial = _flowSerial;
        string name = _newName.Trim();
        string email = _newEmail.Trim();
        string password = _newPassword;
        _flowBusy = true;
        _focus = Focus.None;
        UpdateFlowFields();
        SetFlowStatus(AccountFlowLocale.RegisterBusy, DashTheme.TextDim);

        var made = await client.Register(name, email, password);
        if (!made.Success)
        {
            OnUi(world, () =>
            {
                if (serial != _flowSerial)
                    return;
                _flowBusy = false;
                ShowRegisterRefusal(made);
            });
            return;
        }

        OnUi(world, () =>
        {
            if (serial == _flowSerial)
                SetFlowStatus(AccountFlowLocale.SigningIn, DashTheme.TextDim);
        });
        _username = name;
        var signed = await client.SignIn(name, password, _remember, null);
        OnUi(world, () =>
        {
            if (serial != _flowSerial)
                return;
            _flowBusy = false;
            ForgetTyped();
            if (!signed.Success)
            {
                SetFlowStatus(AccountFlowLocale.SignInAfterFailed, DashTheme.Warning);
                return;
            }
            ProfileName = name;
            // the next page needs the password, cleared once that page is left
            _currentPassword = password;
            ShowPage(FlowPage.TwoFactorOffer);
        });
    }

    // form check errors come keyed by field name, anything else is one message naming the field
    private void ShowRegisterRefusal(ApiResponse refusal)
    {
        _flowErrors.Clear();
        SetFlowStatus(LocaleText.Plain(string.Empty), DashTheme.TextDim);
        if (refusal.Status == HttpStatusCode.Conflict)
            _flowErrors[Focus.NewName] = AccountFlowLocale.ErrorNameTaken.Resolve();
        else if (refusal.Status == HttpStatusCode.TooManyRequests)
            SetFlowStatus(AccountFlowLocale.ErrorTooMany, DashTheme.Warning);
        else if (refusal.Status == HttpStatusCode.Locked)
            SetFlowStatus(AccountFlowLocale.ErrorSuspended, DashTheme.Negative);
        else if (refusal.Status == HttpStatusCode.BadRequest)
            ReadFieldErrors(refusal.RawBody, refusal.Message);
        else
            SetFlowStatus((int)refusal.Status == 0 || refusal.Status == HttpStatusCode.ServiceUnavailable
                ? AccountFlowLocale.Offline : AccountFlowLocale.ErrorFailed, DashTheme.Warning);
        foreach (var focus in new[] { Focus.NewName, Focus.NewEmail, Focus.NewPassword })
        {
            if (_flowErrors.ContainsKey(focus))
            {
                _focus = focus;
                break;
            }
        }
        UpdateFlowFields();
        Repaint();
    }

    private void ReadFieldErrors(string? body, string? message)
    {
        try
        {
            using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
            var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Object)
            {
                foreach (var entry in errors.EnumerateObject())
                {
                    var focus = FieldOf(entry.Name);
                    if (focus != Focus.None && entry.Value.ValueKind == JsonValueKind.Array && entry.Value.GetArrayLength() > 0)
                        _flowErrors[focus] = entry.Value[0].GetString() ?? string.Empty;
                }
            }
        }
        catch (JsonException)
        {
        }
        if (_flowErrors.Count > 0 || string.IsNullOrEmpty(message))
        {
            if (_flowErrors.Count == 0)
                SetFlowStatus(AccountFlowLocale.ErrorFailed, DashTheme.Warning);
            return;
        }
        if (message.Contains("email", StringComparison.OrdinalIgnoreCase))
            _flowErrors[Focus.NewEmail] = message.Contains("registered", StringComparison.OrdinalIgnoreCase)
                ? AccountFlowLocale.ErrorEmailTaken.Resolve() : message;
        else if (message.Contains("password", StringComparison.OrdinalIgnoreCase))
            _flowErrors[Focus.NewPassword] = message;
        else if (message.Contains("username", StringComparison.OrdinalIgnoreCase))
            _flowErrors[Focus.NewName] = message;
        else
            SetFlowStatus(LocaleText.Plain(message), DashTheme.Warning);
    }

    private static Focus FieldOf(string key) => key.ToLowerInvariant() switch
    {
        "username" => Focus.NewName,
        "email" => Focus.NewEmail,
        "password" => Focus.NewPassword,
        _ => Focus.None,
    };

    // TWO-FACTOR

    private float BuildOfferPage(Slot page)
    {
        FlowTitle(page, ProfileName.Length > 0 ? AccountFlowLocale.OfferTitle(ProfileName).Resolve() : AccountFlowLocale.SetUp.Resolve(), 24f);
        var tile = SettingsUI.Child(page, "Lock", new float2(0f, 1f), new float2(0f, 1f), new float2(DialogPad, -142f), new float2(DialogPad + 60f, -82f));
        SettingsUI.Panel(tile, DashTheme.AccentSoft, color.Transparent, 30f);
        var glyph = SettingsUI.Child(tile, "Glyph", float2.Zero, float2.One, new float2(15f, 15f), new float2(-15f, -15f));
        var icon = glyph.AttachComponent<ImageProvider>();
        icon.GenerateMipmaps.Value = false;
        icon.URL.Value = new Uri("res://Assets/Textures/Icons/lock.svg");
        var image = glyph.AttachComponent<Image>();
        image.Texture.Target = icon;
        image.Tint.Value = DashTheme.Accent;
        Label(page, "Lead", AccountFlowLocale.OfferLead.Resolve(), 18f, DashTheme.Text, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(DialogPad + 78f, -106f), new float2(-DialogPad, -82f), SemiboldFont);
        FlowText(page, "Text", AccountFlowLocale.OfferText.Resolve(), 110f, 76f, 14f, DashTheme.TextDim, left: 78f);
        FlowField(page, Focus.CurrentPassword, AccountFlowLocale.FieldCurrentPassword, AccountFlowLocale.FieldCurrentPasswordHint, 190f);
        float buttons = 190f + FlowFieldBlock + 4f;
        FlowButton(page, "SetUp", AccountFlowLocale.SetUp.Resolve(), 0f, buttons, 230f, true, StartTwoFactor);
        FlowButton(page, "Skip", AccountFlowLocale.NotNow.Resolve(), 230f + DashTheme.Gap + 4f, buttons, 150f, false,
            () => ShowAfter(FlowPage.TwoFactorOffer));
        FlowStatusAt(page, buttons + ActionHeight + 10f);
        return buttons + ActionHeight + 60f;
    }

    private async void StartTwoFactor()
    {
        var client = Client;
        if (_flowBusy || client == null || _page != FlowPage.TwoFactorOffer)
            return;
        if (_currentPassword.Length == 0)
        {
            ShowFieldError(Focus.CurrentPassword, AccountFlowLocale.EnterPassword);
            return;
        }
        var world = World;
        int serial = _flowSerial;
        string password = _currentPassword;
        _flowBusy = true;
        _replacing = false;
        _startedWithNoCode = false;
        SetFlowStatus(AccountFlowLocale.Starting, DashTheme.TextDim);
        var setup = await client.Enable2FA(password);
        OnUi(world, () =>
        {
            if (serial != _flowSerial)
                return;
            _flowBusy = false;
            if (setup.Success && setup.Data != null && !string.IsNullOrEmpty(setup.Data.QrCode))
            {
                _setup = setup.Data;
                ShowPage(FlowPage.TwoFactorSetup);
                return;
            }
            bool already = setup.Message?.Contains("already enabled", StringComparison.OrdinalIgnoreCase) == true;
            if (already)
                _twoFactorOn = true;
            if (setup.Error == "wrong_password")
            {
                _currentPassword = string.Empty;
                SetFlowStatus(LocaleText.Plain(string.Empty), DashTheme.TextDim);
                ShowFieldError(Focus.CurrentPassword, AccountFlowLocale.WrongPassword);
                return;
            }
            SetFlowStatus(already ? AccountFlowLocale.TwoFactorAlreadyOn
                : setup.Status == HttpStatusCode.TooManyRequests ? AccountFlowLocale.TooManyTries : AccountFlowLocale.TwoFactorFailed, DashTheme.Warning);
        });
    }

    private void ShowFieldError(Focus focus, LocaleText error)
    {
        _flowErrors[focus] = error.Resolve();
        _focus = focus;
        UpdateFlowFields();
        Repaint();
    }

    // setting up 2fa again needs the password plus a code the current setup accepts, then the same two pages as the first setup
    private float BuildAgainPage(Slot page)
    {
        FlowTitle(page, AccountFlowLocale.AgainTitle.Resolve(), 24f);
        FlowText(page, "Text", AccountFlowLocale.AgainText.Resolve(), 58f, 44f, 14f, DashTheme.TextDim);
        if (_codesLeft >= 0)
            FlowText(page, "CodesLeft", AccountFlowLocale.CodesLeft(_codesLeft).Resolve(), 104f, 20f, 14f, _codesLeft <= CodesLowAt ? DashTheme.Warning : DashTheme.TextDim);
        FlowField(page, Focus.CurrentPassword, AccountFlowLocale.FieldCurrentPassword, AccountFlowLocale.FieldCurrentPasswordHint, 132f);
        FlowField(page, Focus.ReplaceCode, AccountFlowLocale.FieldReplaceCode,
            _recoveredSignIn ? AccountFlowLocale.FieldReplaceCodeEmptyOk : AccountFlowLocale.FieldReplaceCodeHint, 132f + FlowFieldBlock);
        float buttons = 132f + FlowFieldBlock * 2f + 4f;
        FlowButton(page, "Continue", AccountFlowLocale.Continue.Resolve(), 0f, buttons, 230f, true, SubmitAgain);
        FlowButton(page, "Skip", AccountFlowLocale.NotNow.Resolve(), 230f + DashTheme.Gap + 4f, buttons, 150f, false, CloseFlow);
        FlowStatusAt(page, buttons + ActionHeight + 10f);
        return buttons + ActionHeight + 60f;
    }

    private async void SubmitAgain()
    {
        var client = Client;
        if (_flowBusy || client == null || _page != FlowPage.TwoFactorAgain)
            return;
        if (_currentPassword.Length == 0)
        {
            ShowFieldError(Focus.CurrentPassword, AccountFlowLocale.EnterPassword);
            return;
        }
        string code = _replaceCode.Trim();
        if (code.Length == 0 && !_recoveredSignIn)
        {
            ShowFieldError(Focus.ReplaceCode, AccountFlowLocale.CodeNeeded);
            return;
        }
        var world = World;
        int serial = _flowSerial;
        string password = _currentPassword;
        _flowBusy = true;
        _focus = Focus.None;
        UpdateFlowFields();
        SetFlowStatus(AccountFlowLocale.Starting, DashTheme.TextDim);
        var setup = await client.Replace2FA(password, code.Length == 0 ? null : code);
        OnUi(world, () =>
        {
            if (serial != _flowSerial)
                return;
            _flowBusy = false;
            if (setup.Success && setup.Data != null && !string.IsNullOrEmpty(setup.Data.QrCode))
            {
                _setup = setup.Data;
                _replacing = true;
                _startedWithNoCode = code.Length == 0;
                ShowPage(FlowPage.TwoFactorSetup);
                return;
            }
            SetFlowStatus(LocaleText.Plain(string.Empty), DashTheme.TextDim);
            switch (setup.Error)
            {
                case "wrong_password":
                    _currentPassword = string.Empty;
                    ShowFieldError(Focus.CurrentPassword, AccountFlowLocale.WrongPassword);
                    return;
                case "wrong_code":
                    _replaceCode = string.Empty;
                    ShowFieldError(Focus.ReplaceCode, AccountFlowLocale.WrongCodeAgain);
                    return;
                case "code_needed":
                    _recoveredSignIn = false;
                    ShowFieldError(Focus.ReplaceCode, AccountFlowLocale.CodeNeeded);
                    return;
                case "too_many_wrong_codes" when setup.RetryAfterSeconds > 0:
                    SetFlowStatus(AccountFlowLocale.TooManyWrongCodes(setup.RetryAfterSeconds), DashTheme.Negative);
                    return;
                case "two_factor_unavailable":
                    SetFlowStatus(AccountFlowLocale.UseRecoveryCode, DashTheme.Warning);
                    return;
            }
            SetFlowStatus(setup.Status == HttpStatusCode.TooManyRequests ? AccountFlowLocale.TooManyTries : AccountFlowLocale.TwoFactorFailed, DashTheme.Warning);
        });
    }

    private void AfterRecoverySignIn(int left)
    {
        _codesLeft = left;
        _recoveredSignIn = true;
        if (left <= 1)
            OpenFlow(FlowPage.TwoFactorAgain);
        else
            ShowCodesLow();
    }

    private void ShowCodesLow()
    {
        if (_twoFactorOn && _codesLeft >= 0 && _codesLeft <= CodesLowAt)
            SetStatus(AccountFlowLocale.CodesLow(_codesLeft).Resolve(), DashTheme.Warning);
        else
            SetStatus(string.Empty, DashTheme.TextMuted);
    }

    private float BuildSetupPage(Slot page)
    {
        var setup = _setup;
        FlowTitle(page, AccountFlowLocale.ScanTitle.Resolve(), 24f, size: 20f);
        // white card behind the QR, phone cameras want black on white whatever the theme colours are
        var card = SettingsUI.Child(page, "Qr", new float2(0f, 1f), new float2(0f, 1f), new float2(DialogPad, -(70f + QrSize)), new float2(DialogPad + QrSize, -70f));
        SettingsUI.Panel(card, color.White, color.Transparent, 10f);
        var code = SettingsUI.Child(card, "Code", float2.Zero, float2.One, new float2(6f, 6f), new float2(-6f, -6f));
        var texture = code.AttachComponent<QrTextureProvider>();
        var image = code.AttachComponent<Image>();
        image.Texture.Target = texture;
        image.Tint.Value = color.White;
        // wait a frame so the image is listening for the texture
        if (setup != null)
            World?.RunInUpdates(1, () =>
            {
                if (!texture.IsDestroyed)
                    texture.Show(setup.QrCode);
            });

        float left = QrSize + 22f;
        FlowText(page, "KeyLabel", AccountFlowLocale.KeyLabel.Resolve(), 70f, 18f, 13f, DashTheme.TextDim, left: left, right: 64f);
        var copy = SettingsUI.Child(page, "Copy", new float2(1f, 1f), new float2(1f, 1f), new float2(-(DialogPad + 60f), -90f), new float2(-DialogPad, -68f));
        var copyText = Label(copy, "Text", AccountFlowLocale.CopyKey.Resolve(), 13f, DashTheme.Accent, TextHorizontalAlignment.Right,
            float2.Zero, float2.One, float2.Zero, float2.Zero, SemiboldFont);
        var copyButton = copy.AttachComponent<Button>();
        var ink = copyButton.AddStateTint(copyText.Color, DashTheme.Accent, TintBlend.Replace);
        ink.HoverColor.Value = DashTheme.AccentHover;
        ink.PushedColor.Value = DashTheme.AccentPressed;
        copyButton.Clicked += (_, _) =>
        {
            var clipboard = Engine.Current?.InputInterface?.ClipboardText;
            if (clipboard == null || _setup == null)
                return;
            clipboard.SetText(_setup.Secret);
            SetFlowStatus(AccountFlowLocale.Copied, DashTheme.TextDim);
        };
        var key = FlowText(page, "Key", Grouped(setup?.Secret ?? string.Empty), 94f, 60f, 17f, DashTheme.Text, left: left);
        key.Font.Target = MonoFont!;
        FlowField(page, Focus.Totp, AccountFlowLocale.CodeLabel, LocaleText.Plain(string.Empty), 160f, left: left);
        FlowButton(page, "TurnOn", (_replacing ? AccountFlowLocale.SwitchToNew : AccountFlowLocale.TurnOn).Resolve(), left, 254f, FlowWidth - DialogPad * 2f - left, true, ConfirmTwoFactor);
        FlowStatusAt(page, 70f + QrSize + 14f, 36f);
        if (_replacing)
            SetFlowStatus(_startedWithNoCode ? AccountFlowLocale.StayOnPage : AccountFlowLocale.OldStillWorks, _startedWithNoCode ? DashTheme.Warning : DashTheme.TextDim);
        FlowButton(page, "Skip", AccountFlowLocale.NotNow.Resolve(), 0f, 70f + QrSize + 56f, 150f, false, () => ShowAfter(FlowPage.TwoFactorSetup));
        return 70f + QrSize + 56f + ActionHeight + DialogPad;
    }

    private static string Grouped(string secret)
    {
        var grouped = new StringBuilder(secret.Length + secret.Length / 4);
        for (int i = 0; i < secret.Length; i++)
        {
            if (i > 0 && i % 4 == 0)
                grouped.Append(' ');
            grouped.Append(secret[i]);
        }
        return grouped.ToString();
    }

    private async void ConfirmTwoFactor()
    {
        var client = Client;
        if (_flowBusy || client == null || _page != FlowPage.TwoFactorSetup)
            return;
        if (_totp.Length != 6)
        {
            _flowErrors[Focus.Totp] = AccountFlowLocale.SixDigits.Resolve();
            UpdateFlowFields();
            Repaint();
            return;
        }
        var world = World;
        int serial = _flowSerial;
        string code = _totp;
        _flowBusy = true;
        SetFlowStatus(AccountFlowLocale.Checking, DashTheme.TextDim);
        var answer = await client.Verify2FA(code);
        OnUi(world, () =>
        {
            if (serial != _flowSerial)
                return;
            _flowBusy = false;
            if (answer.Success)
            {
                _twoFactorOn = true;
                _totp = string.Empty;
                _codesLeft = _setup?.RecoveryCodes?.Count ?? -1;
                _replacing = false;
                _startedWithNoCode = false;
                _recoveredSignIn = false;
                ShowPage(FlowPage.RecoveryCodes);
                ApplyEmailState();
                ShowCodesLow();
                return;
            }
            _totp = string.Empty;
            if (answer.Error == "setup_gone")
            {
                ShowPage(_replacing ? FlowPage.TwoFactorAgain : FlowPage.TwoFactorOffer);
                SetFlowStatus(AccountFlowLocale.SetupGone, DashTheme.Warning);
                return;
            }
            _focus = Focus.Totp;
            _flowErrors[Focus.Totp] = (answer.Status == HttpStatusCode.BadRequest ? AccountFlowLocale.WrongCode
                : answer.Status == HttpStatusCode.TooManyRequests ? AccountFlowLocale.TooManyTries : AccountFlowLocale.TwoFactorFailed).Resolve();
            SetFlowStatus(LocaleText.Plain(string.Empty), DashTheme.TextDim);
            UpdateFlowFields();
            Repaint();
        });
    }

    private float BuildCodesPage(Slot page)
    {
        var badge = SettingsUI.Child(page, "Badge", new float2(0f, 1f), new float2(0f, 1f), new float2(DialogPad, -62f), new float2(DialogPad + 38f, -24f));
        SettingsUI.Panel(badge, DashTheme.Positive, color.Transparent, 19f);
        CheckIcon(badge, DashTheme.TextOnLight);
        FlowTitle(page, AccountFlowLocale.OnTitle.Resolve(), 27f, left: 52f);
        FlowText(page, "Text", AccountFlowLocale.CodesText.Resolve(), 76f, 44f, 14f, DashTheme.TextDim);
        var box = SettingsUI.Child(page, "Codes", new float2(0f, 1f), new float2(1f, 1f), new float2(DialogPad, -276f), new float2(-DialogPad, -132f));
        SettingsUI.Panel(box, DashTheme.Field, DashTheme.OutlineStrong, DashTheme.RadiusCard);
        var codes = _setup?.RecoveryCodes ?? new List<string>();
        for (int i = 0; i < codes.Count && i < 10; i++)
        {
            float column = i % 2 == 0 ? 0f : 0.5f;
            float top = 14f + (i / 2) * 30f;
            var cell = SettingsUI.Child(box, "Code" + i, new float2(column, 1f), new float2(column + 0.5f, 1f),
                new float2(18f, -(top + 28f)), new float2(-8f, -top));
            var text = SettingsUI.FillLabel(cell, "Text", MonoFont, 18f, DashTheme.Text, TextHorizontalAlignment.Left);
            text.Content.Value = codes[i];
        }
        const float row = 296f;
        float half = (FlowWidth - DialogPad * 2f - DashTheme.Gap - 4f) * 0.5f;
        FlowButton(page, "CopyCodes", AccountFlowLocale.CopyCodes.Resolve(), 0f, row, half, false, CopyCodes);
        if (CodesFileDialogs != null)
            FlowButton(page, "SaveCodes", AccountFlowLocale.SaveCodes.Resolve(), half + DashTheme.Gap + 4f, row, half, false, SaveCodesFile);
        float done = row + ActionHeight + 12f;
        FlowButton(page, "Saved", AccountFlowLocale.SavedThem.Resolve(), 0f, done, 200f, true, () => ShowAfter(FlowPage.RecoveryCodes));
        float note = done + ActionHeight + 10f;
        FlowStatusAt(page, note, 20f);
        _codesHint = FlowText(page, "Hint", string.Empty, note + 20f, 52f, DashTheme.FontSmall, DashTheme.TextMuted);
        return note + 88f;
    }

    // clipboard never gets wiped after, clearing someones clipboard while theyre halfway through pasting into a
    // password manager is worse than leaving it -xlinka
    private void CopyCodes()
    {
        var codes = _setup?.RecoveryCodes;
        if (_page != FlowPage.RecoveryCodes || codes == null || codes.Count == 0)
            return;
        var clipboard = Engine.Current?.InputInterface?.ClipboardText;
        if (clipboard == null)
        {
            ShowCodesNote(AccountFlowLocale.CodesCopyFailed, DashTheme.Warning, LocaleText.Plain(string.Empty));
            return;
        }
        clipboard.SetText(string.Join("\n", codes));
        ShowCodesNote(AccountFlowLocale.CodesCopied, DashTheme.Positive, AccountFlowLocale.CodesCopiedHint);
    }

    private void ShowCodesNote(LocaleText status, in color tint, LocaleText hint)
    {
        SetFlowStatus(status, tint);
        if (_codesHint != null && !_codesHint.IsDestroyed)
            ListingStyle.SetText(_codesHint, hint.Resolve());
        Repaint();
    }

    // the system save window opens on the monitor so in a headset its bloody useless, no button beats one that opens
    // something you cant see -xlinka
    private static IFileDialogs? CodesFileDialogs
    {
        get
        {
            var input = Engine.Current?.InputInterface;
            return input == null || input.IsVRActive ? null : input.FileDialogs;
        }
    }

    private const string CodesFileExtension = ".txt";

    private void SaveCodesFile()
    {
        var codes = _setup?.RecoveryCodes;
        var dialogs = CodesFileDialogs;
        if (_page != FlowPage.RecoveryCodes || codes == null || codes.Count == 0 || dialogs == null)
            return;
        var world = World;
        int serial = _flowSerial;
        string text = CodesFileText(codes);
        bool opened = dialogs.PickSave(AccountFlowLocale.CodesSaveTitle.Resolve(), StoredFiles.DefaultFolder,
            AccountFlowLocale.CodesFileName.Resolve() + CodesFileExtension, "*" + CodesFileExtension + ";" + AccountFlowLocale.CodesFileKind.Resolve(),
            picked =>
            {
                if (string.IsNullOrEmpty(picked))
                    return;
                string target = Path.HasExtension(picked) ? picked : picked + CodesFileExtension;
                // off the update thread, the picked folder can be a usb stick or a share that takes its sweet time -xlinka
                _ = Task.Run(() =>
                {
                    string? problem = WriteCodesFile(target, text);
                    OnUi(world, () =>
                    {
                        if (serial != _flowSerial)
                            return;
                        if (problem == null)
                            ShowCodesNote(AccountFlowLocale.CodesSaved, DashTheme.Positive, AccountFlowLocale.CodesSavedHint(target));
                        else
                            ShowCodesNote(AccountFlowLocale.CodesSaveFailed, DashTheme.Warning, LocaleText.Plain(problem));
                    });
                });
            });
        if (!opened)
            ShowCodesNote(AccountFlowLocale.CodesNoDialog, DashTheme.Warning, LocaleText.Plain(string.Empty));
    }

    private string CodesFileText(List<string> codes)
    {
        var text = new StringBuilder();
        text.Append((ProfileName.Length > 0 ? AccountFlowLocale.CodesFileHeader(ProfileName) : AccountFlowLocale.CodesFileHeaderNoName).Resolve());
        text.Append(Environment.NewLine).Append(Environment.NewLine);
        foreach (var code in codes)
            text.Append(code).Append(Environment.NewLine);
        return text.ToString();
    }

    private static string? WriteCodesFile(string path, string text)
    {
        try
        {
            File.WriteAllText(path, text);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException
            or System.Security.SecurityException)
        {
            return ex.Message;
        }
    }

    // EMAIL

    private float BuildVerifyPage(Slot page)
    {
        var badge = SettingsUI.Child(page, "Badge", new float2(0f, 1f), new float2(0f, 1f), new float2(DialogPad, -84f), new float2(DialogPad + 60f, -24f));
        SettingsUI.Panel(badge, DashTheme.AccentSoft, color.Transparent, 30f);
        var at = SettingsUI.FillLabel(badge, "At", BoldFont, 30f, DashTheme.Accent);
        at.Content.Value = "@";
        FlowTitle(page, AccountFlowLocale.VerifyTitle.Resolve(), 38f, left: 78f);
        FlowText(page, "Text", AccountFlowLocale.VerifyText(AccountEmail.Address ?? string.Empty).Resolve(), 100f, 44f, 15f, DashTheme.TextDim);
        _waitingDots = FlowText(page, "Waiting", AccountFlowLocale.Waiting.Resolve(), 154f, 22f, 14f, DashTheme.Accent);
        FlowStatusAt(page, 182f, 40f);
        _flowSend = FlowButton(page, "Send", AccountEmailLocale.SendAgain.Resolve(), 0f, 230f, 180f, true, SendFromFlow);
        FlowButton(page, "Check", AccountEmailLocale.Check.Resolve(), 180f + DashTheme.Gap + 4f, 230f, 144f, false, CheckFromFlow);
        FlowButton(page, "Later", AccountFlowLocale.Later.Resolve(), 324f + (DashTheme.Gap + 4f) * 2f, 230f, 104f, false, CloseFlow);
        RefreshFlowSend();
        PollVerify(_flowSerial);
        return 230f + ActionHeight + DialogPad + 8f;
    }

    // polls the account every few seconds while the page is up, so the mail link click shows here. the dots under the
    // address mean it's still polling
    private void PollVerify(int serial)
    {
        World?.RunInSeconds(VerifyPollSeconds, () =>
        {
            if (IsDestroyed || serial != _flowSerial || _page != FlowPage.VerifyEmail || !_flowOpen)
                return;
            _dots = (_dots + 1) % 4;
            if (_waitingDots != null && !_waitingDots.IsDestroyed)
                ListingStyle.SetText(_waitingDots, AccountFlowLocale.Waiting.Resolve() + new string('.', _dots));
            _ = AccountEmail.RecheckAsync(force: true);
            Repaint();
            PollVerify(serial);
        });
    }

    private void RefreshFlowSend()
    {
        var pill = _flowSend;
        if (pill == null || pill.Text.IsDestroyed)
            return;
        int wait = AccountEmail.ResendWaitSeconds;
        bool live = wait == 0 && !_sending;
        ListingStyle.SetText(pill.Text, _sending ? AccountEmailLocale.Sending.Resolve()
            : wait > 0 ? AccountEmailLocale.SendAgainIn(wait).Resolve() : AccountEmailLocale.SendAgain.Resolve());
        ListingStyle.SetInteractable(pill.Button, live);
        if (live)
            pill.SetRamp(DashTheme.Accent, DashTheme.AccentHover, DashTheme.AccentPressed, WidgetScreen.OnFill(DashTheme.Accent));
        else
            pill.SetRamp(DashTheme.Field, DashTheme.Field, DashTheme.Field, DashTheme.TextMuted);
        if (wait > 0)
            TickCooldown();
    }

    private async void SendFromFlow()
    {
        if (_sending || AccountEmail.ResendWaitSeconds > 0)
            return;
        var world = World;
        int serial = _flowSerial;
        _sending = true;
        RefreshFlowSend();
        var outcome = await AccountEmail.ResendAsync();
        OnUi(world, () =>
        {
            _sending = false;
            RefreshFlowSend();
            RefreshCardPills();
            if (serial == _flowSerial)
                SetFlowStatus(AccountEmail.Describe(outcome), outcome == ResendOutcome.Sent ? DashTheme.Positive : DashTheme.Warning);
            if (outcome == ResendOutcome.AlreadyVerified && _page == FlowPage.VerifyEmail)
                ShowPage(FlowPage.Verified);
        });
    }

    private async void CheckFromFlow()
    {
        if (_checking)
            return;
        var world = World;
        int serial = _flowSerial;
        _checking = true;
        SetFlowStatus(AccountEmailLocale.Checking, DashTheme.TextDim);
        await AccountEmail.RecheckAsync(force: true);
        OnUi(world, () =>
        {
            _checking = false;
            if (serial != _flowSerial)
                return;
            if (AccountEmail.Known && AccountEmail.Verified)
                ShowPage(FlowPage.Verified);
            else
                SetFlowStatus(AccountEmailLocale.StillNotVerified, DashTheme.Warning);
        });
    }

    private float BuildVerifiedPage(Slot page)
    {
        const float badge = 112f;
        var seal = SettingsUI.Child(page, "Seal", new float2(0.5f, 1f), new float2(0.5f, 1f),
            new float2(-badge * 0.5f, -(30f + badge)), new float2(badge * 0.5f, -30f));
        var glow = SettingsUI.Child(seal, "Glow", float2.Zero, float2.One, new float2(-10f, -10f), new float2(10f, 10f));
        SettingsUI.Panel(glow, new color(DashTheme.Positive.r, DashTheme.Positive.g, DashTheme.Positive.b, 0.18f), color.Transparent, badge * 0.5f + 10f);
        var disc = SettingsUI.Child(seal, "Disc", float2.Zero, float2.One, float2.Zero, float2.Zero);
        SettingsUI.Panel(disc, DashTheme.Positive, color.Transparent, badge * 0.5f);
        var check = SettingsUI.Child(disc, "Check", float2.Zero, float2.One, new float2(26f, 26f), new float2(-26f, -26f));
        var icon = check.AttachComponent<ImageProvider>();
        icon.GenerateMipmaps.Value = false;
        icon.URL.Value = new Uri("res://Assets/Textures/Icons/check.svg");
        var mark = check.AttachComponent<Image>();
        mark.Texture.Target = icon;
        mark.Tint.Value = DashTheme.TextOnLight;
        FlowText(page, "Title", AccountFlowLocale.VerifiedTitle.Resolve(), 30f + badge + 22f, 36f, 28f, DashTheme.Text,
            align: TextHorizontalAlignment.Center).Font.Target = BoldFont!;
        FlowText(page, "Text", AccountFlowLocale.VerifiedText.Resolve(), 30f + badge + 64f, 44f, 15f, DashTheme.TextDim,
            align: TextHorizontalAlignment.Center);
        float buttons = 30f + badge + 124f;
        FlowButton(page, "Done", AccountFlowLocale.Done.Resolve(), (FlowWidth - DialogPad * 2f - 200f) * 0.5f, buttons, 200f, true, CloseFlow);
        GrowSeal(SettingsUI.Rect(seal), badge, _flowSerial, 0f);
        return buttons + ActionHeight + DialogPad + 8f;
    }

    private void GrowSeal(RectTransform rect, float size, int serial, float elapsed)
    {
        float t = System.Math.Clamp(elapsed / BadgeGrowSeconds, 0f, 1f);
        // ease out with a little overshoot, so it lands rather than slides
        float s = 1f + 2.2f * MathF.Pow(t - 1f, 3f) + 1.2f * MathF.Pow(t - 1f, 2f);
        float half = size * 0.5f * System.Math.Max(0.05f, s);
        float centre = 30f + size * 0.5f;
        SettingsUI.SetOffsets(rect, new float2(-half, -(centre + half)), new float2(half, -(centre - half)));
        Repaint();
        if (t >= 1f)
            return;
        World?.RunInUpdates(1, () =>
        {
            if (!IsDestroyed && serial == _flowSerial && !rect.IsDestroyed)
                GrowSeal(rect, size, serial, elapsed + (float)(World?.Time.Delta ?? 1.0 / 60.0));
        });
    }
}
