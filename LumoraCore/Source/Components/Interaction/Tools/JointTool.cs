// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Components.Gizmos;
using Lumora.Core.Components.UI;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Security;

namespace Lumora.Core.Components.Interaction;

// the joint is made where the second press lands, same as the preview. an item without
// a body never gets one without asking
// picking and the preview are local, the joint itself is normal world content - xlinka
[ComponentCategory("Interaction/Tools")]
public sealed partial class JointTool : EquippableTool
{
    private static readonly colorHDR IdleTint = new(0.62f, 0.66f, 1f, 1f);
    private static readonly colorHDR ArmedTint = new(1f, 0.85f, 0.25f, 1f);

    public readonly Sync<JointToolKind> Kind = new();

    private struct End
    {
        public Slot? Thing;
        public RigidBody? Body;
        public float3 Point;
        public float3 Normal;

        // has a body or can be grabbed, so it may be meant to move. walls and floors count as the world
        public readonly bool Loose => Body != null || Thing?.GetComponent<Grabbable>() is { IsDestroyed: false };
    }

    private Slot? _first;
    private float3 _firstPoint;
    private float3 _firstNormal;
    private int _swap;
    private Slot? _bead;

    protected override colorHDR VisualTint => new(0.55f, 0.6f, 0.95f, 1f);

    public Slot? Picked => _first is { IsDestroyed: false } ? _first : null;

    public override void OnInit()
    {
        base.OnInit();
        EquipName.Value = "Joint Tool";
    }

    protected override void BuildVisualExtras(Slot visual)
    {
        _bead = EnsureBead(visual, "Bead", float3.Up * 0.05f, 0.012f, IdleTint);
    }

    private bool Mine => ActiveTool is { IsDestroyed: false } hand && hand.Slot is { IsUnderLocalUser: true };

    public override bool OnPrimaryPress()
    {
        if (EditingBlocked || ActiveTool?.Laser?.CurrentPointerTarget != null)
            return false;
        bool found = Aim(out var end, drawn: true);
        if (Picked is not { } first)
        {
            if (!found || Refuses(end.Thing, tell: true))
                return false;
            Pick(end);
            return true;
        }
        if (found && end.Thing != null && Refuses(end.Thing, tell: true))
            return true;

        var start = new End { Thing = first, Body = RigidBody.Above(first), Point = first.LocalPointToGlobal(_firstPoint), Normal = first.GlobalRotation * _firstNormal };
        if (found && Same(start, end))
        {
            Say(JointToolLocale.SameThing.Resolve());
            return true;
        }
        // nothing under the beam, join it to the world at the picked point
        if (!found)
            end = new End { Point = start.Point, Normal = start.Normal };
        Join(start, end);
        return true;
    }

    // swaps the arrow while something is picked, else the press goes on to the menu
    public override bool OnSecondaryPress()
    {
        if (ActiveTool?.Laser?.CurrentPointerTarget != null || Picked == null || !HasArrow(Kind.Value))
            return false;
        _swap++;
        return true;
    }

    public override void OnUnequipped()
    {
        base.OnUnequipped();
        Forget();
        ClearMarks();
    }

    public override void OnDestroy()
    {
        ClearMarks();
        base.OnDestroy();
    }

    private void Pick(in End end)
    {
        _first = end.Thing;
        _firstPoint = end.Thing!.GlobalPointToLocal(end.Point);
        _firstNormal = end.Thing.GlobalRotation.Inverse * end.Normal;
        _swap = 0;
        Guarded(() => SetBeadTint(_bead, ArmedTint));
    }

    public void Forget()
    {
        _first = null;
        _swap = 0;
        Guarded(() => SetBeadTint(_bead, IdleTint));
    }

    private bool Aim(out End end, bool drawn)
    {
        end = default;
        Slot? hit = null;
        if (TryGetAim(out var aim) && aim.HitSlot is { IsDestroyed: false })
        {
            hit = aim.HitSlot;
            end.Point = aim.Point;
            end.Normal = aim.Normal;
        }
        else if (drawn && DrawnUnderBeam(skinned: true) is { Slot: { } seen })
        {
            hit = seen;
            Surface(seen, aim.Origin, aim.Direction, out end.Point, out end.Normal);
        }
        while (hit is { IsLocalElement: true })
            hit = hit.Parent;
        if (hit == null || hit.IsRootSlot)
            return false;
        end.Body = RigidBody.Above(hit);
        end.Thing = end.Body?.Slot ?? OwnParts.Above<Grabbable>(hit)?.Slot ?? hit;
        return end.Thing is { IsRootSlot: false };
    }

