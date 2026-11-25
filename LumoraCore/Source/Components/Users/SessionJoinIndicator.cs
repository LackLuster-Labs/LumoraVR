// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Networking.Session;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components;

[ComponentCategory("Network")]
public class SessionJoinIndicator : Component
{
    public World TargetWorld { get; set; } = null!;

    public SessionSyncManager SessionSync { get; set; } = null!;

    public readonly SyncRef<Slot> Visual;
    public readonly SyncRef<TextRenderer> StatusText;
    public readonly SyncRef<TextRenderer> ProgressText;

    private float _disappearThreshold = 0f;

    private float _lastProgress = 0f;
    private string _lastStatus = "";
    private float _settleRefreshIn;
    private const float SettleRefreshSeconds = 0.25f;

    public bool Visible
    {
        get => Visual?.Target?.ActiveSelf.Value ?? false;
        set
        {
            if (Visual?.Target != null)
                Visual.Target.ActiveSelf.Value = value;
        }
    }

    public SessionJoinIndicator()
    {
        Visual = new SyncRef<Slot>(this);
        StatusText = new SyncRef<TextRenderer>(this);
        ProgressText = new SyncRef<TextRenderer>(this);
    }

    public override void OnInit()
    {
        base.OnInit();

        // build in OnInit not OnAwake, OnAwake runs inside the allocation soft-block and every allocation there spams
        // a
        // "RefID allocation during OnAwake" warning -xlinka
        Visual.Target = Slot.AddSlot("SessionJoinVisual");

        var fontProvider = Visual.Target.AttachComponent<Lumora.Core.Components.Assets.FontProvider>();
        fontProvider.URL.Value = new Uri("res://Assets/Fonts/FiraCode/FiraCode-SemiBold.ttf");

        var statusSlot = Visual.Target.AddSlot("StatusText");
        var statusRenderer = statusSlot.AttachComponent<TextRenderer>();
        Show(statusRenderer, UsersLocale.JoinJoining);
        statusRenderer.Size.Value = 0.1f;
        statusRenderer.Color.Value = color.White;
        statusRenderer.Font.Target = fontProvider;
        StatusText.Target = statusRenderer;

        var progressSlot = Visual.Target.AddSlot("ProgressText");
        progressSlot.LocalPosition.Value = new float3(0, -0.15f, 0);
        var progressRenderer = progressSlot.AttachComponent<TextRenderer>();
        Show(progressRenderer, UsersLocale.JoinConnecting);
        progressRenderer.Size.Value = 0.05f;
        progressRenderer.Color.Value = new color(0.8f, 0.8f, 0.8f, 1f);
        progressRenderer.Font.Target = fontProvider;
        ProgressText.Target = progressRenderer;

        InitializeNewSyncMembers();

        UpdatePosition();

        LumoraLogger.Debug("SessionJoinIndicator: Created visual elements");
    }

    public override void OnUpdate(float delta)
    {
        if (TargetWorld == null)
        {
            LumoraLogger.Warn("SessionJoinIndicator: TargetWorld is null, destroying indicator");
            Slot.Destroy();
            return;
        }

        if (TargetWorld.IsDestroyed)
        {
            LumoraLogger.Debug("SessionJoinIndicator: Target world destroyed, removing indicator");
            Slot.Destroy();
            return;
        }

        // running isnt joined until the world is focused, the world manager may hold focus while it settles so stay
        // up showing what its waiting on. hide on focus, or a second after the focus request went elsewhere or never came
        if (TargetWorld.State == World.WorldState.Running)
        {
            var manager = Engine.Current?.WorldManager;
            if (manager == null || manager.FocusedWorld == TargetWorld)
            {
                LumoraLogger.Debug("SessionJoinIndicator: Target world is in view, removing indicator");
                Slot.Destroy();
                return;
            }

            if (manager.PendingFocusWorld == TargetWorld)
            {
                _disappearThreshold = 0f;
                UpdateSettleProgress(delta);
            }
            else
            {
                _disappearThreshold += delta;
                if (_disappearThreshold >= 1f)
                {
                    LumoraLogger.Debug("SessionJoinIndicator: Target world is running but not wanted in view, removing indicator");
                    Slot.Destroy();
                    return;
                }
                UpdateProgress();
            }
        }
        else
        {
            _disappearThreshold = 0f;
            UpdateProgress();
        }

        UpdatePosition(delta);
    }

