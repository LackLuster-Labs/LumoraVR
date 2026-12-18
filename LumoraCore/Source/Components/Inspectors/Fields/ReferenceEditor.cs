// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Helio.UI;
using Lumora.Core;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components;

[ComponentCategory("Utility/Inspectors")]
public class ReferenceEditor : EditorRow, IGripReceiver, IGripSource
{
    private readonly SyncRef<Text> _targetText;
    private readonly SyncRef<IField<color>> _targetTint;
    private readonly SyncRef<Slot> _pullArea = new();

    public ReferenceEditor()
    {
        _targetText = new SyncRef<Text>(this);
        _targetTint = new SyncRef<IField<color>>(this);
    }

    private ISyncRef? Ref => TargetMember.Target as ISyncRef;

    protected override void BuildUI(UIBuilder ui)
    {
        // pull a card, open it as a tab, the target, clear. each a clear button with its icon, the target a well
        _pullArea.Target = InspectorLook.Tool(ui, "grip-dots", OnPullPressed, InspectorUI.AccentColor).Slot;
        InspectorLook.Tool(ui, "up", OnOpenPressed, InspectorLook.Dim);

        ui.PushStyle();
        ui.FlexibleWidth(1f);
        var targetButton = ui.Button("", OnTargetPressed);
        var text = targetButton.Slot.GetComponentInChildren<Text>();
        if (text != null)
        {
            InspectorUI.FillParent(text.RectTransform!);
            text.HorizontalAlignment.Value = TextHorizontalAlignment.Center;
            text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
            // target labels embed slot names which are user content with style tags, null/invalid render italic
            text.RichText.Value = true;
            // component on slot names wrap to three lines in a long pane and ran into the row below, the words shrink
            // to fit the well instead and anything still too long ends in an ellipsis - xlinka
            text.WordWrap.Value = true;
            text.AutoSizeVertical.Value = true;
            text.AutoSizeFloor.Value = 9f;
            text.Ellipsis.Value = true;
            _targetText.Target = text;
        }
        var backing = targetButton.Slot.GetComponent<Image>();
        if (backing != null)
            backing.CornerRadius.Value = InspectorLook.WellRadius;
        _targetTint.Target = backing?.Tint!;
        BindStateTint(backing?.Tint, InspectorUI.RowColor);
        ui.PopStyle();

        InspectorLook.Tool(ui, "close", OnClearPressed, InspectorLook.Dim, size: 11f);  // null the reference
    }

    [SyncMethod]
    public void OnPullPressed(Button button, UIInteractionContext context)
    {
        if (InspectorAccessView.Refuses(TargetMember.Target, InspectorAccessView.Actor(World, context.Actor)))
            return;
        var target = Ref?.Target;
        if (target == null || target.IsDestroyed || World == null)
            return;
        var head = World.LocalUser?.Root?.HeadSlot;
        float3 point = context.WorldPoint;
        float3 offset = head != null && (head.GlobalPosition - point).LengthSquared > 1e-6f
            ? (head.GlobalPosition - point).Normalized * 0.25f
            : float3.Up * 0.1f;
        ReferenceGrip.Spawn(World, target, point + offset, BoundMethod());
    }

    // grip on the handle or the readout hands over a card for the reference's CURRENT TARGET, the open and clear
    // buttons hand over nothing. an action hands over a method card so it can be dropped on another action
    public IGrabbable? TryCreateProxy(Grabber grabber, in float3 spawnPoint)
    {
        if (InspectorAccessView.Refuses(TargetMember.Target, InspectorAccessView.Actor(World)))
            return null;
        var target = Ref?.Target;
        if (target == null || target.IsDestroyed || World == null)
            return null;
        if (!ReferenceGripSource.ContainsPoint(_pullArea.Target, spawnPoint)
            && !ReferenceGripSource.ContainsPoint(_targetText.Target?.Slot?.Parent, spawnPoint))
            return null;
        return ReferenceGrip.Spawn(World, target, spawnPoint, BoundMethod());
    }

    private string? BoundMethod()
        => Ref is ISyncDelegate action && !string.IsNullOrEmpty(action.MethodName) ? action.MethodName : null;

