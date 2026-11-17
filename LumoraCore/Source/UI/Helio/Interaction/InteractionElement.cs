// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Components.Touch;
using Lumora.Core.Input;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Warden;

namespace Helio.UI;

[ComponentCategory("UI/Helio/Interaction")]
public class InteractionElement : UIComponent, IUIInteractable
{
    public readonly Sync<bool> Interactable;
    public readonly Sync<color> BaseColor;
    // transient, don't persist. a saved item would load stuck on a hover/press tint that nothing clears -xlinka
    [NonPersistent]
    public readonly Sync<bool> IsHovering;
    [NonPersistent]
    public readonly Sync<bool> IsPressed;

    // canvas units. where two grown areas overlap, the later-drawn one wins
    public readonly Sync<float> HitOutset;

    // label shown beside the cursor while a pointer rests here, empty = none
    public readonly Sync<string> Tip;

    public event Action<UIInteractionContext>? HoverEntered;
    public event Action<UIInteractionContext>? HoverExited;
    public event Action<UIInteractionContext>? HoverMoved;
    public event Action<UIInteractionContext>? Pressed;
    public event Action<UIInteractionContext>? Dragged;
    public event Action<UIInteractionContext>? Released;
    public event Action<UIInteractionContext>? Submitted;

    public InteractionElement()
    {
        Interactable = new Sync<bool>(this, true);
        BaseColor = new Sync<color>(this, color.White);
        IsHovering = new Sync<bool>(this, false);
        IsPressed = new Sync<bool>(this, false);
        IsHovering.MarkUiState();
        IsPressed.MarkUiState();
        HitOutset = new Sync<float>(this, 0f);
        Tip = new Sync<string>(this, string.Empty);
    }

    public bool CanInteract => !IsDestroyed && Enabled.Value && Interactable.Value && Slot != null && Slot.IsActive;

    public bool IsPressedNow => !IsDestroyed && IsPressed.Value;
    public InteractionState CurrentInteractionState
    {
        get
        {
            if (!CanInteract) return InteractionState.Disabled;
            if (IsPressed.Value) return InteractionState.Pressed;
            if (IsHovering.Value) return InteractionState.Highlight;
            return InteractionState.Normal;
        }
    }

    public IEnumerable<ColorDriver> ColorDrivers => Slot?.GetComponents<ColorDriver>() ?? Array.Empty<ColorDriver>();

    // a field takes one granted driver, a second gets refused and just sits there inert, reconfigure the holder
    // instead -xlinka
    public ColorDriver AddColorDriver(IField<color> target, color? normalColor = null,
        InteractionColorMode mode = InteractionColorMode.Explicit)
    {
        ColorDriver? driver = null;
        foreach (var existing in Slot.GetComponents<ColorDriver>())
        {
            if (ReferenceEquals(existing.Target.Target, target))
            {
                driver = existing;
                break;
            }
        }

        driver ??= Slot.AttachComponent<ColorDriver>();
        driver.Interaction.Target = this;
        driver.Target.Target = target;
        driver.TintColorMode.Value = mode;
        driver.SetColors(normalColor ?? target.Value);
        driver.Apply(this);
        return driver;
    }

    public virtual bool IsPointInside(in float2 point)
    {
        var rectTransform = RectTransform;
        return rectTransform != null && HitRect(rectTransform.LocalComputeRect).Contains(point);
    }

    protected Rect HitRect(in Rect rect)
    {
        float outset = HitOutset.Value;
        if (!(outset > 0f))
            return rect;
        var grow = new float2(outset, outset);
        return Rect.FromMinMax(rect.Min - grow, rect.Max + grow);
    }

    // canvas-local units, measured from the press point
    public const float DragPassThreshold = 10f;

    public virtual bool PassDragToParent(in float2 dragDelta) => false;

    // acts as soon as the press lands. off for sliders, scrolls and fields, they work while held
    // buttons and toggles turn it on, single elements can opt back out
    protected virtual bool ActsOnPress => false;

    // a deeper squeeze of a held trigger can release a click press and land a fresh one, see Canvas.StepDeepTrigger
    protected virtual bool IsClickControl => false;

    internal bool ClickControl => IsClickControl;

    // bare InteractionElement with no drag, like a window body that only raises the window, counts as a click,
    // nothing to hold
    internal bool PressIsClick => Dragged == null && (IsClickControl || GetType() == typeof(InteractionElement));

    // press already acted, release must not act again
    private bool _pressActed;

    protected bool InReleaseList()
    {
        for (var slot = Slot?.Parent; slot != null; slot = slot.Parent)
        {
            if (slot.GetComponent<ScrollRect>() is { RowsActOnRelease.Value: true })
                return true;
            if (slot.GetComponent<Canvas>() != null)
                return false;
        }
        return false;
    }

    // held press came from another element via NotifyPressTakenOver, so OnPress is a takeover not a direct aim
    protected bool PressHandedOn { get; private set; }

    public void NotifyHoverEnter(in UIInteractionContext context) => NotifyHoverEnter(in context, pointerArrived: false);