    // for a mesh without a collider, where the beam enters its bounding box
    private static void Surface(Slot thing, float3 origin, float3 direction, out float3 point, out float3 normal)
    {
        point = thing.GlobalPosition;
        normal = -direction;
        if (!SlotBoundsHelper.TryComputeLocalBounds(thing, out var box))
            return;
        var from = thing.GlobalPointToLocal(origin) - box.Center;
        var along = thing.GlobalPointToLocal(origin + direction) - box.Center - from;
        var half = box.Size * 0.5f;
        float enter = float.NegativeInfinity;
        int face = -1;
        for (int i = 0; i < 3; i++)
        {
            if (MathF.Abs(along[i]) < 1e-7f)
                continue;
            float at = (-MathF.Sign(along[i]) * half[i] - from[i]) / along[i];
            if (at <= enter)
                continue;
            enter = at;
            face = i;
        }
        if (face < 0 || !(enter > 0f))
            return;
        var side = float3.Zero;
        side[face] = -MathF.Sign(along[face]);
        point = origin + direction * enter;
        normal = (thing.GlobalRotation * side).Normalized;
    }

    private static bool Same(in End a, in End b)
        => ReferenceEquals(a.Thing, b.Thing) || (a.Body != null && ReferenceEquals(a.Body, b.Body));

    // the seal check shows a message, so only run it on a press and not while aiming
    private bool Refuses(Slot? thing, bool tell)
        => thing == null || IsOffLimits(thing) || (tell && ItemSeals.RefusesHere(thing, SealRule.Inspect));

    private static bool HasArrow(JointToolKind kind) => kind is JointToolKind.Hinge or JointToolKind.Slider;

    // candidates are the items three axes and the surface normal. a hinge starts on the most upright one like a door,
    // a slider on the one closest to the picked face like a drawer
    // a ball points at what hangs from it, so a swing limit set later is centred on that
    private float3 AxisFor(JointToolKind kind, Slot thing, float3 pickedNormal, float3 landedNormal, float3 pivot)
    {
        if (kind == JointToolKind.Ball && thing.GlobalPosition - pivot is var hangs && hangs.LengthSquared > 1e-6f)
            return hangs.Normalized;
        var turn = thing.GlobalRotation;
        Span<float3> ways = stackalloc float3[4];
        ways[0] = (turn * float3.Up).Normalized;
        ways[1] = (turn * float3.Right).Normalized;
        ways[2] = (turn * float3.Forward).Normalized;
        ways[3] = landedNormal.LengthSquared > 0.5f ? landedNormal.Normalized : ways[0];
        var like = kind == JointToolKind.Slider && pickedNormal.LengthSquared > 0.5f ? pickedNormal : float3.Up;
        int best = 0;
        for (int i = 1; i < 3; i++)
        {
            if (MathF.Abs(float3.Dot(ways[i], like)) > MathF.Abs(float3.Dot(ways[best], like)) + 1e-3f)
                best = i;
        }
        int count = 4;
        for (int i = 0; i < 3; i++)
        {
            if (MathF.Abs(float3.Dot(ways[3], ways[i])) > 0.995f)
                count = 3;
        }
        int step = _swap % count;
        // cycles the items three axes from the best one, the surface normal last
        var axis = step == 3 ? ways[3] : ways[(best + step) % 3];
        if (step < 3 && float3.Dot(axis, like) < -1e-3f)
            axis = -axis;
        return axis;
    }

    private void Join(End a, End b)
    {
        // the joint goes on the end that has a body
        if (a.Body == null && b.Body != null)
            (a, b) = (b, new End { Thing = a.Thing, Point = b.Point, Normal = b.Normal });
        if (a.Thing == null)
            return;

        bool second = b.Thing != null && b.Body == null && b.Loose;
        if (a.Body == null)
        {
            Ask(a.Thing, alone: GiveItem(a, b, giveB: false), both: second ? GiveItem(a, b, giveB: true) : null);
            return;
        }
        if (second)
        {
            Ask(b.Thing!, alone: HoldItem(a, b), both: GiveItem(a, b, giveB: true));
            return;
        }
        Make(a, b, giveB: false);
    }

    private ContextMenuItem HoldItem(End a, End b) => new()
    {
        Label = JointToolLocale.HoldHere.Resolve(),
        IconPath = "pin",
        Colour = RingColour.HoldHere,
        Detail = JointToolLocale.HoldHereDetail(Named(a.Thing!)).Resolve(),
        FillColor = ItemFill,
        OnPressed = _ => Make(a, b, giveB: false),
    };