    // opens the target as a tab in this panel, component targets pre-expanded
    // on any other panel like material, user or collider it opens the targets usual inspector
    [SyncMethod]
    public void OnOpenPressed(Button button, UIInteractionContext context)
    {
        if (InspectorAccessView.Refuses(TargetMember.Target, InspectorAccessView.Actor(World, context.Actor)))
            return;
        var panel = Slot.GetComponentInParent<SceneInspectorPanel>();
        if (panel == null)
        {
            OpenOffPanel(context);
            return;
        }
        var target = Ref?.Target;
        var slot = target as Slot ?? (target as Component)?.Slot;
        if (slot == null || slot.IsDestroyed)
            return;
        panel.OpenTab(slot);
        if (target is Component component
            && !SceneInspectorPanel.IsExpanded(panel.ExpandedComponents, component.ReferenceID.RawValue))
            panel.ExpandedComponents.Add(component.ReferenceID.RawValue);
    }

    // a held card assigns, an empty hand selects the target here
    [SyncMethod]
    public void OnTargetPressed(Button button, UIInteractionContext context)
    {
        if (InspectorAccessView.Refuses(TargetMember.Target, InspectorAccessView.Actor(World, context.Actor)))
            return;
        _refusedThisPress = false;
        if (TryConsumeHeldProxy(context.Actor) || _refusedThisPress)
            return;

        var panel = Slot.GetComponentInParent<SceneInspectorPanel>();
        if (panel == null)
        {
            OpenOffPanel(context);
            return;
        }
        var target = Ref?.Target;
        var jumpTo = target as Slot ?? (target as Component)?.Slot;
        if (jumpTo == null || jumpTo.IsDestroyed)
            return;
        panel.Selected.Target = jumpTo;
    }

    private void OpenOffPanel(UIInteractionContext context)
    {
        var target = Ref?.Target;
        if (target != null && !target.IsDestroyed && World != null)
            ElementInspector.Open(World, target, context.WorldPoint);
    }

    protected override void RefreshDisplay()
    {
        var text = _targetText.Target;
        if (text == null || text.IsDestroyed)
            return;

        if (!_refusal.IsEmpty && World != null && World.Time.TotalTime < _refusalUntil)
        {
            LocaleTextRegistry.Bind(text, InspectorPartsLocale.CantUse(in _refusal));
            text.Color.Value = Lumora.Core.Components.UI.DashTheme.Warning;
        }
        else
        {
            _refusal = LocaleText.Empty;
            LocaleTextRegistry.Bind(text, Describe(Ref));
            text.Color.Value = Ref?.Target == null ? InspectorUI.MutedColor : InspectorUI.TextColor;
        }

        // state color can change without the VALUE changing, attaching a drive writes no value
        // the tint component handles updates, this only sets a fresh row right
        var backingTint = _targetTint.Target;
        if (backingTint != null && !backingTint.IsDestroyed)
            InspectorUI.ApplyStateTint(backingTint, FieldStateColor(InspectorUI.RowColor));
    }

    // readout is <name> on <component> on <slot>, a slot shows its name, a component its type and slot, a member
    // its name, component and slot
    // empty and gone show as italic states not a blank button - xlinka
    private static LocaleText Describe(ISyncRef? reference)
    {
        // the reference MEMBER itself is gone, component destroyed under an open panel, not just empty
        if (reference == null || (reference is IWorldElement element && element.IsDestroyed))
            return InspectorPartsLocale.TargetInvalid;

        if (reference is ISyncDelegate action)
            return DescribeAction(action, reference.Target);

        var target = reference.Target;
        if (target == null)
            return InspectorPartsLocale.TargetNull;
        return DescribeTarget(target);
    }

    // the method then its target, the target named the same way as on any other row here
    private static LocaleText DescribeAction(ISyncDelegate action, IWorldElement? target)
    {
        var method = action.MethodName;
        if (string.IsNullOrEmpty(method))
            return InspectorPartsLocale.TargetNull;
        if (target != null && !target.IsDestroyed)
            return TargetLine(target, method);
        if (action.StaticType != null)
            return InspectorPartsLocale.ActionStatic(method);
        return InspectorPartsLocale.ActionUnbound(method);
    }

