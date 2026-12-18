// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Components.UI;
using Lumora.Core.Input;
using Lumora.Core.Math;
using Lumora.Core.Social;

namespace Lumora.Core.Components.Avatar;

// local per viewer, panel ray tests because the head collider eats every other cast, absolute pain, and a press
// thats already held cant set it off - xlinka
[ComponentCategory("Hidden")]
public sealed class NameplatePress : Component, ILaserPointerTarget
{
    // on par with a panel so nothing an avatar carries further up the tree steals hover off the plate
    public const int Priority = 1000;

    internal NameplateManager? Manager;
    internal Meshes.RoundedQuadMesh? Panel;

    private readonly Dictionary<int, bool> _down = new();

    public int InteractionTargetPriority => Priority;

    // account a press here opens, empty when nothing would open
    public string Account
    {
        get
        {
            var root = Slot?.ActiveUserRoot;
            if (root == null || root.IsDestroyed || root.IsLocalUserRoot)
                return string.Empty;
            var user = root.ActiveUser;
            return user == null || user.IsDestroyed || user.IsGuest ? string.Empty : user.AccountId.Value ?? string.Empty;
        }
    }

    public bool IsHovered => _down.Count > 0;

    public InteractionDescription GetInteractionDescription(InteractionBeam laser) => new()
    {
        Name = PeopleOpenOn.Tip(Account),
        Cursor = LaserCursor.Default,
    };

    public bool TryGetLaserPointerHit(InteractionBeam laser, in float3 rayOrigin, in float3 rayDirection, float maxDistance,
        out LaserPointerHit hit)
    {
        hit = default;
        var panel = Panel;
        if (panel == null || panel.IsDestroyed || panel.Slot == null || !Answers(laser) || Account.Length == 0)
            return false;
        var size = panel.Size.Value;
        if (size.x <= 0f || size.y <= 0f)
            return false;

        var space = panel.Slot;
        var from = space.GlobalPointToLocal(rayOrigin);
        var along = space.GlobalPointToLocal(rayOrigin + rayDirection) - from;
        if (MathF.Abs(along.z) < 1e-6f)
            return false;
        float t = -from.z / along.z;
        if (t <= 0f)
            return false;
        var local = from + along * t;
        if ((MathF.Abs(local.x) > size.x * 0.5f || MathF.Abs(local.y) > size.y * 0.5f) && !OnPicture(local))
            return false;

        var point = space.LocalPointToGlobal(local);
        float distance = (point - rayOrigin).Length;
        float reach = Manager is { IsDestroyed: false } manager ? MathF.Min(maxDistance, manager.MaxViewDistance.Value) : maxDistance;
        if (distance > reach)
            return false;
        hit = new LaserPointerHit(distance, point);
        return true;
    }

    // the picture hangs half off the plates left edge, that half presses too
    private bool OnPicture(in float3 local)
    {
        var body = Manager is { IsDestroyed: false } manager ? manager.Body : null;
        if (body == null || body.PictureRadius <= 0f)
            return false;
        var centre = body.PictureCentre;
        float dx = local.x - centre.x, dy = local.y - centre.y;
        return dx * dx + dy * dy <= body.PictureRadius * body.PictureRadius;
    }

    public void UpdateLaserPointer(InteractionBeam laser, int pointerId, in float3 rayOrigin, in float3 rayDirection, bool isPressed)
    {
        bool wasDown = _down.TryGetValue(pointerId, out bool down) && down;
        bool first = !_down.ContainsKey(pointerId);
        _down[pointerId] = isPressed;
        if (first)
            Manager?.SetPressHovered(true);
        if (!isPressed || wasDown || !Answers(laser) || !PressBeganNow(laser))
            return;
        string account = Account;
        if (account.Length > 0)
            Profiles.Open(account, PersonView.Last);
    }

    public void ClearLaserPointer(InteractionBeam laser, int pointerId)
    {
        if (_down.Remove(pointerId) && _down.Count == 0)
            Manager?.SetPressHovered(false);
    }

    public override void OnDestroy()
    {
        _down.Clear();
        base.OnDestroy();
    }

    // local beam only, from an empty hand
    private bool Answers(InteractionBeam laser)
    {
        if (laser == null || laser.IsDestroyed)
            return false;
        var owner = laser.Slot?.ActiveUser;
        if (owner != null && !ReferenceEquals(owner, World?.LocalUser))
            return false;
        return laser.Slot?.GetComponentInParent<HandTool>() is not { ActiveToolItem.Target: { IsDestroyed: false } };
    }

    // press went down this frame, not already held as the beam swept onto the plate
    private static bool PressBeganNow(InteractionBeam laser)
    {
        var actions = Engine.Current?.InputInterface?.Actions;
        if (actions == null || !actions.HasEvaluated)
            return true;
        var side = laser.ControllerSide.Value == Chirality.Left ? Chirality.Left : Chirality.Right;
        return actions.Interaction(side).Primary.Pressed;
    }
}
