// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Input;
using Lumora.Core.Math;
using Lumora.Core.Physics;
using Lumora.Core.Security;
using Lumora.Script;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components.Avatar;

[ComponentCategory("Users/Avatar")]
public class AvatarAssembler : Component, IAvatarAssembler, IAvatarSocketFiller
{
    public const float DefaultHeight = 1.7f;
    public const float HeadSize = 0.2f;
    public const float HandSize = 0.08f;

    public readonly Sync<bool> SetupLocomotion = new();
    public readonly Sync<bool> SetupCollider = new();
    public readonly Sync<bool> SetupHeadOutput = new();
    public readonly Sync<bool> SetupNameplate = new();
    public readonly Sync<bool> SetupHandTools = new();
    public readonly Sync<bool> FillEmptySockets = new();

    public readonly Sync<colorHDR> DefaultTint = new();
    public readonly Sync<bool> HideHeadFromLocalUser = new();

    // offset from the tracked controller pose to the hand body node
    // hands are a separate body node from controllers so hand meshes equip at the wrist pose, not the raw controller pose
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> HandGripPositionOffset = new();
    public readonly Sync<floatQ> HandGripRotationOffset = new();

    // off = nobodys own favourite avatar goes on by itself here. true from the constructor since a world saved before
    // this field existed loads without it and has to keep favourites -xlinka
    public readonly Sync<bool> LoadFavouriteAvatars = new(true);

    // each spawning user gets one of these, weighted, from the ones that can go to them
    public readonly SyncList<WorldAvatarEntry> WorldAvatars = new();

    // copied under every user's root as they spawn, menu pins and entries included
    public readonly SyncRef<Slot> InjectIntoUsers = new();

    [NonPersistent]
    [HideInInspector]
    public readonly SyncList<WorldAvatarPick> Picks = new();

    // (user, avatarSlot)
    public event Action<User, Slot> OnAvatarSetupFinish = null!;

    // wearer side, the body a world avatar is already on its way to
    private Slot? _wearingOn;

    private const double PickWaitSeconds = 30.0;

    public override void OnAwake()
    {
        base.OnAwake();
        Picks.MarkHostOnly();
    }

    public override void OnInit()
    {
        base.OnInit();
        SetupLocomotion.Value = true;
        SetupCollider.Value = true;
        SetupHeadOutput.Value = true;
        SetupNameplate.Value = true;
        SetupHandTools.Value = true;
        FillEmptySockets.Value = true;
        DefaultTint.Value = new colorHDR(0.8f, 0.8f, 0.8f, 1f);
        HideHeadFromLocalUser.Value = true;
        HandGripPositionOffset.Value = float3.Zero;
        HandGripRotationOffset.Value = floatQ.Identity;
    }

    // IAvatarAssembler

    // hosts own avatar, scaffold + owned equipment in one pass, the host owns everything anyway
    // per peer the authority calls BuildSharedScaffold and each owning client calls BuildOwnedEquipment -xlinka
    public void BuildAvatar(UserRoot userRoot)
    {
        BuildSharedScaffold(userRoot);
        BuildOwnedEquipment(userRoot);
    }