    private static LocaleText DescribeTarget(IWorldElement target) => TargetLine(target, null);

    // with a method it names the action on the target, one line either way so a language can order it whole
    private static LocaleText TargetLine(IWorldElement target, string? method)
    {
        if (target is Slot targetSlot)
        {
            var named = string.IsNullOrEmpty(targetSlot.SlotName.Value)
                ? InspectorPartsLocale.TargetUnnamed
                : LocaleText.Plain(targetSlot.SlotName.Value);
            return method == null ? named : InspectorPartsLocale.ActionOn(method, in named);
        }

        var component = target as Component ?? FindOwningComponent(target);
        var slot = component?.Slot ?? FindOwningSlot(target);

        string name = target is ISyncMember member
            ? InspectorUI.MemberDisplayName(member)
            : EditorRowBuilder.NiceTypeName(target.GetType());

        if (component != null && !ReferenceEquals(component, target))
        {
            string type = EditorRowBuilder.NiceTypeName(component.GetType());
            string where = slot?.SlotName.Value ?? "";
            return method == null
                ? InspectorPartsLocale.OnComponent(name, type, where)
                : InspectorPartsLocale.ActionOnPart(method, name, type, where);
        }
        if (slot != null)
        {
            return method == null
                ? InspectorPartsLocale.On(name, slot.SlotName.Value)
                : InspectorPartsLocale.ActionOnSlotPart(method, name, slot.SlotName.Value);
        }
        return method == null ? LocaleText.Plain(name) : InspectorPartsLocale.ActionOn(method, LocaleText.Plain(name));
    }

    private static Component? FindOwningComponent(IWorldElement? element)
    {
        while (element != null)
        {
            if (element is Component component)
                return component;
            element = (element as SyncElement)?.Parent;
        }
        return null;
    }

    private static Slot? FindOwningSlot(IWorldElement? element)
    {
        while (element != null)
        {
            if (element is Slot slot)
                return slot;
            if (element is Component component)
                return component.Slot;
            element = (element as SyncElement)?.Parent;
        }
        return null;
    }

    [SyncMethod]
    public void OnClearPressed(Button button, UIInteractionContext context)
    {
        var reference = Ref;
        if (reference == null)
            return;
        if (DropRefusal() is { } refused)
        {
            ShowRefusal(refused);
            return;
        }
        object? before = Field?.BoxedValue;
        reference.Clear();
        if (Field is { } field && !Equals(before, field.BoxedValue))
            InspectorUndo.RecordEditStep(this, field, before, field.BoxedValue);
        RefreshDisplay();
    }

