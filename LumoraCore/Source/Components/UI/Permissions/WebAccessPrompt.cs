// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core.Localization;
using Lumora.Core.Networking.Web;

namespace Lumora.Core.Components.UI;

// Allow dead for 3 s, clock restarts on rebuild or dash reopen so an in-flight click cant land on Allow
// dismiss = Ignored, not remembered -xlinka
[ComponentCategory("Hidden")]
public sealed class WebAccessPrompt : Component
{
    public const float AllowDelay = 3f;

    private const int DenyIndex = 0;
    private const int AllowIndex = 1;
    // clip long user/world names so they can't push the host out of the box
    private const int NameLength = 48;
    // world-supplied text clipped harder, the box must still show what allowing means
    private const int StatedLength = 120;
    private const float ExtraRoomWithReason = 64f;
    private const float ExtraRoomPerWorld = 88f;

    private static readonly LocaleText DenyText = "WebAccess.Prompt.Deny".AsLocale("Deny");
    private static readonly LocaleText AllowText = "WebAccess.Prompt.Allow".AsLocale("Allow");
    private static readonly LocaleText UnknownAuthor = "WebAccess.Prompt.UnknownAuthor".AsLocale("an unknown author");
    private static readonly LocaleText UnnamedWorld = "WebAccess.Prompt.UnnamedWorld".AsLocale("an unnamed world");

    private WebAccessQuestion? _question;
    private ModalRequest? _request;
    private ModalHost? _host;
    private Button? _allowButton;
    private bool _allowReady;
    private double _allowAt;
    private ulong _lastUpdate;
    // set when the dash was opened for a question, closes again when no question follows
    private bool _closeDash;

    public WebAccessQuestion? Question => _question;

    public bool AllowReady => _question != null && _allowReady;

    public static WebAccessPrompt? For(Dashboard? dashboard)
    {
        if (dashboard == null || dashboard.IsDestroyed || dashboard.Slot == null || dashboard.Slot.IsDestroyed)
            return null;
        return dashboard.Slot.GetComponent<WebAccessPrompt>() ?? dashboard.Slot.AttachComponent<WebAccessPrompt>();
    }

    public void Present(WebAccessQuestion question, bool openedDash)
    {
        if (ReferenceEquals(_question, question))
            return;
        if (_question != null)
            TakeDown();

        var host = ModalHost.For(Slot);
        if (host == null)
        {
            question.CannotShow();
            return;
        }
        Hook(host);

        var request = new ModalRequest
        {
            Title = question.Scope.Title,
            Message = MessageFor(question),
            ExtraMessageHeight = question.Scope.PerWorld ? ExtraRoomPerWorld
                : question.StatedReason.Length > 0 || question.Scope != AccessScope.Web ? ExtraRoomWithReason : 0f,
            Invoker = Slot,
            CancelIndex = -1,
            DefaultIndex = -1,
            DismissOnScrim = true,
        };
        request.AddOption(DenyText);
        request.AddOption(AllowText, ModalOptionStyle.Accent);
        request.Completed = result => OnCompleted(request, result);

        _question = question;
        _request = request;
        _allowReady = false;
        _closeDash |= openedDash;
        if (!host.Open(request))
        {
            _question = null;
            _request = null;
            question.CannotShow();
            ScheduleDashClose();
            return;
        }
        Gate(restart: true);
    }

    public void Withdraw(WebAccessQuestion question)
    {
        if (!ReferenceEquals(_question, question))
            return;
        TakeDown();
        ScheduleDashClose();
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        Gate(restart: false);
    }

    public override void OnDestroy()
    {
        if (_host != null)
            _host.Closed -= OnHostClosed;
        _host = null;
        var question = _question;
        _question = null;
        _request = null;
        _allowButton = null;
        question?.Answer(WebAccessAnswer.Ignored);
        base.OnDestroy();
    }

    // Allow goes live only after AllowDelay on screen. a new button instance means a rebuild, a gap in updates means
    // the dash was closed
    private void Gate(bool restart)
    {
        var host = _host;
        if (_request == null || host == null || host.IsDestroyed || !ReferenceEquals(host.Current, _request))
            return;
        var buttons = host.OptionButtons;
        if (buttons.Count <= AllowIndex)
            return;
        var allow = buttons[AllowIndex];
        if (allow == null || allow.IsDestroyed)
            return;

        var time = World.Time;
        if (restart || !ReferenceEquals(allow, _allowButton) || time.UpdateIndex > _lastUpdate + 1)
        {
            _allowButton = allow;
            _allowAt = time.TotalTime + AllowDelay;
        }
        _lastUpdate = time.UpdateIndex;
        _allowReady = time.TotalTime >= _allowAt;
        if (allow.Interactable.Value != _allowReady)
            allow.Interactable.Value = _allowReady;
    }