    // host-built, replicated. hand tool rig + context menu NOT here, the OWNING peer builds those in
    // BuildOwnedEquipment so a user owns its equipment in its own byte -xlinka
    public void BuildSharedScaffold(UserRoot userRoot)
    {
        if (userRoot == null || userRoot.Slot == null)
        {
            LumoraLogger.Error("AvatarAssembler: BuildSharedScaffold called with null user root");
            return;
        }

        var user = userRoot.ActiveUser;
        var userSlot = userRoot.Slot;

        var bodyNodes = userSlot.AddSlot("Tracking Space");
        userRoot.TrackingSpaceRoot.Target = bodyNodes;
        var headSlot = BuildHeadNode(bodyNodes, user);
        BuildControllerNode(bodyNodes, user, Chirality.Left);
        BuildControllerNode(bodyNodes, user, Chirality.Right);

        userSlot.AttachComponent<TrackerSlotManager>();

        var fingerInfo = userSlot.AttachComponent<UserHandPoseInfo>();
        var fingerStream = userSlot.AttachComponent<HandPoseStreamManager>();
        fingerInfo.HandPoseSource.Target = fingerStream;

        userSlot.AttachComponent<EyeStreamManager>();
        userSlot.AttachComponent<MouthStreamManager>();

        // without this root movement only rides the permission-gated delta channel and a joined user stays fucking frozen -xlinka
        if (user != null)
        {
            var rootStreamDriver = userSlot.AttachComponent<StreamedTransform>();
            user.GetTrackingStreams(BodyNode.Root, out var rootPosStream, out var rootRotStream);
            rootStreamDriver.PositionStream.Target = rootPosStream;
            rootStreamDriver.RotationStream.Target = rootRotStream;
        }

        if (SetupCollider.Value)
        {
            var collider = userSlot.AttachComponent<CapsuleCollider>();
            collider.Type.Value = ColliderType.CharacterOnly;
            collider.Height.Value = 1.8f;
            collider.Radius.Value = 0.275f;
            collider.Offset.Value = new float3(0, 0.9f, 0);
            var characterController = userSlot.AttachComponent<CharacterController>();
            // body follows the head's ground projection so the collider stays under the player in room scale, not at
            // the root origin
            characterController.HeadSlot.Target = headSlot;
        }

        userSlot.AttachComponent<SpringPlayerColliders>();
        userSlot.AttachComponent<Lumora.Core.Components.Touch.UserContactSenders>();

        // two-grip self-scale goes with locomotion, both move the user's own body
        if (SetupLocomotion.Value)
        {
            userSlot.AttachComponent<LocomotionController>();
            userSlot.AttachComponent<SelfScaleGesture>();
        }

        if (SetupHeadOutput.Value)
            userSlot.AttachComponent<HeadOutput>();

        InjectInto(userRoot);

        var avatarSlot = userSlot.AddSlot("Avatar");
        var avatarManager = avatarSlot.AttachComponent<AvatarEquipManager>();
        avatarManager.UserRoot.Target = userRoot;
        // nameplate is built per peer by NameplateManager under a local slot, nothing replicates, so the scaffold
        // only sets the toggle
        avatarManager.AutoAddNameBadge.Value = SetupNameplate.Value;
        if (user != null)
            avatarManager.BadgeText.Value = user.UserName.Value ?? string.Empty;
        if (FillEmptySockets.Value)
        {
            avatarManager.SocketFiller.Target = this;
            avatarManager.FillEmptySockets();
        }

        if (user != null)
            PickWorldAvatar(user, userSlot);

        OnAvatarSetupFinish?.Invoke(user!, avatarSlot!);
        LumoraLogger.Debug($"AvatarAssembler: Built scaffold for '{user?.UserName?.Value ?? "(null)"}'");
    }

    // built by the OWNING peer in the owners RefID byte so the owner owns the writes
    // idempotent, safe to re-enter while the scaffold syncs in or the join-window ownership link settles -xlinka
    public void BuildOwnedEquipment(UserRoot userRoot)
    {
        if (userRoot == null || userRoot.Slot == null)
            return;

        var userSlot = userRoot.Slot;
        var bodyNodes = userSlot.FindChild("Tracking Space", recursive: false);
        if (bodyNodes == null)
            return; // scaffold not present/synced yet, caller retries

        if (SetupHandTools.Value)
        {
            var leftController = bodyNodes.FindChild("LeftController", recursive: false);
            var rightController = bodyNodes.FindChild("RightController", recursive: false);

            EnsureHandTool(leftController, Chirality.Left);
            EnsureHandTool(rightController, Chirality.Right);

            EnsureTouchProbes(leftController, userRoot, Chirality.Left);
            EnsureTouchProbes(rightController, userRoot, Chirality.Right);
        }

        // per-user radial context menu + its equip/unequip actions on avatars
        if (userSlot.FindChild("Context Menu", recursive: false) == null)
        {
            var menuSlot = userSlot.AddSlot("Context Menu");
            menuSlot.AttachComponent<UI.ContextMenuSystem>();
            menuSlot.AttachComponent<AvatarContextActions>();
            menuSlot.AttachComponent<UserContextActions>();
            menuSlot.AttachComponent<LocomotionContextActions>();
            // the mode is baked for the session, a frozen world never opens an inspector so it never gets the entry
            if (World?.AllowsWorldEditing != false)
                menuSlot.AttachComponent<InspectorContextActions>();
            menuSlot.AttachComponent<Interaction.ToolContextActions>();
            menuSlot.AttachComponent<Interaction.GrabbedObjectContextActions>();
            menuSlot.AttachComponent<Interaction.ItemRemovalContextActions>();
            menuSlot.AttachComponent<UserScaleContextActions>();
            menuSlot.AttachComponent<BodyCalibrationContextActions>();
            menuSlot.AttachComponent<HandViewfinder>();
            menuSlot.AttachComponent<UndoManager>();
            menuSlot.AttachComponent<UndoContextActions>();
        }

        WearPickWhenSettled(userRoot);
    }