    // grip released or primary pressed over this row while holding cards or assets, assign the first that fits
    public bool TryReceiveProxy(IReadOnlyList<IGrabbable> held, Grabber grabber)
    {
        var reference = Ref;
        if (reference == null)
            return false;
        // a driven reference belongs to its drive, a drop would get silently reverted
        if (DropRefusal() is { } refused)
        {
            if (HoldsCard(held))
                ShowRefusal(refused);
            return false;
        }
        if (reference is ISyncDelegate action)
            return TryReceiveAction(action, held, grabber);

        bool meshField = MeshSource.IsMeshField(reference);
        bool assetField = !meshField && HeldAsset.IsAssetField(reference);
        var refusal = LocaleText.Empty;
        for (int i = 0; i < held.Count; i++)
        {
            if (held[i] is not Component component || component.Slot == null)
                continue;
            var proxy = component.Slot.GetComponent<ReferenceGrip>();
            var valueCard = proxy == null ? component.Slot.GetComponent<ValueGrip>() : null;
            object? before = Field?.BoxedValue;
            if (valueCard != null)
            {
                // a card off a field's name still names the field, only that exact field, no slot or owner fallback
                if (valueCard.From is not { IsDestroyed: false } from)
                {
                    Keep(ref refusal, ValueCardConversion.NotReference);
                    continue;
                }
                if (!TrySetGuarded(reference, from, out var why))
                {
                    Keep(ref refusal, why.IsEmpty ? ValueCardConversion.NoFit.WithArgs(ValueCardConversion.TypeName(from.GetType()),
                        ValueCardConversion.TypeName(reference.TargetType)) : why);
                    continue;
                }
            }
            else if (proxy == null && Audio.AudioSourceDrop.IsSourceField(reference))
            {
                if (!TryAssign(reference, component.Slot, out var why))
                {
                    Keep(ref refusal, why);
                    continue;
                }
            }
            else if (proxy == null)
            {
                var carried = HeldAsset.CarriedBy(component.Slot, reference);
                if (meshField && carried is Component candidate && MeshSource.FeedsBack(reference, candidate) is { } loop)
                {
                    Keep(ref refusal, loop);
                    continue;
                }
                var setRefusal = LocaleText.Empty;
                if (carried == null || !TrySetGuarded(reference, carried, out setRefusal))
                {
                    if (meshField)
                        Keep(ref refusal, HeldAsset.MeshRefusal(component.Slot, reference));
                    else if (assetField)
                        Keep(ref refusal, setRefusal.IsEmpty ? HeldAsset.CarriesNo(component.Slot.SlotName.Value, reference) : setRefusal);
                    continue;
                }
            }
            else if (proxy.Target.Target is not { } element)
            {
                Keep(ref refusal, InspectorPartsLocale.CardEmpty);
                continue;
            }
            else if (!TryAssign(reference, element, out var why))
            {
                Keep(ref refusal, why.IsEmpty ? ValueCardConversion.NoFit.WithArgs(ValueCardConversion.TypeName(element.GetType()),
                    ValueCardConversion.TypeName(reference.TargetType)) : why);
                continue;
            }

            if (Field is { } field && !Equals(before, field.BoxedValue))
                InspectorUndo.RecordEditStep(this, field, before, field.BoxedValue);
            _refusal = LocaleText.Empty;
            RefreshDisplay();
            proxy?.Consume(held[i], grabber);
            valueCard?.Consume(held[i], grabber);
            return true;
        }
        if (!refusal.IsEmpty)
            ShowRefusal(in refusal);
        return false;
    }

    // the first reason wins, later cards in the same hand don't talk over it
    private static void Keep(ref LocaleText refusal, in LocaleText why)
    {
        if (refusal.IsEmpty)
            refusal = why;
    }

    // an action takes cards only. a method card sets target and method together, a card for a slot or component
    // keeps the method when the new target has it with the same signature. a refusal writes nothing -xlinka
    private bool TryReceiveAction(ISyncDelegate action, IReadOnlyList<IGrabbable> held, Grabber grabber)
    {
        var refusal = LocaleText.Empty;
        for (int i = 0; i < held.Count; i++)
        {
            if (held[i] is not Component component || component.Slot == null)
                continue;
            var proxy = component.Slot.GetComponent<ReferenceGrip>();
            if (proxy == null)
            {
                if (component.Slot.GetComponent<ValueGrip>() != null)
                    Keep(ref refusal, InspectorPartsLocale.ActionNotMethod);
                continue;
            }
            if (proxy.Target.Target is not { IsDestroyed: false } element)
            {
                Keep(ref refusal, InspectorPartsLocale.CardEmpty);
                continue;
            }
            object? before = Field?.BoxedValue;
            if (!TryAssignAction(action, element, proxy.Method.Value, out var why))
            {
                Keep(ref refusal, why);
                continue;
            }
            if (Field is { } field && !Equals(before, field.BoxedValue))
                InspectorUndo.RecordEditStep(this, field, before, field.BoxedValue);
            _refusal = LocaleText.Empty;
            RefreshDisplay();
            proxy.Consume(held[i], grabber);
            return true;
        }
        if (!refusal.IsEmpty)
            ShowRefusal(in refusal);
        return false;
    }

