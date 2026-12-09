// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core.Media;

namespace Lumora.Core.Components.Media;

[ComponentCategory("Media")]
public sealed class PressPlayback : Component
{
    [OldName("Playback")]
    public readonly SyncRef<Component> Player;
    [OldName("OnPress")]
    public readonly Sync<PlaybackAction> PressAction;
    [OldName("OnRelease")]
    public readonly Sync<PlaybackAction> ReleaseAction;
    [OldName("OnHover")]
    public readonly Sync<PlaybackAction> HoverAction;
    [OldName("OnLeave")]
    public readonly Sync<PlaybackAction> LeaveAction;

    private PointerElement? _bound;

    public IPlayable? Target => Player.Target as IPlayable;

    public PressPlayback()
    {
        Player = new SyncRef<Component>(this);
        PressAction = new Sync<PlaybackAction>(this, PlaybackAction.PauseOrResume);
        ReleaseAction = new Sync<PlaybackAction>(this, PlaybackAction.None);
        HoverAction = new Sync<PlaybackAction>(this, PlaybackAction.None);
        LeaveAction = new Sync<PlaybackAction>(this, PlaybackAction.None);
    }

    public override void OnStart()
    {
        base.OnStart();
        Bind();
    }

    public override void OnChanges()
    {
        base.OnChanges();
        Bind();
    }

    public override void OnDestroy()
    {
        Unbind();
        base.OnDestroy();
    }

    private void Bind()
    {
        var element = Slot?.GetComponent<PointerElement>();
        if (ReferenceEquals(element, _bound))
            return;

        Unbind();
        if (element == null || element.IsDestroyed)
            return;

        _bound = element;
        element.Pressed += HandlePress;
        element.Released += HandleRelease;
        element.HoverEntered += HandleHover;
        element.HoverExited += HandleLeave;
    }

    private void Unbind()
    {
        if (_bound == null)
            return;
        _bound.Pressed -= HandlePress;
        _bound.Released -= HandleRelease;
        _bound.HoverEntered -= HandleHover;
        _bound.HoverExited -= HandleLeave;
        _bound = null;
    }

    private void HandlePress(UIInteractionContext context) => Run(PressAction.Value);
    private void HandleRelease(UIInteractionContext context) => Run(ReleaseAction.Value);
    private void HandleHover(UIInteractionContext context) => Run(HoverAction.Value);
    private void HandleLeave(UIInteractionContext context) => Run(LeaveAction.Value);

    public void Run(PlaybackAction action)
    {
        var target = Target;
        if (target == null)
            return;

        switch (action)
        {
            case PlaybackAction.Play:
                target.Play();
                break;
            case PlaybackAction.Resume:
                target.Resume();
                break;
            case PlaybackAction.Pause:
                target.Pause();
                break;
            case PlaybackAction.Stop:
                target.Stop();
                break;
            case PlaybackAction.PauseOrResume:
                if (target.IsPlaying)
                    target.Pause();
                else
                    target.Resume();
                break;
            case PlaybackAction.PlayOrStop:
                if (target.IsPlaying)
                    target.Stop();
                else
                    target.Play();
                break;
            case PlaybackAction.ToggleLoop:
                target.Loop = !target.Loop;
                break;
            case PlaybackAction.EnableLoop:
                target.Loop = true;
                break;
            case PlaybackAction.DisableLoop:
                target.Loop = false;
                break;
        }
    }
}