    // the host chooses world content but the wearer copies it into their allocation so it remains removable - xlinka

    internal static bool IsWorldContent(Slot slot) => !slot.IsRootSlot && slot.ActiveUserRoot == null;

    // templates world pose becomes its pose on the body, as if the body stood at the worlds origin
    // never a slot under anyones root, thats a body or what it holds and it would go out to everyone -xlinka
    private void InjectInto(UserRoot userRoot)
    {
        var template = InjectIntoUsers.Target;
        if (template == null || template.IsDestroyed || World?.IsAuthority != true)
            return;
        if (!IsWorldContent(template))
        {
            LumoraLogger.Warn($"AvatarAssembler: '{template.SlotName.Value}' is not injected into users, it is under a user's root");
            return;
        }
        // a body socket in the copy registers on the body before the real ones and grabs the parts, default head
        // included, so the world ends up holding the wearers fucking head -xlinka
        if (template.GetComponentInChildren<AvatarSocket>() != null || template.GetComponentInChildren<TrackedDeviceDriver>() != null)
        {
            LumoraLogger.Warn($"AvatarAssembler: '{template.SlotName.Value}' is not injected into users, it carries a body socket");
            return;
        }
        try
        {
            var copy = template.Duplicate(userRoot.Slot);
            if (copy == null)
                return;
            copy.LocalPosition.Value = template.GlobalPosition;
            copy.LocalRotation.Value = template.GlobalRotation;
            copy.LocalScale.Value = template.GlobalScale;
            if (copy.GetComponent<WorldInjected>() == null)
                copy.AttachComponent<WorldInjected>();
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"AvatarAssembler: injecting '{template.SlotName.Value}' failed: {ex.Message}");
        }
    }

    private void PickWorldAvatar(User user, Slot body)
    {
        if (World?.IsAuthority != true)
            return;
        DropPicksOf(user);
        if (WorldAvatars.Count == 0)
            return;

        var open = new List<WorldAvatarEntry>();
        float total = 0f;
        foreach (var entry in WorldAvatars)
        {
            if (entry == null || !entry.CanGoTo(user))
                continue;
            open.Add(entry);
            total += entry.Weight.Value;
        }

        WorldAvatarEntry? picked = null;
        float roll = Random.Shared.NextSingle() * total;
        float reached = 0f;
        foreach (var entry in open)
        {
            picked = entry;
            reached += entry.Weight.Value;
            if (reached >= roll)
                break;
        }
        picked?.GiveTo(user);

        var pick = Picks.Add();
        pick.Wearer.Target = user;
        pick.Body.Target = body;
        pick.Template.Target = picked?.Template.Target!;
        pick.KeepsFavouriteOff.Value = picked?.KeepsFavouriteOff.Value ?? false;
    }

    private void DropPicksOf(User user)
    {
        for (int i = Picks.Count - 1; i >= 0; i--)
        {
            var pick = Picks[i];
            if (pick == null || ReferenceEquals(pick.Wearer.Target, user) || pick.Body.Target is not { IsDestroyed: false })
                Picks.RemoveAt(i);
        }
    }

    internal WorldAvatarPick? PickFor(Slot? body)
    {
        if (body == null)
            return null;
        foreach (var pick in Picks)
        {
            if (pick != null && ReferenceEquals(pick.Body.Target, body))
                return pick;
        }
        return null;
    }

    public override void OnUserLeft(User user)
    {
        if (user == null || World?.IsAuthority != true)
            return;
        foreach (var entry in WorldAvatars)
            entry?.Release(user);
        using (ReferenceID.IsAuthorityID ? World.DataModelPermissions?.EnterSystemBypass() : null)
            DropPicksOf(user);
    }

    // whether the local favourite can auto-equip here, the world can refuse for everyone and the world avatar given
    // to this body can keep it off
    public static bool FavouriteAllowed(World? world)
    {
        var builder = world?.RootSlot?.GetComponentInChildren<UserSpawnPoint>()?.Slot?.GetComponent<AvatarAssembler>();
        if (builder == null)
            return true;
        if (!builder.LoadFavouriteAvatars.Value)
            return false;
        return builder.PickFor(world!.LocalUser?.Root?.Slot) is not { KeepsFavouriteOff.Value: true };
    }

    private void WearPickWhenSettled(UserRoot userRoot)
    {
        var body = userRoot.Slot;
        if (body == null || ReferenceEquals(_wearingOn, body) || WorldAvatars.Count == 0)
            return;
        _wearingOn = body;
        double until = (World?.TotalTime ?? 0) + PickWaitSeconds;
        WaitThenWear(userRoot, body, until);
    }

    // the pick comes with the body from the host, a few frames apart at worst. a world that got avatars after
    // this body spawned never writes one, so the wait gives up -xlinka
    private void WaitThenWear(UserRoot root, Slot body, double until)
    {
        var world = World;
        if (world == null || IsDestroyed || root.IsDestroyed || body.IsDestroyed || !ReferenceEquals(root.ActiveUser?.Root, root))
            return;
        var pick = PickFor(body);
        if (pick == null || !HeadSettled(root))
        {
            if (world.TotalTime < until)
                world.RunOnNextUpdate(() => WaitThenWear(root, body, until));
            return;
        }
        WearPick(root, pick);
    }

    private static bool HeadSettled(UserRoot root)
        => root.HeadSlot is { IsDestroyed: false } head && root.Slot.GlobalPointToLocal(head.GlobalPosition).y > 0.01f;

    private void WearPick(UserRoot root, WorldAvatarPick pick)
    {
        var world = World;
        var template = pick.Template.Target;
        var manager = root.GetRegisteredComponent<AvatarEquipManager>();
        if (world == null || template == null || template.IsDestroyed || manager == null || manager.IsDestroyed)
            return;
        if (!IsWorldContent(template))
        {
            LumoraLogger.Warn($"AvatarAssembler: world avatar '{template.SlotName.Value}' not worn, it is under a user's root");
            return;
        }
        bool keepsFavouriteOff = pick.KeepsFavouriteOff.Value;
        // a favourite that came down first stays, unless this avatar keeps favourites off
        if (!keepsFavouriteOff && !manager.IsUsingDefaultAvatar.Value)
            return;

        Slot? copy;
        try
        {
            using (ItemSeals.Wearing())
            using (world.EnterLocalUserAllocation())
                copy = template.Duplicate(root.Slot, preserveGlobalTransform: true);
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"AvatarAssembler: copying world avatar '{template.SlotName.Value}' failed: {ex.Message}");
            return;
        }
        if (copy == null)
            return;
        // made under the user out of reach of a seal over the template, the equip cant see it so it goes on here
        ItemSeals.CarryOnto(ItemSeals.Over(template), copy);
        copy.ActiveSelf.Value = true;

        world.RunOnNextUpdate(() =>
        {
            if (copy.IsDestroyed || manager.IsDestroyed || root.IsDestroyed)
            {
                if (!copy.IsDestroyed)
                    copy.Destroy();
                return;
            }
            if (!manager.EquipAvatar(copy, replaceCurrent: true))
            {
                LumoraLogger.Warn($"AvatarAssembler: world avatar '{template.SlotName.Value}' would not go on");
                if (!copy.IsDestroyed)
                    copy.Destroy();
                return;
            }
            // still the default as far as a favourite goes, it can come down and replace this one
            if (!keepsFavouriteOff)
                manager.IsUsingDefaultAvatar.Value = true;
        });
    }

    // once per controller, skips if one is already there from a retry or the replicated rig already synced -xlinka
    private void EnsureHandTool(Slot controller, Chirality side)
    {
        if (controller == null)
            return;
        // middleman touched this -lillypk
        var parent = controller.FindChild("OffsetMiddleMan", recursive: false) ?? controller;
        if (controller.FindChild("HandTool", recursive: false) != null
            || parent.FindChild("HandTool", recursive: false) != null)
            return;

        var toolSlot = parent.AddSlot("HandTool");
        var tool = toolSlot.AttachComponent<HandTool>();
        tool.Side.Value = side;
    }

    private static void EnsureTouchProbes(Slot controller, UserRoot userRoot, Chirality side)
    {
        if (controller == null || controller.IsDestroyed)
            return;
        if (controller.FindChild(TouchProbeSlotName, recursive: false) != null)
            return;

        var parent = controller.FindChild("OffsetMiddleMan", recursive: false) ?? controller;
        if (parent.FindChild(TouchProbeSlotName, recursive: false) != null)
            return;

        var user = userRoot?.ActiveUser;
        var probeSlot = parent.AddLocalSlot(TouchProbeSlotName);
        probeSlot.Persistent.Value = false;

        var fingertip = probeSlot.AttachComponent<Touch.FingertipProbe>();
        fingertip.Hand.Value = side;
        fingertip.Finger.Value = FingerType.Index;
        if (user != null)
            fingertip.Owner.Target = user;

        var remote = probeSlot.AttachComponent<Touch.RemoteProbe>();
        remote.Hand.Value = side;
        if (user != null)
            remote.Owner.Target = user;

        // same fingertip on Helio panels, hover press release on whatever key or button it goes through, from the
        // probe tip above
        var canvasTouch = probeSlot.AttachComponent<Touch.CanvasTouchSource>();
        canvasTouch.Hand.Value = side;
        canvasTouch.HandRoot.Target = parent;
        if (user != null)
            canvasTouch.Owner.Target = user;
    }

    private const string TouchProbeSlotName = "Touch Probes";

    private Slot BuildHeadNode(Slot bodyNodes, User user)
    {
        var headSlot = bodyNodes.AddSlot("Head");
        headSlot.LocalPosition.Value = new float3(0f, DefaultHeight, 0f);

        var positioner = headSlot.AttachComponent<TrackedDeviceDriver>();
        positioner.PreferredNode.Value = BodyNode.Head;

        if (user != null)
        {
            var stream = headSlot.AttachComponent<StreamedTransform>();
            user.GetTrackingStreams(BodyNode.Head, out var posStream, out var rotStream);
            stream.PositionStream.Target = posStream;
            stream.RotationStream.Target = rotStream;
        }

        return headSlot;
    }

    private void BuildControllerNode(Slot bodyNodes, User user, Chirality side)
    {
        bool isLeft = side == Chirality.Left;
        var controllerNode = isLeft ? BodyNode.LeftController : BodyNode.RightController;
        var handNode = isLeft ? BodyNode.LeftHand : BodyNode.RightHand;

        var controller = bodyNodes.AddSlot(isLeft ? "LeftController" : "RightController");
        controller.LocalPosition.Value = new float3(isLeft ? -0.25f : 0.25f, 1.0f, 0f);
        controller.LocalRotation.Value = isLeft
            ? floatQ.Euler(MathF.PI / 2f, -MathF.PI / 2f, 0f)
            : floatQ.Euler(-MathF.PI / 2f, -MathF.PI / 2f, 0f);

        var positioner = controller.AttachComponent<TrackedDeviceDriver>();
        positioner.PreferredNode.Value = controllerNode;

        if (user != null)
        {
            var stream = controller.AttachComponent<StreamedTransform>();
            user.GetTrackingStreams(controllerNode, out var posStream, out var rotStream);
            stream.PositionStream.Target = posStream;
            stream.RotationStream.Target = rotStream;
        }

        // the hand offset lives here, between the controller and everything it used to parent: the hand
        // socket, the hand tool (grabber, holder, laser), touch probes and the body-node socket all
        // inherit it once instead of it being recomputed at each leaf. TrackedDeviceDriver writes it
        // every input frame (identity while the toggle is off) and its own streams carry it to peers,
        // the controller stream below it stays the raw device pose (see other comments mentioning
        // "middleman touched this") -lillypk
        var offsetMiddleMan = controller.AddSlot("OffsetMiddleMan");
        offsetMiddleMan.Persistent.Value = false;
        if (user != null)
        {
            var middleStream = offsetMiddleMan.AttachComponent<StreamedTransform>();
            var sideName = isLeft ? "LeftHand" : "RightHand";
            middleStream.PositionStream.Target = user.GetStreamOrAdd<Lumora.Core.Networking.Streams.Float3ValueStream>(
                sideName + "Offset.Pos", s => s.SetUpdatePeriod(1, 0));
            middleStream.RotationStream.Target = user.GetStreamOrAdd<Lumora.Core.Networking.Streams.FloatQValueStream>(
                sideName + "Offset.Rot", s => s.SetUpdatePeriod(1, 0));
        }

        var hand = offsetMiddleMan.AddSlot(isLeft ? "LeftHand" : "RightHand");
        hand.LocalPosition.Value = HandGripPositionOffset.Value;
        hand.LocalRotation.Value = HandGripRotationOffset.Value;
        var handObjectSlot = hand.AttachComponent<AvatarSocket>();
        handObjectSlot.Node.Value = handNode;

        var handTracking = hand.AttachComponent<HandTrackingDriver>();
        handTracking.Side.Value = side;
        handTracking.PositionOffset.Value = HandGripPositionOffset.Value;
        handTracking.RotationOffset.Value = HandGripRotationOffset.Value;
        if (user != null)
        {
            var handStream = hand.AttachComponent<StreamedTransform>();
            user.GetTrackingStreams(handNode, out var handPosStream, out var handRotStream);
            handStream.PositionStream.Target = handPosStream;
            handStream.RotationStream.Target = handRotStream;
        }
    }

    // IAvatarSocketFiller

    public Task FillSocket(BodyNode node, AvatarEquipManager manager, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested || manager == null || manager.IsDestroyed)
            return Task.CompletedTask;

        Slot piece;
        switch (node)
        {
            case BodyNode.Head:
                piece = BuildDefaultHead(manager);
                break;
            case BodyNode.LeftHand:
            case BodyNode.RightHand:
                piece = BuildDefaultHand(manager, node);
                break;
            default:
                return Task.CompletedTask;
        }

        if (cancellationToken.IsCancellationRequested)
        {
            piece.Destroy();
            return Task.CompletedTask;
        }

        if (!manager.Equip(piece, isManualEquip: false, forceDestroyOld: false, isFillingEmptySlot: true))
        {
            LumoraLogger.Warn($"AvatarAssembler: default {node} fill equip failed");
            piece.Destroy();
        }
        return Task.CompletedTask;
    }

    // built OUTSIDE the user root, CanEquip rejects anything already under a user and Equip reparents it in after
    private Slot BuildDefaultHead(AvatarEquipManager manager)
    {
        var piece = manager.World.RootSlot.AddSlot("BasicHead");
        piece.Persistent.Value = false;

        LumoraLogger.Debug("AvatarAssembler: built default BasicHead (grey sphere) to fill an empty Head socket");

        piece.AttachComponent<AvatarPoseDriver>().Node.Value = BodyNode.Head;
        piece.AttachComponent<DiscardOnUnequip>();

        var visual = piece.AddSlot("Visual");
        var mesh = visual.AttachComponent<SphereMesh>();
        mesh.Radius.Value = HeadSize * 0.5f;
        mesh.Segments.Value = 24;
        mesh.Rings.Value = 16;
        mesh.DoubleSided.Value = true;

        var renderer = visual.AttachComponent<MeshRenderer>();
        renderer.Mesh.Target = mesh;
        var material = visual.AttachComponent<UnlitMaterial>();
        material.BaseColor.Value = DefaultTint.Value;
        renderer.Material.Target = material;

        if (HideHeadFromLocalUser.Value)
        {
            var localView = visual.AttachComponent<LocalViewOverride>();
            localView.Context.Value = ViewContext.UserView;
            localView.HasScaleOverride.Value = true;
            localView.ScaleOverride.Value = float3.Zero;
        }

        return piece;
    }

    private static Slot BuildDefaultHand(AvatarEquipManager manager, BodyNode node)
    {
        LumoraLogger.Debug($"AvatarAssembler: built default {node} placeholder to fill an empty socket");
        bool isLeft = node == BodyNode.LeftHand;
        var piece = manager.World.RootSlot.AddSlot(isLeft ? "BasicLeftHand" : "BasicRightHand");
        piece.Persistent.Value = false;

        piece.AttachComponent<AvatarPoseDriver>().Node.Value = node;
        piece.AttachComponent<DiscardOnUnequip>();
        piece.AttachComponent<ControllerHandVisual>().HandSide.Value =
            isLeft ? Chirality.Left : Chirality.Right;

        return piece;
    }
}