    private ContextMenuItem GiveItem(End a, End b, bool giveB)
    {
        bool both = giveB && a.Body == null;
        var thing = giveB ? b.Thing! : a.Thing!;
        string weighs = BodyMass.Guess(thing).ToString("0.##");
        return new ContextMenuItem
        {
            Label = (both ? JointToolLocale.GiveBoth : JointToolLocale.GiveBody).Resolve(),
            IconPath = "move",
            Colour = both ? RingColour.LetBothMove : RingColour.LetMove,
            Detail = (both ? JointToolLocale.GiveBothDetail : HasSolid(thing) ? JointToolLocale.GiveBodyWeighs(weighs)
                : JointToolLocale.GiveBodyBox(weighs)).Resolve(),
            FillColor = ActiveFill,
            OnPressed = _ => Make(a, b, giveB),
        };
    }

    // the ring only has room for the items name, so the question is shown next to the beam
    private void Ask(Slot still, ContextMenuItem alone, ContextMenuItem? both)
    {
        var question = JointToolLocale.CantMove(Named(still));
        var root = World?.LocalUser?.Root?.Slot;
        var menu = ContextMenuSystem.Of(root);
        if (menu == null)
        {
            Say(question.Resolve());
            return;
        }
        var page = new ContextMenuPage(Named(still));
        _asking = page;
        _question = question.Resolve();
        page.AddItem(Closing(menu, alone));
        if (both != null)
            page.AddItem(Closing(menu, both));
        page.AddItem(new ContextMenuItem
        {
            Label = ContextMenuText.Cancel.Resolve(),
            IconPath = "close",
            Colour = RingColour.Cancel,
            FillColor = ItemFill,
            OnPressed = _ => menu.Close(),
        });
        var hand = ActiveTool as HandTool;
        menu.OpenPage(page, new ContextMenuContext { Target = Slot, Pointer = hand?.Laser?.Slot, Side = hand?.Side.Value });
    }

    private static ContextMenuItem Closing(ContextMenuSystem menu, ContextMenuItem item)
    {
        var act = item.OnPressed;
        item.OnPressed = pressed =>
        {
            menu.Close();
            act?.Invoke(pressed);
        };
        return item;
    }

    private bool Make(End a, End b, bool giveB)
    {
        if (IsDestroyed || EditingBlocked || Refuses(a.Thing, tell: true) || (b.Thing != null && Refuses(b.Thing, tell: true)))
            return false;
        var kind = Kind.Value;
        var axis = AxisFor(kind, a.Thing!, PickedNormal(a), b.Normal, b.Point);
        PhysicsJoint? joint = null;
        var made = new List<Component>();
        bool done = Guarded(() =>
        {
            var body = a.Body ?? GiveBody(a.Thing!, made);
            var other = b.Body ?? (giveB && b.Thing != null ? GiveBody(b.Thing, made) : null);
            var slot = body.Slot;
            joint = Attach(slot, kind);
            made.Add(joint);
            joint.Anchor.Value = slot.GlobalPointToLocal(kind == JointToolKind.Distance ? a.Point : b.Point);
            joint.Axis.Value = (slot.GlobalRotation.Inverse * axis).Normalized;
            if (other != null)
                joint.ConnectedBody.Target = other;
            if (joint is DistanceJoint distance)
            {
                // anchored where it was pressed, not at the other objects origin
                distance.ConnectedAnchor.Value = other != null ? other.Slot.GlobalPointToLocal(b.Point) : b.Point;
                distance.MaxDistance.Value = float3.Distance(a.Point, b.Point);
            }
        });
        if (!done || joint == null)
        {
            for (int i = made.Count - 1; i >= 0; i--)
            {
                var piece = made[i];
                Guarded(() => { if (!piece.IsDestroyed) piece.Destroy(); });
            }
            ToolNotice.Say(World, JointToolLocale.RefusedTitle.Resolve(), JointToolLocale.RefusedText.Resolve());
            return false;
        }
        RecordUndo(JointMadeUndoBatch.Of(made, UndoLocale.AddJoint));
        Show(joint);
        Forget();
        return true;
    }

    private float3 PickedNormal(in End end)
        => ReferenceEquals(end.Thing, _first) && _first != null ? _first.GlobalRotation * _firstNormal : end.Normal;

    private static PhysicsJoint Attach(Slot slot, JointToolKind kind) => kind switch
    {
        JointToolKind.Slider => slot.AttachComponent<SliderJoint>(),
        JointToolKind.Ball => slot.AttachComponent<BallJoint>(),
        JointToolKind.Fixed => slot.AttachComponent<FixedJoint>(),
        JointToolKind.Distance => slot.AttachComponent<DistanceJoint>(),
        _ => slot.AttachComponent<HingeJoint>(),
    };

    private static bool HasSolid(Slot thing)
    {
        foreach (var collider in thing.GetComponentsInChildren<Collider>())
        {
            if (collider is { IsDestroyed: false, IsSolid: true } && collider.Enabled.Value)
                return true;
        }
        return false;
    }

