// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core.Feedback;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI.Feedback;

// asks once per start after a run that didn't close cleanly, when nothing else is on screen and someone is signed in
// to send it. not now and closing it both mean no till the next start
[ComponentCategory("Hidden")]
[UserspaceOnly]
public sealed class FeedbackCrashPrompt : Component
{
    private const int ReportIndex = 1;

    private bool _done;
    private bool _closeDash;
    private ModalRequest? _question;

    public ModalRequest? Question => _question;

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (_done || _question != null || HeightStep.NobodyToAsk)
            return;
        // known a moment after the start, a clean last run means nothing to ask this time
        if (!FeedbackLogs.LastRunKnown)
            return;
        if (!FeedbackLogs.LastRunUnclean)
        {
            _done = true;
            return;
        }
        if (Busy(out var dash, out var dashboard))
            return;
        _done = true;
        _closeDash = !dash.IsOpen.Value;
        if (_closeDash)
            dash.Open();
        var request = new ModalRequest
        {
            Title = FeedbackLocale.CrashTitle,
            Message = FeedbackLocale.CrashMessage,
            Invoker = dashboard.Slot,
            CancelIndex = 0,
            Completed = Answered,
        };
        request.AddOption(FeedbackLocale.CrashNotNow);
        request.AddOption(FeedbackLocale.CrashReport, ModalOptionStyle.Accent);
        if (ModalHost.For(dashboard.Slot)?.Open(request) == true)
            _question = request;
        else
            CloseDash();
    }

    // the same quiet moment the first run questions wait for, and after them
    private bool Busy(out UserspaceDashboard dash, out Dashboard dashboard)
    {
        dash = UserspaceDashboard.LocalInstance!;
        dashboard = dash?.Dashboard!;
        var engine = Engine.Current;
        var manager = engine?.WorldManager;
        var focused = manager?.FocusedWorld;
        var steps = Slot.Parent?.GetComponentInChildren<HeightStep>();
        return dash == null || dashboard == null
            || engine?.CDNClient?.IsAuthenticated != true
            || !EngineSettings.HeightAsked || EngineSettings.UiModeDue || steps?.Question != null || steps?.ModeQuestion != null
            || focused == null || focused.IsUserspace || focused.IsDestroyed
            || manager!.AnyWorldLoading() || engine!.WorldLoadingService?.IsLoading == true
            || TextInput.Focused != null
            || dashboard.Slot.GetComponent<ModalHost>() is { IsOpen: true }
            || dashboard.TopBar?.Account?.DialogOpen == true;
    }

    private void Answered(ModalResult result)
    {
        _question = null;
        if (result.Index == ReportIndex)
        {
            FeedbackPanel.Open(FeedbackKinds.Bug, afterCrash: true);
            _closeDash = true;
        }
        CloseDash();
    }

    private void CloseDash()
    {
        if (!_closeDash)
            return;
        _closeDash = false;
        World?.RunInUpdates(2, () =>
        {
            var dash = UserspaceDashboard.LocalInstance;
            if (!IsDestroyed && dash != null && !dash.IsDestroyed)
                dash.Close();
        });
    }

    public override void OnDestroy()
    {
        _question = null;
        base.OnDestroy();
    }
}