    internal static bool TryAssignAction(ISyncDelegate action, IWorldElement element, string? cardMethod, out LocaleText refusal)
    {
        refusal = LocaleText.Empty;
        if (action is IWorldElement owner && owner.World != null && element.World != owner.World)
        {
            refusal = InspectorPartsLocale.OtherWorld;
            return false;
        }
        if (!string.IsNullOrEmpty(cardMethod))
        {
            if (TryBindGuarded(action, element, cardMethod, out refusal))
                return true;
            if (refusal.IsEmpty)
                refusal = InspectorPartsLocale.ActionCardNoFit(cardMethod);
            return false;
        }
        var method = action.MethodName;
        if (string.IsNullOrEmpty(method))
        {
            refusal = InspectorPartsLocale.ActionNoMethod;
            return false;
        }
        foreach (var candidate in ActionCandidates(element))
        {
            if (!action.CanBind(candidate, method))
                continue;
            return TryBindGuarded(action, candidate, method, out refusal);
        }
        refusal = InspectorPartsLocale.ActionMissing(DescribeTarget(element), method);
        return false;
    }

    // most direct first, the element, then a slot's components in order, then the component a member sits on
    private static IEnumerable<IWorldElement> ActionCandidates(IWorldElement element)
    {
        yield return element;
        if (element is Slot slot)
        {
            foreach (var component in slot.GetAllComponents())
                yield return component;
            yield break;
        }
        if (element is not Component && FindOwningComponent(element) is { } owner)
            yield return owner;
    }

    // a gate that refuses the write throws nothing, so the binding is read back before it counts
    private static bool TryBindGuarded(ISyncDelegate action, IWorldElement target, string method, out LocaleText refusal)
    {
        refusal = LocaleText.Empty;
        try
        {
            if (!action.TryBind(target, method))
                return false;
            if (action is ISyncRef bound && ReferenceEquals(bound.Target, target) && action.MethodName == method)
                return true;
            refusal = ValueCardConversion.Refused;
            return false;
        }
        catch (System.Exception ex)
        {
            Logging.Logger.Debug($"ReferenceEditor: cannot bind {method} on {target.GetType().Name} - {ex.Message}");
            if (ex.Message.Contains("local", System.StringComparison.OrdinalIgnoreCase))
                refusal = InspectorPartsLocale.OnlyYours;
            return false;
        }
    }

    private const float RefusalSeconds = 4f;
    private LocaleText _refusal;
    private double _refusalUntil;
    private bool _refusedThisPress;

    // a string reason comes from the base rules already in this machine's words
    private void ShowRefusal(in LocaleText reason)
    {
        if (World == null)
            return;
        _refusal = reason;
        _refusalUntil = World.Time.TotalTime + RefusalSeconds;
        _refusedThisPress = true;
        if (!RowCanSay(_targetText.Target))
        {
            SayOnNotice(reason.Resolve());
            return;
        }
        RefreshDisplay();
        World.RunInSeconds(RefusalSeconds + 0.1f, () =>
        {
            if (!IsDestroyed)
                RefreshDisplay();
        });
    }

    // why a mesh field refused the last card or object, null if it didn't
    public string? LastRefusal => _refusal.IsEmpty ? null : _refusal.Resolve();

    private bool TryConsumeHeldProxy(User? actor)
    {
        var root = actor?.Root?.Slot;
        if (root == null)
            return false;
        var grabbers = new List<Grabber>();
        CollectGrabbers(root, grabbers);
        foreach (var grabber in grabbers)
        {
            // snapshot, a successful receive releases and destroys the card and mutates the hold list
            if (!grabber.IsHoldingObjects)
                continue;
            var held = new List<IGrabbable>(grabber.GrabbedObjects);
            if (TryReceiveProxy(held, grabber))
                return true;
        }
        return false;
    }

    private static void CollectGrabbers(Slot slot, List<Grabber> result)
    {
        var grabber = slot.GetComponent<Grabber>();
        if (grabber != null)
            result.Add(grabber);
        foreach (var child in slot.Children)
            CollectGrabbers(child, result);
    }

    // order matters, a slot card can satisfy several rungs and the most direct has to win -xlinka
    internal static bool TryAssign(ISyncRef reference, IWorldElement element) => TryAssign(reference, element, out _);