    // pointerArrived = the pointer moved in from outside. false when the element turned up under a still pointer,
    // ring opening, page swap, list rebuilt under the beam
    // only an arrival gives the hover haptic tick
    public void NotifyHoverEnter(in UIInteractionContext context, bool pointerArrived)
    {
        using var actorScope = EnterInteractionActor(in context);
        if (!CanInteract) return;
        IsHovering.Value = true;
        ApplyColorDrivers();
        if (pointerArrived)
            TickHover(in context);
        OnHoverEnter(in context);
        HoverEntered?.Invoke(context);
    }

    public void NotifyHoverExit(in UIInteractionContext context)
    {
        // canvas pointer state can outlive the element when a menu gets rebuilt or closed with destroys still queued,
        // nothing to clear on a dead one -xlinka
        if (IsDestroyed) return;
        using var actorScope = EnterInteractionActor(in context);
        IsHovering.Value = false;
        ApplyColorDrivers();
        OnHoverExit(in context);
        HoverExited?.Invoke(context);
    }

    public void NotifyHoverMove(in UIInteractionContext context)
    {
        if (IsDestroyed || !CanInteract) return;
        using var actorScope = EnterInteractionActor(in context);
        OnHoverMove(in context);
        HoverMoved?.Invoke(context);
    }

    public void NotifyPress(in UIInteractionContext context) => BeginPress(in context, mayAct: true);

    // press that was already down, passed on by an element that moved out from under the pointer or a list item
    // giving its drag to the scroll
    // holds and drags like any press but never acts, it wasnt aimed here
    public void NotifyPressTakenOver(in UIInteractionContext context) => BeginPress(in context, mayAct: false);

    private void BeginPress(in UIInteractionContext context, bool mayAct)
    {
        ControlRefusal refused;
        using (var actorScope = EnterInteractionActor(in context))
        {
            _pressActed = false;
            _refusalTold = false;
            PressHandedOn = !mayAct;
            if (!CanInteract) return;
            IsPressed.Value = true;
            ApplyColorDrivers();
            OnPress(in context);
            Pressed?.Invoke(context);
            if (mayAct && ActsOnPress && CanInteract)
            {
                _pressActed = true;
                Act(in context);
            }
            refused = actorScope.Refusal;
        }
        TellRefused(in context, refused);
    }

    public void NotifyDrag(in UIInteractionContext context)
    {
        ControlRefusal refused;
        using (var actorScope = EnterInteractionActor(in context))
        {
            if (!CanInteract) return;
            OnDrag(in context);
            Dragged?.Invoke(context);
            refused = actorScope.Refusal;
        }
        TellRefused(in context, refused);
    }

    public void NotifyRelease(in UIInteractionContext context)
    {
        if (IsDestroyed) return;
        using var actorScope = EnterInteractionActor(in context);
        IsPressed.Value = false;
        ApplyColorDrivers();
        OnRelease(in context);
        Released?.Invoke(context);
    }

    // canvas calls this on release over the element the press began on. a press that acted on landing does nothing here
    public void NotifySubmit(in UIInteractionContext context)
    {
        ControlRefusal refused;
        using (var actorScope = EnterInteractionActor(in context))
        {
            if (!CanInteract || _pressActed) return;
            Act(in context);
            refused = actorScope.Refusal;
        }
        TellRefused(in context, refused);
    }

    // press action can be refused. an escaping throw kills the pointers frame so the canvas misses the press, next
    // frame forgets the element and it stays pressed for every peer cause the flag is shared, fucking brilliant -xlinka
    private void Act(in UIInteractionContext context)
    {
        Haptics.Pulse(context.Actor, PulseSide(in context), TouchHaptics.Click);
        try
        {
            OnSubmit(in context);
            Submitted?.Invoke(context);
        }
        catch (UnauthorizedAccessException ex)
        {
            Lumora.Core.Logging.Logger.Warn($"{GetType().Name} '{Slot?.Name.Value}': the press was refused: {ex.Message}");
        }
        catch (Exception ex)
        {
            Lumora.Core.Logging.Logger.Error($"{GetType().Name} '{Slot?.Name.Value}': the press threw: {ex}");
        }
    }

    // haptic side for the pointer, mouse has none
    private static Chirality PulseSide(in UIInteractionContext context) => context.Source switch
    {
        UIInteractionSource.VRLeft => Chirality.Left,
        UIInteractionSource.VRRight => Chirality.Right,
        UIInteractionSource.Touch => CanvasTouchSource.SideOf(context.PointerId),
        _ => Chirality.None,
    };

    // a sweep over a packed grid enters a new element every frame or two, unspaced ticks blur into one long buzz
    private const double HoverTickSpacing = 0.06;
    private static readonly (World? World, double Time)[] LastHoverTick = new (World?, double)[3];

    private void TickHover(in UIInteractionContext context)
    {
        var side = PulseSide(in context);
        if (side == Chirality.None || context.Actor is not { } user || user.World?.LocalUser != user)
            return;
        var world = Slot?.World;
        if (world == null)
            return;
        double now = world.Time.TotalTime;
        ref var last = ref LastHoverTick[(int)side];
        if (ReferenceEquals(last.World, world) && now >= last.Time && now - last.Time < HoverTickSpacing)
            return;
        last = (world, now);
        Haptics.Pulse(user, side, TouchHaptics.Light);
    }

