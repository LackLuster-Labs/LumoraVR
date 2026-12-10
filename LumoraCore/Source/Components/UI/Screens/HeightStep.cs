// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core.Input;

namespace Lumora.Core.Components.UI;

// separate from the dash canvas so it can open the dash while that canvas is inactive - xlinka
[ComponentCategory("Hidden")]
[UserspaceOnly]
public sealed class HeightStep : Component
{
    // seconds before a dialog closed unanswered, screen shut under it, comes back
    private const float RetrySeconds = 5f;
    private const float SavedSignInCheckSeconds = 1f;

    private ModalRequest? _question;
    private ModalRequest? _modeQuestion;
    private ModalHost? _host;
    private bool _closeDash;
    private float _quiet;
    private float _retryIn;
    private bool _savedSignIn;
    private float _savedCheckIn;

    public ModalRequest? Question => _question;

    // the menu question, right after the height one for someone who got that
    public ModalRequest? ModeQuestion => _modeQuestion;

    // no window this run, a dash opened for it would stay open
    public static bool NobodyToAsk { get; set; }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (NobodyToAsk)
            return;
        if (_question != null)
        {
            Watch();
            return;
        }
        if (_modeQuestion != null)
        {
            WatchMode();
            return;
        }
        if (_retryIn > 0f)
        {
            _retryIn -= delta;
            return;
        }
        if (EngineSettings.HeightAsked)
        {
            AskModeWhenFree();
            return;
        }