    internal static bool TryAssign(ISyncRef reference, IWorldElement element, out LocaleText refusal)
    {
        refusal = LocaleText.Empty;
        if (MeshSource.IsMeshField(reference))
            return TryAssignMesh(reference, element, out refusal);
        if (Audio.AudioSourceDrop.IsSourceField(reference))
        {
            var source = Audio.AudioSourceDrop.SourceFor(reference, element, out var why);
            if (why is { } said)
                refusal = said;
            return source != null && TrySetGuarded(reference, source, out refusal);
        }
        if (TrySetGuarded(reference, element))
            return true;
        if (element is ISyncRef sourceRef && sourceRef.Target != null && TrySetGuarded(reference, sourceRef.Target))
            return true;
        if (element is Slot slot)
        {
            if (TrySetGuarded(reference, slot.ActiveSelf))
                return true;
            foreach (var component in slot.GetAllComponents())
            {
                if (TrySetGuarded(reference, component))
                    return true;
            }
        }
        if (element is Component owner && TrySetGuarded(reference, owner.Slot))
            return true;
        // a card for one part of an object on an asset field gives the asset that object carries
        // so a card pulled from a sound's player still gives its clip
        if (element is Component part && part.Slot is { IsDestroyed: false } partSlot
            && HeldAsset.IsAssetField(reference) && HeldAsset.OnSlot(partSlot, reference) is { } asset
            && TrySetGuarded(reference, asset))
            return true;
        return false;
    }

    private static bool TryAssignMesh(ISyncRef reference, IWorldElement element, out LocaleText refusal)
    {
        bool keeps = MeshSource.KeepsRenderers(reference);
        if (element is ISyncRef inner && inner.Target != null)
            element = inner.Target;

        Component? candidate = null;
        refusal = LocaleText.Empty;
        switch (element)
        {
            case Slot slot:
                candidate = MeshSource.OnSlot(slot, keeps);
                if (candidate == null)
                    refusal = InspectorPartsLocale.NoMesh(slot.SlotName.Value);
                break;
            case Component component:
                candidate = MeshSource.Accepted(component, keeps);
                if (candidate == null)
                {
                    if (MeshSource.Refusal(component, keeps) is { } why)
                        refusal = why;
                    if (!MeshSource.IsMesh(component) && !MeshSource.IsRenderer(component)
                        && MeshSource.OnSlot(component.Slot, keeps) is { } onSlot)
                    {
                        candidate = onSlot;
                        refusal = LocaleText.Empty;
                    }
                }
                break;
            default:
                refusal = InspectorPartsLocale.NotAMesh(element.GetType().Name);
                break;
        }
        if (candidate == null)
            return false;
        if (MeshSource.FeedsBack(reference, candidate) is { } loop)
        {
            refusal = loop;
            return false;
        }
        if (TrySetGuarded(reference, candidate))
            return true;
        refusal = InspectorPartsLocale.FieldWontTake;
        return false;
    }

    // TrySet checks type but the assignment can still throw on world or locality rules
    // refused writes dont throw either so a quiet return doesnt mean the bloody card was accepted - xlinka
    private static bool TrySetGuarded(ISyncRef reference, IWorldElement? element) => TrySetGuarded(reference, element, out _);

    private static bool TrySetGuarded(ISyncRef reference, IWorldElement? element, out LocaleText refusal)
    {
        refusal = LocaleText.Empty;
        if (element == null || element.IsDestroyed)
            return false;
        if (reference is IWorldElement owner && owner.World != null && element.World != owner.World)
        {
            refusal = InspectorPartsLocale.OtherWorld;
            return false;
        }
        try
        {
            if (!reference.TrySet(element))
                return false;
            if (reference is ILinkable { IsHooked: true } || ReferenceEquals(reference.Target, element))
                return true;
            refusal = ValueCardConversion.Refused;
            return false;
        }
        catch (System.Exception ex)
        {
            Logging.Logger.Debug($"ReferenceEditor: cannot assign {element.GetType().Name} - {ex.Message}");
            if (ex.Message.Contains("local", System.StringComparison.OrdinalIgnoreCase))
                refusal = InspectorPartsLocale.OnlyYours;
            return false;
        }
    }
}
