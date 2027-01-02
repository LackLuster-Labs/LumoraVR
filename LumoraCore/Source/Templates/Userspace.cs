// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Components.UI;
using Lumora.Core.Components.UI.Feedback;
using Lumora.Core.Input;
using Lumora.Core.Logging;
using Lumora.Core.Math;

namespace Lumora.Core.Templates
{
    public static class Userspace
    {
        // pointers restrict to this subtree while a panel is up, keeping the world behind unclickable. null until built -xlinka
        public static Slot? LocalRoot { get; private set; }

        public static World SetupUserspace(Engine engine)
        {
            Logger.Debug("Userspace: Setting up userspace world");

            var world = World.CreateUserspace(engine, (w) =>
            {
                Logger.Debug("Userspace: Initializing userspace world");

                var userspaceRoot = w.RootSlot.AddSlot("UserspaceRoot");
                LocalRoot = userspaceRoot;
                userspaceRoot.AddSlot("Clipboard Import").AttachComponent<ClipboardImporter>();

                // UserspaceDashboard owns open state and puts the Helio dash in front of the focused user's view when shown
                var dashboardSlot = userspaceRoot.AddSlot("UserspaceDashboard");
                var dashboard = dashboardSlot.AttachComponent<UserspaceDashboard>();
                dashboard.Close();

                SpawnKeyboard(userspaceRoot);

                // draws the hand menu's overlay shaders once unseen so the first open doesn't compile them
                userspaceRoot.AddSlot("Overlay Warm-Up").AttachComponent<OverlayShaderWarmUp>();

                // chat box in the screen corner, follows whichever world has focus
                userspaceRoot.AddSlot("Chat Box").AttachComponent<Components.Chat.DesktopChatBox>();

                userspaceRoot.AddSlot("Height Step").AttachComponent<HeightStep>();
                userspaceRoot.AddSlot("Crash Prompt").AttachComponent<FeedbackCrashPrompt>();

                // radial context menu lives per user in the game world, built by AvatarAssembler and opened by
                // HandTool, items come from ContextMenuOffer components at open time
                Logger.Debug("Userspace: Userspace world initialized");
            });

            // local user only exists AFTER LocalWorld returns, the init callback fires before the host user is even
            // made, cheers
            // so the pointer rig which binds a UserRoot to that user gets built here -xlinka
            BuildPointerRig(world);

            // the UserspaceWorld setter calls PrivateOverlayWorld, which adds it to managed worlds
            engine.WorldManager.UserspaceWorld = world;
            // sign in may come before this space exists, so pick up a favourite keyboard here
            FavouriteKeyboard.Refresh();

            Logger.Log("Userspace: Userspace setup complete");
            return world;
        }

        // a server has nobody in front of it: an empty private space, only there because opening worlds runs through
        // one. no dash, keyboard, chat or pointer rig - xlinka
        public static World SetupMinimal(Engine engine)
        {
            var world = World.CreateUserspace(engine, _ => { });
            engine.WorldManager.UserspaceWorld = world;
            Logger.Log("Userspace: minimal userspace for a server");
            return world;
        }

        // built-in keyboard, parked hidden. also the fallback when a favourite keyboard goes away
        public static Slot SpawnKeyboard(Slot userspaceRoot)
        {
            var keyboardSlot = userspaceRoot.AddSlot("Virtual Keyboard");
            keyboardSlot.ActiveSelf.Value = false;
            keyboardSlot.AttachComponent<VrKeyboard>();
            return keyboardSlot;
        }

        // the rig is the only body in here and the only pointer the dash has, lose it and the dash opens but takes no
        // clicks at all, so no respawn no save no leave. the watchdog calls this when it goes -xlinka
        internal static void RebuildPointerRig(World world)
        {
            var userspaceRoot = world.RootSlot?.FindChild("UserspaceRoot");
            if (userspaceRoot == null || world.LocalUser == null)
                return;
            foreach (var old in new System.Collections.Generic.List<Slot>(userspaceRoot.FindChildren(s => s.Name.Value == "PointerUser")))
                old.Destroy();
            BuildPointerRig(world);
        }

        private static void BuildPointerRig(World world)
        {
            var userspaceRoot = world.RootSlot.FindChild("UserspaceRoot");
            if (userspaceRoot == null)
            {
                Logger.Error("Userspace: UserspaceRoot missing, cannot build pointer rig");
                return;
            }

            if (world.LocalUser == null)
            {
                Logger.Error("Userspace: LocalUser missing, cannot build pointer rig");
                return;
            }

            var rigSlot = userspaceRoot.AddSlot("PointerUser");
            var userRoot = rigSlot.AttachComponent<UserRoot>();
            userRoot.Initialize(world.LocalUser);
            // explicit bind, a local world reports no network authority so Initializes authority-gated bind might
            // just not fire -xlinka
            world.LocalUser.Root = userRoot;

            var bodyNodes = rigSlot.AddSlot("Tracking Space");

            // head node tracks the HMD so the cursor billboards toward the viewer in VR and the rig has a head to sit
            // relative to
            // no HeadOutput here so it never spawns a camera -xlinka
            var head = bodyNodes.AddSlot("Head");
            head.LocalPosition.Value = new float3(0f, 1.6f, 0f);
            var headPositioner = head.AttachComponent<TrackedDeviceDriver>();
            headPositioner.PreferredNode.Value = BodyNode.Head;

            BuildPointerHand(bodyNodes, Chirality.Left);
            BuildPointerHand(bodyNodes, Chirality.Right);

            // keep the rig over the focused user so VR controller rays line up with the dash
            // with nothing focused, like the world you were in got deleted, it holds its last pose so the dash stays
            // pointable through the gap -xlinka
            rigSlot.AttachComponent<UserspaceViewMirror>();
        }

        private static void BuildPointerHand(Slot bodyNodes, Chirality side)
        {
            bool isLeft = side == Chirality.Left;

            var controller = bodyNodes.AddSlot(isLeft ? "LeftController" : "RightController");
            var positioner = controller.AttachComponent<TrackedDeviceDriver>();
            positioner.PreferredNode.Value = isLeft ? BodyNode.LeftController : BodyNode.RightController;
            // middleman touched this -lillypk
            var offsetMiddleMan = controller.AddSlot("OffsetMiddleMan");
            offsetMiddleMan.Persistent.Value = false;

            var pointer = controller.AttachComponent<UserspacePointer>();
            pointer.Side.Value = side;

            controller.AttachComponent<Grabber>();

            // no probe on this rig, reads the tracked index tip or the controller when nothing feeds fingers
            var touch = controller.AttachComponent<Components.Touch.CanvasTouchSource>();
            touch.Hand.Value = side;
            touch.HandRoot.Target = controller;
        }
    }
}