    private void OnCompleted(ModalRequest request, ModalResult result)
    {
        if (!ReferenceEquals(_request, request))
            return;
        var question = _question;
        var answer = result.Index switch
        {
            AllowIndex => WebAccessAnswer.Allowed,
            DenyIndex => WebAccessAnswer.Denied,
            _ => WebAccessAnswer.Ignored,
        };
        // only a live Allow counts, completing on that index early is a dismissal
        if (answer == WebAccessAnswer.Allowed && !_allowReady)
            answer = WebAccessAnswer.Ignored;

        _question = null;
        _request = null;
        _allowButton = null;
        _allowReady = false;
        question?.Answer(answer);
        ScheduleDashClose();
    }

    // host can only close its top dialog, this one is top since its scrim eats every press
    private void TakeDown()
    {
        var request = _request;
        var host = _host;
        _question = null;
        _request = null;
        _allowButton = null;
        _allowReady = false;
        if (request != null && host != null && !host.IsDestroyed && ReferenceEquals(host.Current, request))
            host.Complete(-1);
    }

    private void Hook(ModalHost host)
    {
        if (ReferenceEquals(_host, host))
            return;
        if (_host != null)
            _host.Closed -= OnHostClosed;
        _host = host;
        host.Closed += OnHostClosed;
    }

    // host rebuilds this dialog with fresh buttons when one above closes so gate at once, not next update
    private void OnHostClosed(ModalHost host, Slot? invoker)
    {
        if (_request != null && ReferenceEquals(host.Current, _request))
            Gate(restart: true);
    }

    // next question arrives via a queued post, so wait a couple of updates before closing or the dash flickers
    // between questions
    private void ScheduleDashClose()
    {
        if (!_closeDash)
            return;
        World?.RunInUpdates(2, () =>
        {
            if (IsDestroyed || _question != null || !_closeDash)
                return;
            _closeDash = false;
            var dash = UserspaceDashboard.LocalInstance;
            if (dash != null && !dash.IsDestroyed && ReferenceEquals(dash.World, World))
                dash.Close();
        });
    }

    // target first, then the client's line for what allowing means. world text goes last and marked so it can't pass
    // as client text -xlinka
    private static LocaleText MessageFor(WebAccessQuestion question)
    {
        string asker = Clip(question.AskerName, UnknownAuthor);
        string world = Clip(question.WorldName, UnnamedWorld);
        string shown = question.Target.Shown;
        bool web = question.Scope == AccessScope.Web;
        bool local = web && WebAddressFilter.IsLocalHost(question.Host);
        if (question.StatedReason.Length > 0)
        {
            string stated = question.StatedReason.Length <= StatedLength
                ? question.StatedReason
                : question.StatedReason.Substring(0, StatedLength - 3) + "...";
            if (question.Scope.PerWorld)
            {
                return question.Target.IsSessionOnly
                    ? "WebAccess.Prompt.MessageSessionStated".AsLocale("{0}\n{1}\nThe world says: {2}\nOnly for {3}, until you leave it. Not remembered: it has to ask again next time.\nAsked by {4}",
                        shown, question.Reason, stated, world, asker)
                    : "WebAccess.Prompt.MessageWorldStated".AsLocale("{0}\n{1}\nThe world says: {2}\nOnly for {3}. Any other world has to ask again.\nAsked by {4}",
                        shown, question.Reason, stated, world, asker);
            }
            return local
                ? "WebAccess.Prompt.MessageLocalStated".AsLocale("{0}\nOn this computer or your local network.\n{1}\nThe world says: {2}\nAsked by {3}, in {4}",
                    shown, question.Reason, stated, asker, world)
                : "WebAccess.Prompt.MessageStated".AsLocale("{0}\n{1}\nThe world says: {2}\nAsked by {3}, in {4}",
                    shown, question.Reason, stated, asker, world);
        }
        if (question.Scope.PerWorld)
        {
            return question.Target.IsSessionOnly
                ? "WebAccess.Prompt.MessageSession".AsLocale("{0}\n{1}\nOnly for {2}, until you leave it. Not remembered: it has to ask again next time.\nAsked by {3}",
                    shown, question.Reason, world, asker)
                : "WebAccess.Prompt.MessageWorld".AsLocale("{0}\n{1}\nOnly for {2}. Any other world has to ask again.\nAsked by {3}",
                    shown, question.Reason, world, asker);
        }
        if (!web)
            return "WebAccess.Prompt.MessageAsked".AsLocale("{0}\n{1}\nAsked by {2}, in {3}", shown, question.Reason, asker, world);
        return local
            ? "WebAccess.Prompt.MessageLocal".AsLocale("{0}\nOn this computer or your local network.\n{1}\nScript by {2}, in {3}", shown, question.Reason, asker, world)
            : "WebAccess.Prompt.Message".AsLocale("{0}\n{1}\nScript by {2}, in {3}", shown, question.Reason, asker, world);
    }

    private static string Clip(string text, in LocaleText fallback)
    {
        if (string.IsNullOrWhiteSpace(text))
            return fallback.Resolve();
        return text.Length <= NameLength ? text : text.Substring(0, NameLength - 3) + "...";
    }
}
