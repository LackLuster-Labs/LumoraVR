// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Lumora.Core.Networking.Session;

namespace Lumora.Core.Components.UI;

// every answer but Deny dead for 3 s so an in-flight click can't land, and it looks dead or people keep clicking it.
// the card after a yes waits a second before it takes a press, else the click right behind the yes lands on Take it
// back sitting where Allow for this session was and takes the yes straight back. only an option closes the question,
// a stray press beside it or a screen switch leaves it up. closing without a choice counts as unanswered -xlinka
[ComponentCategory("Hidden")]
public sealed class EditConsentPrompt : Component
{
    public const float AllowDelay = 3f;
    public const float FollowUpDelay = 1f;

    private const int DenyIndex = 0;
    private const int ViewOnlyIndex = 1;
    private const int AllowIndex = 2;
    private const int RememberIndex = 3;
    private const int TakeBackIndex = 0;
    private const int NameLength = 48;

    private enum Given
    {
        Edit,
        Remembered,
        Look,
    }

    private readonly List<EditConsentAsk> _queue = new();
    private EditConsentAsk? _current;
    private ModalRequest? _request;
    private bool _followUp;
    private Given _given;
    private ModalHost? _host;
    private Button? _armed;
    private bool _ready;
    private double _readyAt;
    private ulong _lastUpdate;
    private bool _closeDash;

    public EditConsentAsk? Current => _current;

    // the card after a yes or a view only, with Take it back on it
    public bool ShowsFollowUp => _current != null && _followUp;

    public bool AllowReady => _current != null && !_followUp && _ready;

    public int Waiting => _queue.Count;

    public static EditConsentPrompt? For(Dashboard? dashboard)
    {
        if (dashboard == null || dashboard.IsDestroyed || dashboard.Slot == null || dashboard.Slot.IsDestroyed)
            return null;
        return dashboard.Slot.GetComponent<EditConsentPrompt>() ?? dashboard.Slot.AttachComponent<EditConsentPrompt>();
    }

    public void Enqueue(EditConsentAsk ask)
    {
        if (ask == null || (_current != null && ask.Is(_current.World, _current.Asker)))
            return;
        foreach (var queued in _queue)
        {
            if (ask.Is(queued.World, queued.Asker))
                return;
        }
        _queue.Add(ask);
        if (_request == null)
            Next();
    }

    public void Withdraw(World world, User asker)
    {
        _queue.RemoveAll(a => a.Is(world, asker));
        if (_current == null || _followUp || !_current.Is(world, asker))
            return;
        TakeDown();
        Next();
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
        var current = _current;
        bool asking = current != null && !_followUp;
        _current = null;
        _request = null;
        _armed = null;
        if (asking)
            Post(current!, world => SessionEditConsent.Unanswered(world, current!.Asker));
        foreach (var queued in _queue)
            Post(queued, world => SessionEditConsent.Unanswered(world, queued.Asker));
        _queue.Clear();
        base.OnDestroy();
    }

    private void Next()
    {
        while (_queue.Count > 0)
        {
            var ask = _queue[0];
            _queue.RemoveAt(0);
            if (ask.Asker.IsDestroyed || ask.World.IsDestroyed || ask.World.IsDisposed)
                continue;
            if (Present(ask))
                return;
        }
        ScheduleDashClose();
    }

    private bool Present(EditConsentAsk ask)
    {
        var host = ModalHost.For(Slot);
        if (host == null)
        {
            Post(ask, world => SessionEditConsent.Unanswered(world, ask.Asker));
            return false;
        }
        Hook(host);

        var dash = UserspaceDashboard.LocalInstance;
        if (dash != null && !dash.IsDestroyed && !dash.IsOpen.Value)
        {
            dash.Open();
            _closeDash = true;
        }

        string name = Clip(ask.Name);
        var request = new ModalRequest
        {
            Title = EditConsentLocale.PromptTitle(name),
            Message = EditConsentLocale.PromptMessage(name, Clip(ask.WorldName)),
            // two paragraphs, four or five lines even on the wider card
            ExtraMessageHeight = 40f,
            Invoker = Slot,
            CancelIndex = -1,
            DefaultIndex = -1,
            DismissOnScrim = false,
            StaysUntilChosen = true,
            FitOptions = true,
        };
        request.AddOption(EditConsentLocale.Deny);
        request.AddOption(EditConsentLocale.ViewOnly);
        request.AddOption(EditConsentLocale.Allow, ModalOptionStyle.Accent);
        if (RememberedEditConsent.CanRemember(ask.World, ask.Asker))
            request.AddOption(EditConsentLocale.Remember);
        request.Completed = result => OnCompleted(request, result);

        _current = ask;
        _request = request;
        _followUp = false;
        _ready = false;
        if (!host.Open(request))
        {
            _current = null;
            _request = null;
            Post(ask, world => SessionEditConsent.Unanswered(world, ask.Asker));
            return false;
        }
        Gate(restart: true);
        return true;
    }

