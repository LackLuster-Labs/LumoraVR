// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core.Assets;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Math;
using Lumora.Script;
using UIButton = Helio.UI.Button;

namespace Lumora.Core.Components.Audio;

// remove legacy single-press bindings on load or each press plays twice
// Player keeps restart behaviour while clip lists allow overlapping playback - xlinka
[ComponentCategory("Audio")]
public sealed class ButtonAudioClipPlayer : Component, IPressReceiver
{
    public readonly SyncRef<AudioClipPlayer> Player;

    // empty = presses on this slot
    public readonly SyncRef<UIButton> Button;

    public readonly SyncAssetList<AudioClip> PressClips;
    public readonly SyncAssetList<AudioClip> ReleaseClips;
    public readonly SyncAssetList<AudioClip> HoverClips;

    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> MinVolume;
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> MaxVolume;

    // a multiple of the clip's own rate, pitch moves with it
    [Range(0.1f, 3f, "0.00")]
    public readonly Sync<float> MinSpeed;
    [Range(0.1f, 3f, "0.00")]
    public readonly Sync<float> MaxSpeed;

    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> MinDistance;
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> MaxDistance;

    // only the presser's machine hears it
    public readonly Sync<bool> LocalOnly;

    private UIButton? _followed;
    private UIButton? _watched;
    private readonly Random _random = new();

    public ButtonAudioClipPlayer()
    {
        Player = new SyncRef<AudioClipPlayer>(this);
        Button = new SyncRef<UIButton>(this);
        PressClips = new SyncAssetList<AudioClip>(this);
        ReleaseClips = new SyncAssetList<AudioClip>(this);
        HoverClips = new SyncAssetList<AudioClip>(this);
        MinVolume = new Sync<float>(this, 1f);
        MaxVolume = new Sync<float>(this, 1f);
        MinSpeed = new Sync<float>(this, 1f);
        MaxSpeed = new Sync<float>(this, 1f);
        MinDistance = new Sync<float>(this, 1f);
        MaxDistance = new Sync<float>(this, 500f);
        LocalOnly = new Sync<bool>(this, false);
    }

    public override void OnStart()
    {
        base.OnStart();
        LetGoOfClaim();
        Follow();
    }

    public override void OnChanges()
    {
        base.OnChanges();
        Follow();
    }

    public override void OnDestroy()
    {
        Unfollow();
        Unwatch();
        base.OnDestroy();
    }

    // a panel button plays its own press sound as it goes down, this is for a physical control
    public void OnPressed(in PressEvent press)
    {
        PlayFromStart();
        if (_watched == null)
            PlayOne(PressClips, press.Point);
    }

    // kept so a press action saved pointing here still resolves
    [SyncMethod]
    public void OnButtonPressed(UIButton button, UIInteractionContext context) => PlayFromStart();

    [SyncMethod]
    public void PlayFromStart()
    {
        var player = Player.Target;
        if (player == null || player.IsDestroyed)
            return;
        player.Play();
    }

    public Slot? PlayOne(SyncAssetList<AudioClip> clips, float3 point)
    {
        if (IsDestroyed || !Enabled.Value || Slot == null || clips.Count == 0)
            return null;
        var clip = clips[_random.Next(clips.Count)];
        if (clip is not Component { IsDestroyed: false })
            return null;
        if (!float.IsFinite(point.x) || !float.IsFinite(point.y) || !float.IsFinite(point.z))
            point = Slot.GlobalPosition;
        float volume = Between(MinVolume.Value, MaxVolume.Value, 0f, 1f);
        float speed = Between(MinSpeed.Value, MaxSpeed.Value, 0.01f, 16f);
        float near = Sanitize(MinDistance.Value, 1f);
        float far = Sanitize(MaxDistance.Value, 500f);
        bool local = LocalOnly.Value;
        try
        {
            return OneShotBuilder.Play(Slot, clip, point, volume, speed, near, far, local, "Button Sound");
        }
        catch (UnauthorizedAccessException) when (!local)
        {
            // not allowed to put anything here so play it local, the presser still hears it
            return OneShotBuilder.Play(Slot, clip, point, volume, speed, near, far, localOnly: true, "Button Sound");
        }
    }

    private float Between(float a, float b, float min, float max)
    {
        a = float.IsFinite(a) ? System.Math.Clamp(a, min, max) : min;
        b = float.IsFinite(b) ? System.Math.Clamp(b, min, max) : a;
        if (b < a)
            (a, b) = (b, a);
        return a + (b - a) * (float)_random.NextDouble();
    }

    private static float Sanitize(float value, float fallback) => float.IsFinite(value) && value >= 0f ? value : fallback;

    private void HandleSubmitted(UIInteractionContext context) => PlayFromStart();

    private void HandlePressed(UIInteractionContext context) => PlayOne(PressClips, context.WorldPoint);

    private void HandleReleased(UIInteractionContext context) => PlayOne(ReleaseClips, context.WorldPoint);

    private void HandleHovered(UIInteractionContext context) => PlayOne(HoverClips, context.WorldPoint);

    private void Follow()
    {
        var target = Button.Target;
        if (target is { IsDestroyed: true })
            target = null;
        Watch(target ?? Slot?.GetComponent<UIButton>());

        var button = target;
        if (button != null && ReferenceEquals(button.Slot, Slot))
            button = null;
        if (ReferenceEquals(button, _followed))
            return;

        Unfollow();
        if (button == null)
            return;
        _followed = button;
        button.Submitted += HandleSubmitted;
    }

    private void Unfollow()
    {
        var button = _followed;
        _followed = null;
        if (button != null && !button.IsDestroyed)
            button.Submitted -= HandleSubmitted;
    }

    private void Watch(UIButton? button)
    {
        if (ReferenceEquals(button, _watched))
            return;
        Unwatch();
        if (button == null || button.IsDestroyed)
            return;
        _watched = button;
        button.Pressed += HandlePressed;
        button.Released += HandleReleased;
        button.HoverEntered += HandleHovered;
    }

    private void Unwatch()
    {
        var button = _watched;
        _watched = null;
        if (button == null || button.IsDestroyed)
            return;
        button.Pressed -= HandlePressed;
        button.Released -= HandleReleased;
        button.HoverEntered -= HandleHovered;
    }

    private void LetGoOfClaim()
    {
        if (World?.IsAuthority != true)
            return;
        Release(Button.Target);
        Release(Slot?.GetComponent<UIButton>());

        void Release(UIButton? button)
        {
            if (button is { IsDestroyed: false } && button.PressAction.Target is { } action && ReferenceEquals(action.Target, this))
                button.PressAction.Clear();
        }
    }
}