        var facts = Gather(delta);
        switch (HeightStepRules.Next(in facts))
        {
            case HeightStepNext.Settled:
                EngineSettings.HeightAsked = true;
                break;
            case HeightStepNext.Ask:
                Present();
                break;
        }
    }

    private HeightStepFacts Gather(float delta)
    {
        var engine = Engine.Current;
        bool signedIn = engine?.CDNClient?.IsAuthenticated == true;

        _savedCheckIn -= delta;
        if (!signedIn && _savedCheckIn <= 0f)
        {
            _savedCheckIn = SavedSignInCheckSeconds;
            _savedSignIn = AccountWidgetPreset.HasSavedSignIn;
        }

        var dash = UserspaceDashboard.LocalInstance;
        var dashboard = dash?.Dashboard;
        var host = dashboard?.Slot.GetComponent<ModalHost>();
        var manager = engine?.WorldManager;
        var focused = manager?.FocusedWorld;
        bool busy = dashboard == null
            || focused == null || focused.IsUserspace || focused.IsDestroyed
            || manager!.AnyWorldLoading() || engine!.WorldLoadingService?.IsLoading == true
            || TextInput.Focused != null
            || host is { IsOpen: true }
            || dashboard.TopBar?.Account?.DialogOpen == true;

        if (!signedIn && !_savedSignIn && !busy)
            _quiet += delta;

        return new HeightStepFacts
        {
            Asked = EngineSettings.HeightAsked,
            Height = EngineSettings.UserHeight,
            SignedIn = signedIn,
            AccountAnswered = AccountSettings.Answered,
            SavedSignIn = _savedSignIn,
            Busy = busy,
            QuietSeconds = _quiet,
        };
    }

    private void Present()
    {
        var dash = UserspaceDashboard.LocalInstance;
        var dashboard = dash?.Dashboard;
        if (dash == null || dashboard == null)
            return;
        bool opened = !dash.IsOpen.Value;
        if (opened)
            dash.Open();
        _host = ModalHost.For(dashboard.Slot);
        _closeDash = opened;
        // this person is new to the height question, so the menu one follows it
        EngineSettings.UiModeDue = true;
        ModalRequest? request = null;
        request = HeightPanel.Open(dashboard.Slot, firstRun: true, measureAtOnce: false, result => OnAnswered(request, result));
        _question = request;
        if (request == null)
            CloseDashAfterQuestion();
    }

    // the account can answer while the question is up, and the user closing the dash takes over from here
    private void Watch()
    {
        var dash = UserspaceDashboard.LocalInstance;
        if (dash != null && !dash.IsDestroyed && !dash.IsOpen.Value)
            _closeDash = false;

        bool answered = EngineSettings.HeightAsked || !BodyHeight.IsDefault(EngineSettings.UserHeight);
        if (answered && _host != null && !_host.IsDestroyed && ReferenceEquals(_host.Current, _question))
            _host.Complete(-1);
    }

    private void OnAnswered(ModalRequest? request, ModalResult result)
    {
        if (request != null && !ReferenceEquals(request, _question))
            return;
        _question = null;
        if (result.Index < 0)
        {
            _retryIn = RetrySeconds;
            CloseDashAfterQuestion();
            return;
        }
        if (EngineSettings.UiModeDue && PresentMode())
            return;
        CloseDashAfterQuestion();
    }

    private void AskModeWhenFree()
    {
        if (!EngineSettings.UiModeDue)
            return;
        var dashboard = UserspaceDashboard.LocalInstance?.Dashboard;
        var host = dashboard?.Slot.GetComponent<ModalHost>();
        var engine = Engine.Current;
        var manager = engine?.WorldManager;
        var focused = manager?.FocusedWorld;
        bool busy = dashboard == null
            || focused == null || focused.IsUserspace || focused.IsDestroyed
            || manager!.AnyWorldLoading() || engine!.WorldLoadingService?.IsLoading == true
            || TextInput.Focused != null
            || host is { IsOpen: true }
            || dashboard.TopBar?.Account?.DialogOpen == true;
        var facts = new UiModeStepFacts { Due = EngineSettings.UiModeDue, HeightAsked = EngineSettings.HeightAsked, Busy = busy };
        if (UiModeStepRules.Next(in facts) == UiModeStepNext.Ask)
        {
            var dash = UserspaceDashboard.LocalInstance;
            bool opened = dash != null && !dash.IsOpen.Value;
            if (opened)
                dash!.Open();
            _closeDash = opened;
            if (!PresentMode())
                CloseDashAfterQuestion();
        }
    }

    // the dash stays open from the height question into this one
    private bool PresentMode()
    {
        var dashboard = UserspaceDashboard.LocalInstance?.Dashboard;
        if (dashboard == null)
            return false;
        _host = ModalHost.For(dashboard.Slot);
        ModalRequest? request = null;
        request = UiModePanel.Open(dashboard.Slot, result => OnModeAnswered(request, result));
        _modeQuestion = request;
        return request != null;
    }

    private void WatchMode()
    {
        var dash = UserspaceDashboard.LocalInstance;
        if (dash != null && !dash.IsDestroyed && !dash.IsOpen.Value)
            _closeDash = false;
        // picked on another machine, the account brought it here
        if (!EngineSettings.UiModeDue && _host != null && !_host.IsDestroyed && ReferenceEquals(_host.Current, _modeQuestion))
            _host.Complete(-1);
    }

    private void OnModeAnswered(ModalRequest? request, ModalResult result)
    {
        if (request != null && !ReferenceEquals(request, _modeQuestion))
            return;
        _modeQuestion = null;
        if (result.Index < 0 && EngineSettings.UiModeDue)
            _retryIn = RetrySeconds;
        CloseDashAfterQuestion();
    }

    // re-close only if the dash was closed before the question opened it
    private void CloseDashAfterQuestion()
    {
        if (!_closeDash)
            return;
        _closeDash = false;
        World?.RunInUpdates(2, () =>
        {
            var dash = UserspaceDashboard.LocalInstance;
            if (!IsDestroyed && dash != null && !dash.IsDestroyed && ReferenceEquals(dash.World, World))
                dash.Close();
        });
    }

    public override void OnDestroy()
    {
        _question = null;
        _modeQuestion = null;
        _host = null;
        base.OnDestroy();
    }
}