    protected virtual void OnHoverEnter(in UIInteractionContext context) { }
    protected virtual void OnHoverExit(in UIInteractionContext context) { }
    protected virtual void OnHoverMove(in UIInteractionContext context) { }
    protected virtual void OnPress(in UIInteractionContext context) { }
    protected virtual void OnDrag(in UIInteractionContext context) { }
    protected virtual void OnRelease(in UIInteractionContext context) { }
    protected virtual void OnSubmit(in UIInteractionContext context) { }

    // the permission gate picks who the press acts as. world-owned saved controls work for anyone allowed to
    // interact, Social and Event included, a users saved control acts as its maker. see DataModelPermissions -xlinka
    private PermissionEngine.ControlUseScope EnterInteractionActor(in UIInteractionContext context)
    {
        var world = Slot?.World ?? context.Canvas?.World;
        return world?.DataModelPermissions?.EnterControlUse(this, context.Actor) ?? default;
    }

    private static readonly LocaleText PersonTitle = "Controls.Refused.PersonTitle".AsLocale("Someone else's avatar");
    private static readonly LocaleText PersonText = "Controls.Refused.PersonText".AsLocale("This control reaches another person's avatar or something they hold. They have to allow your edits first.");
    private static readonly LocaleText TouchTitle = "Controls.Refused.TouchTitle".AsLocale("Not for your role");
    private static readonly LocaleText TouchText = "Controls.Refused.TouchText".AsLocale("The host has switched off using things in this world for your role.");
    private static readonly LocaleText EditTitle = "Controls.Refused.EditTitle".AsLocale("Not allowed here");
    private static readonly LocaleText EditText = "Controls.Refused.EditText".AsLocale("What this control tried to change is not yours, or its maker's, to change in this world.");

    // wraps a stored action, one aimed at something this control's maker didn't make runs with just the presser's rights
    protected static PermissionEngine.ControlUseScope ForeignActionScope(IWorldElement control, object? target)
        => PressEvent.SameMaker(control, target as IWorldElement) ? default : PermissionEngine.PauseControlUse();

    // Non-press actions use the local user permission gate. Dispose reports a refusal once, after the scope closes.
    protected readonly struct LocalUse : IDisposable
    {
        private readonly InteractionElement? _element;
        private readonly PermissionEngine.ControlUseScope _scope;

        public LocalUse(InteractionElement element)
        {
            _element = element;
            var world = element.Slot?.World;
            _scope = world?.DataModelPermissions?.EnterControlUse(element, world.LocalUser) ?? default;
        }

        public void Dispose()
        {
            if (_element == null)
                return;
            var refused = _scope.Refusal;
            _scope.Dispose();
            _element.TellRefused(null, refused);
        }
    }

    // set after the first refusal notice so dragging a slider across a refusal only shows it once
    private bool _refusalTold;

    // a new run of uses, field focused again, can show the refusal again
    protected void ResetRefusalNotice() => _refusalTold = false;

    private void TellRefused(in UIInteractionContext context, ControlRefusal refused) => TellRefused(context.Actor, refused);

    // only the presser sees it, on their own machine, after the press scope has closed
    private void TellRefused(User? actor, ControlRefusal refused)
    {
        if (refused == ControlRefusal.None || _refusalTold || IsDestroyed)
            return;
        var world = Slot?.World;
        var presser = actor ?? world?.LocalUser;
        if (world == null || world.IsUserspace || presser == null || !ReferenceEquals(presser, world.LocalUser))
            return;
        _refusalTold = true;
        var (title, text) = refused switch
        {
            ControlRefusal.Person => (PersonTitle, PersonText),
            ControlRefusal.Touch => (TouchTitle, TouchText),
            _ => (EditTitle, EditText),
        };
        ToolNotice.Say(world, title.Resolve(), text.Resolve());
    }

    public override void OnAwake()
    {
        base.OnAwake();
        if (Slot != null)
            Slot.ActiveChanged += OnSlotActiveChanged;
    }

    public override void OnDestroy()
    {
        if (Slot != null)
            Slot.ActiveChanged -= OnSlotActiveChanged;
        base.OnDestroy();
    }

    // CanInteract reads Slot.IsActive so the first driver Apply under a hidden panel paints disabled, re-run on the
    // flip
    // ActiveChanged also fires for an ancestors flip -xlinka
    private void OnSlotActiveChanged(Slot slot)
    {
        if (IsDestroyed)
            return;
        ApplyColorDrivers();
    }

    public override void OnChanges()
    {
        base.OnChanges();
        ApplyColorDrivers();
    }

    public override void OnDisabled()
    {
        base.OnDisabled();
        ApplyColorDrivers();
    }

    public override void OnEnabled()
    {
        base.OnEnabled();
        ApplyColorDrivers();
    }

    protected void ApplyColorDrivers()
    {
        foreach (var driver in ColorDrivers)
        {
            driver.Apply(this);
        }
    }
}