    private bool PresentFollowUp(EditConsentAsk ask, Given given)
    {
        var host = _host;
        if (host == null || host.IsDestroyed)
            return false;
        string name = Clip(ask.Name);
        var request = new ModalRequest
        {
            Title = given == Given.Look ? EditConsentLocale.LookGrantedTitle(name) : EditConsentLocale.GrantedTitle(name),
            Message = given switch
            {
                Given.Look => EditConsentLocale.LookGrantedMessage,
                Given.Remembered => EditConsentLocale.RememberedMessage,
                _ => EditConsentLocale.GrantedMessage,
            },
            Invoker = Slot,
            CancelIndex = 1,
            DefaultIndex = 1,
            DismissOnScrim = true,
        };
        request.AddOption(EditConsentLocale.TakeBack, ModalOptionStyle.Destructive);
        request.AddOption(EditConsentLocale.Ok, ModalOptionStyle.Accent);
        request.Completed = result => OnCompleted(request, result);

        _current = ask;
        _request = request;
        _followUp = true;
        _given = given;
        _ready = false;
        if (host.Open(request))
        {
            Gate(restart: true);
            return true;
        }
        _current = null;
        _request = null;
        _followUp = false;
        return false;
    }

    private void OnCompleted(ModalRequest request, ModalResult result)
    {
        if (!ReferenceEquals(_request, request) || _current == null)
            return;
        var ask = _current;
        bool followUp = _followUp;
        bool ready = _ready;
        var given = _given;
        _current = null;
        _request = null;
        _armed = null;
        _ready = false;
        _followUp = false;

        if (followUp)
        {
            // a dismiss or a press before the card armed keeps the answer
            if (result.Index == TakeBackIndex && ready)
                Post(ask, world =>
                {
                    if (given == Given.Look)
                        SessionEditConsent.StopLook(world, ask.Asker);
                    else
                        SessionEditConsent.Revoke(world, ask.Asker);
                });
            Next();
            return;
        }

        // only a live answer counts, early completion on its index isnt a response
        bool remember = result.Index == RememberIndex && RememberedEditConsent.CanRemember(ask.World, ask.Asker);
        if (ready && (result.Index == AllowIndex || remember))
        {
            Post(ask, world => SessionEditConsent.Answer(world, ask.Asker, allow: true, remember: remember));
            if (!PresentFollowUp(ask, remember ? Given.Remembered : Given.Edit))
                Next();
            return;
        }
        if (ready && result.Index == ViewOnlyIndex)
        {
            Post(ask, world => SessionEditConsent.GrantLook(world, ask.Asker));
            if (!PresentFollowUp(ask, Given.Look))
                Next();
            return;
        }
        if (result.Index == DenyIndex)
            Post(ask, world => SessionEditConsent.Answer(world, ask.Asker, allow: false));
        else
            Post(ask, world => SessionEditConsent.Unanswered(world, ask.Asker));
        Next();
    }

    // answers go live after their delay on screen, the question's past Deny and every one on the card after. a new
    // button instance = card rebuilt, an update gap = dash was closed and nothing was visible, both start it again
    private void Gate(bool restart)
    {
        var host = _host;
        if (_request == null || host == null || host.IsDestroyed || !ReferenceEquals(host.Current, _request))
            return;
        var buttons = host.OptionButtons;
        int first = _followUp ? 0 : ViewOnlyIndex;
        if (buttons.Count <= first)
            return;
        var key = buttons[first];
        if (key == null || key.IsDestroyed)
            return;

        var time = World.Time;
        if (restart || !ReferenceEquals(key, _armed) || time.UpdateIndex > _lastUpdate + 1)
        {
            _armed = key;
            _readyAt = time.TotalTime + (_followUp ? FollowUpDelay : AllowDelay);
        }
        _lastUpdate = time.UpdateIndex;
        _ready = time.TotalTime >= _readyAt;
        for (int i = first; i < buttons.Count; i++)
        {
            if (buttons[i] is not { IsDestroyed: false } button)
                continue;
            bool live = _ready && (_followUp || i != RememberIndex
                || _current != null && RememberedEditConsent.CanRemember(_current.World, _current.Asker));
            if (button.Interactable.Value != live)
                button.Interactable.Value = live;
        }
    }

    private void TakeDown()
    {
        var request = _request;
        var host = _host;
        _current = null;
        _request = null;
        _armed = null;
        _ready = false;
        _followUp = false;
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

    // card stacked above closed and the host rebuilt this one with fresh buttons so gate again
    private void OnHostClosed(ModalHost host, Slot? invoker)
    {
        if (_request != null && ReferenceEquals(host.Current, _request))
            Gate(restart: true);
    }

    private void ScheduleDashClose()
    {
        if (!_closeDash)
            return;
        World?.RunInUpdates(2, () =>
        {
            if (IsDestroyed || _current != null || _queue.Count > 0 || !_closeDash)
                return;
            _closeDash = false;
            var dash = UserspaceDashboard.LocalInstance;
            if (dash != null && !dash.IsDestroyed && ReferenceEquals(dash.World, World))
                dash.Close();
        });
    }

    // response runs in the requesting session world, on its own update
    private static void Post(EditConsentAsk ask, Action<World> act)
    {
        var world = ask.World;
        if (world == null || world.IsDestroyed || world.IsDisposed)
            return;
        world.RunSynchronously(() =>
        {
            if (!world.IsDestroyed && !world.IsDisposed)
                act(world);
        });
    }

    private static string Clip(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return "?";
        return text.Length <= NameLength ? text : text.Substring(0, NameLength - 3) + "...";
    }
}