    private void UpdateProgress()
    {
        // the session connects just after this is created, so grab the sync manager lazily from the target world. the
        // external setter can race creation -xlinka
        if (SessionSync == null)
            SessionSync = TargetWorld?.Session?.Sync!;

        if (SessionSync == null)
            return;

        try
        {
            var progress = SessionSync.GetInitializationProgress();
            var status = SessionSync.GetInitializationStatus();

            if (System.Math.Abs(progress - _lastProgress) > 0.01f || status != _lastStatus)
            {
                _lastProgress = progress;
                _lastStatus = status;

                if (StatusText?.Target != null)
                {
                    Show(StatusText.Target, GetMainStatusText());
                }

                if (ProgressText?.Target != null)
                {
                    var progressPercent = (int)(progress * 100f);
                    LocaleText progressText = status;

                    if (progress > 0f && TargetWorld?.InitState == World.InitializationState.InitializingDataModel)
                    {
                        progressText = UsersLocale.JoinComponents(progressPercent, status);
                    }

                    Show(ProgressText.Target, progressText);
                }
            }
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"SessionJoinIndicator: Error updating progress: {ex.Message}");
        }
    }

    private void UpdateSettleProgress(float delta)
    {
        _settleRefreshIn -= delta;
        if (_settleRefreshIn > 0f)
            return;
        _settleRefreshIn = SettleRefreshSeconds;

        var waiting = TargetWorld.DescribeSettle();
        bool finishing = string.IsNullOrEmpty(waiting);
        var seen = finishing ? UsersLocale.JoinFinishing.Key! : waiting;
        if (seen == _lastStatus)
            return;
        _lastStatus = seen;

        if (StatusText?.Target != null)
            Show(StatusText.Target, UsersLocale.JoinAlmostThere);
        if (ProgressText?.Target != null)
            Show(ProgressText.Target, finishing ? UsersLocale.JoinFinishing : waiting);
    }

    private static void Show(TextRenderer renderer, in LocaleText text) => Helio.UI.LocaleTextRegistry.Bind(renderer.Text, in text);

    private LocaleText GetMainStatusText()
    {
        if (TargetWorld == null)
        {
            return UsersLocale.JoinJoining;
        }

        if (TargetWorld.State == World.WorldState.Running)
        {
            return UsersLocale.JoinReady;
        }

        return TargetWorld.InitState switch
        {
            World.InitializationState.InitializingNetwork => UsersLocale.JoinConnectingSession,
            World.InitializationState.WaitingForJoinGrant => UsersLocale.JoinPermission,
            World.InitializationState.InitializingDataModel => UsersLocale.JoinLoadingWorld,
            World.InitializationState.Finished => UsersLocale.JoinReady,
            World.InitializationState.Failed => UsersLocale.JoinFailed,
            _ => UsersLocale.JoinJoining
        };
    }

    private void UpdatePosition(float delta = 0f)
    {
        try
        {
            // head from InputInterface, LocalUser may not exist in userspace
            var inputInterface = Engine.Current?.InputInterface;
            var headDevice = inputInterface?.HeadDevice;
            if (headDevice == null || !headDevice.IsTracked)
            {
                var defaultPos = new float3(0, 1.5f, 2f);
                Slot.GlobalPosition = defaultPos;
                Slot.GlobalRotation = floatQ.LookRotation(float3.Backward, float3.Up);
                return;
            }

            var headPos = new float3(headDevice.Position.X, headDevice.Position.Y, headDevice.Position.Z);
            var headRot = new floatQ(headDevice.Rotation.X, headDevice.Rotation.Y, headDevice.Rotation.Z, headDevice.Rotation.W);

            var forward = headRot * float3.Forward;
            var targetPosition = headPos + forward * 1.5f + float3.Down * 0.3f;

            // build the yaw by hand so the readable +Z front of the text faces the viewer. floatQ.LookRotation
            // returns the bloody INVERSE rotation, yes really, see FaceLocalUser
            var toUser = headPos - targetPosition;
            toUser.y = 0;
            floatQ targetRotation;
            if (toUser.LengthSquared > 0.001f)
            {
                float yaw = MathF.Atan2(toUser.x, toUser.z);
                targetRotation = floatQ.AxisAngle(float3.Up, yaw);
            }
            else
            {
                targetRotation = floatQ.Identity;
            }

            if (delta > 0f)
            {
                var currentPos = Slot.GlobalPosition;
                var currentRot = Slot.GlobalRotation;
                Slot.GlobalPosition = float3.Lerp(currentPos, targetPosition, delta * 3f);
                Slot.GlobalRotation = floatQ.Slerp(currentRot, targetRotation, delta * 5f);
            }
            else
            {
                // first placement snaps
                Slot.GlobalPosition = targetPosition;
                Slot.GlobalRotation = targetRotation;
            }
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"SessionJoinIndicator: Error updating position: {ex.Message}");
        }
    }

    public static SessionJoinIndicator CreateIndicator(World currentWorld, World targetWorld, SessionSyncManager sessionSync)
    {
        SessionJoinIndicator indicator = null!;

        currentWorld.RunSynchronously(() =>
        {
            try
            {
                // local, the world being left has people in it and this follows only our own head
                var indicatorSlot = currentWorld.RootSlot.AddLocalSlot("SessionJoinIndicator");
                indicator = indicatorSlot.AttachComponent<SessionJoinIndicator>();
                indicator.TargetWorld = targetWorld;
                indicator.SessionSync = sessionSync;

                LumoraLogger.Debug($"SessionJoinIndicator: Created indicator in world '{currentWorld.Name}' for target '{targetWorld.Name}'");
            }
            catch (Exception ex)
            {
                LumoraLogger.Error($"SessionJoinIndicator: Error creating indicator: {ex.Message}");
            }
        });

        return indicator!;
    }

    public static void CreateIndicatorAsync(World currentWorld, World targetWorld, SessionSyncManager sessionSync, Action<SessionJoinIndicator> onCreated = null!)
    {
        if (currentWorld == null || targetWorld == null || sessionSync == null)
        {
            LumoraLogger.Warn("SessionJoinIndicator: Cannot create indicator - null parameters");
            onCreated?.Invoke(null!);
            return;
        }

        // runs on currentWorld's main thread
        currentWorld.RunSynchronously(() =>
        {
            var indicator = CreateIndicator(currentWorld, targetWorld, sessionSync);
            onCreated?.Invoke(indicator);
        });
    }

    public override void OnDestroy()
    {
        LumoraLogger.Debug("SessionJoinIndicator: Indicator destroyed");
        base.OnDestroy();
    }
}