    private static RigidBody GiveBody(Slot thing, List<Component> made)
    {
        // with nothing solid it would fall through the floor
        if (!HasSolid(thing) && SlotBoundsHelper.TryComputeLocalBounds(thing, out var bounds))
        {
            var box = thing.AttachComponent<BoxCollider>();
            made.Add(box);
            box.Size.Value = bounds.Size;
            box.Offset.Value = bounds.Center;
        }
        float mass = BodyMass.Guess(thing);
        var body = thing.AttachComponent<RigidBody>();
        made.Add(body);
        body.Mass.Value = mass;
        return body;
    }

    private static int KindColour(JointToolKind kind) => kind switch
    {
        JointToolKind.Slider => RingColour.Slider,
        JointToolKind.Ball => RingColour.Ball,
        JointToolKind.Fixed => RingColour.Fixed,
        JointToolKind.Distance => RingColour.Distance,
        _ => RingColour.Hinge,
    };

    public override void PopulateToolActions(ContextMenuPage page, ContextMenuContext context)
    {
        foreach (var kind in Enum.GetValues<JointToolKind>())
        {
            var pick = kind;
            page.AddItem(new ContextMenuItem
            {
                Label = JointToolLocale.Name(kind).Resolve(),
                Colour = KindColour(kind),
                Hint = JointToolLocale.Detail(kind).Resolve(),
                FillColor = Kind.Value == kind ? ActiveFill : ItemFill,
                IsToggle = true,
                IsChoice = true,
                IsToggled = Kind.Value == kind,
                OnPressed = _ =>
                {
                    if (IsDestroyed)
                        return;
                    Guarded(() => Kind.Value = pick);
                    _swap = 0;
                },
            });
        }

        if (Picked != null)
        {
            if (HasArrow(Kind.Value))
            {
                page.AddItem(new ContextMenuItem
                {
                    Label = JointToolLocale.SwapArrow.Resolve(),
                    Hint = RingHints.SwapArrow.Resolve(),
                    IconPath = "rotate",
                    Colour = RingColour.SwapArrow,
                    FillColor = ArmFill,
                    KeepsOpen = true,
                    OnPressed = _ => _swap++,
                });
            }
            page.AddItem(new ContextMenuItem
            {
                Label = JointToolLocale.StartOver.Resolve(),
                Hint = RingHints.StartOver.Resolve(),
                IconPath = "refresh",
                Colour = RingColour.StartOver,
                FillColor = ClearFill,
                OnPressed = _ => { if (!IsDestroyed) Forget(); },
            });
            return;
        }

        if (Pointed is not { } joint || EditingBlocked)
            return;
        string what = Describe(joint);
        page.AddItem(new ContextMenuItem
        {
            Label = JointToolLocale.Settings.Resolve(),
            IconPath = "settings",
            Colour = RingColour.JointSettings,
            Detail = what,
            FillColor = ItemFill,
            OnPressed = _ => OpenSettings(joint),
        });
        page.AddItem(new ContextMenuItem
        {
            Label = JointToolLocale.Remove.Resolve(),
            IconPath = "trash",
            Detail = what,
            Destructive = true,
            FillColor = ClearFill,
            OnPressed = _ => Remove(joint),
        });
    }

    public void OpenSettings(PhysicsJoint joint)
    {
        if (IsDestroyed || World == null || joint.IsDestroyed || joint.Slot == null || Refuses(joint.Slot, tell: true))
            return;
        var root = World.LocalUser?.Root;
        var at = root?.HeadSlot != null ? root.HeadPosition + root.HeadRotation * float3.Backward * 0.7f : joint.Slot.GlobalPosition;
        Guarded(() => ComponentWindow.Spawn(World, joint, at));
    }

    public void Remove(PhysicsJoint joint)
    {
        if (IsDestroyed || EditingBlocked || joint.IsDestroyed || Refuses(joint.Slot, tell: true))
            return;
        Guarded(() => RecordUndo(ComponentExistenceUndoBatch.CreateDestroy(joint)));
        _pointed = null;
    }

    internal static string Named(Slot? slot)
    {
        if (slot == null || slot.IsRootSlot)
            return JointToolLocale.World.Resolve();
        string name = (slot.SlotName.Value ?? string.Empty).Replace('{', '(').Replace('}', ')').Trim();
        return name.Length == 0 ? "?" : name.Length > 26 ? name[..25] + "…" : name;
    }

    public static string Describe(PhysicsJoint joint)
        => JointToolLocale.Joined(JointToolLocale.NameOf(joint).Resolve(), Named(joint.Body?.Slot ?? joint.Slot), Named(joint.OtherSlot)).Resolve();
}
