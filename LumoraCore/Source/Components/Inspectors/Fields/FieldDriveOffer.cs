// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Reflection;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Components.Utility;
using Lumora.Core.Localization;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components;

// the drive goes through a CopyValue on the driven field's own slot as one undo step, and a field a CopyValue already
// drives just takes the new source in that same CopyValue -xlinka
public static class FieldDriveOffer
{
    public static readonly LocaleText Drive = "Inspector.Member.Drive".AsLocale("Drive");
    public static readonly LocaleText DriveWriteBack = "Inspector.Member.DriveWriteBack".AsLocale("Drive with write-back");
    public static readonly LocaleText Cancel = "Inspector.Member.DriveCancel".AsLocale("Cancel");
    public static readonly LocaleText Self = "Inspector.Member.DriveSelf".AsLocale("a field cannot drive itself");
    public static readonly LocaleText NoFit = "Inspector.Member.DriveNoFit".AsLocale("a {0} field cannot drive a {1} field");
    public static readonly LocaleText NotDrivable = "Inspector.Member.DriveNotDrivable".AsLocale("{0} values cannot be driven from a field");
    public static readonly LocaleText DrivenElse = "Inspector.Member.DrivenElse".AsLocale("something else drives this field; break that drive first");
    public static readonly LocaleText Refused = "Inspector.Member.DriveRefused".AsLocale("not allowed to drive this field here");

    private static readonly float[] ItemFill = { 0.16f, 0.15f, 0.24f, 0.92f };
    private static readonly float[] CancelFill = { 0.30f, 0.30f, 0.32f, 0.92f };

    public static IField? CardField(IGrabbable item, out ReferenceGrip? card)
    {
        card = item is Component { Slot: { IsDestroyed: false } slot } ? slot.GetComponent<ReferenceGrip>() : null;
        return card?.Target.Target is IField { IsDestroyed: false } field && field is not ISyncRef ? field : null;
    }

    public static LocaleText RefusalFor(IField source, IField target)
    {
        if (ReferenceEquals(source, target))
            return Self;
        if (source.ValueType != target.ValueType)
            return NoFit.WithArgs(ValueCardConversion.TypeName(source.ValueType), ValueCardConversion.TypeName(target.ValueType));
        if (!DrivenValueTypes.IsPrimitive(target.ValueType))
            return NotDrivable.WithArgs(ValueCardConversion.TypeName(target.ValueType));
        // a face part's claim showing in the field steps aside for a drive, there is nothing to break first
        if (target is ILinkable { IsLinked: true } linked && linked.ActiveLink is not IYieldingLink && CopyValueOf(linked) == null)
            return DrivenElse;
        return LocaleText.Empty;
    }

    public static bool Open(Component near, IField source, IField target)
    {
        var world = near.World;
        var menu = UI.ContextMenuSystem.Of(world?.LocalUser?.Root?.Slot);
        if (menu == null)
            return false;
        if (menu.IsShown)
            menu.Close();
        var page = new UI.ContextMenuPage(InspectorUI.MemberDisplayName((ISyncMember)target));
        page.AddItem(new UI.ContextMenuItem
        {
            Label = Drive.Resolve(),
            Hint = UI.RingHints.DriveField.Resolve(),
            IconPath = "forward",
            Colour = UI.RingColour.NodeDrive,
            FillColor = ItemFill,
            OnPressed = _ => { menu.Close(); Apply(near, source, target, writeBack: false); },
        });
        page.AddItem(new UI.ContextMenuItem
        {
            Label = DriveWriteBack.Resolve(),
            Hint = UI.RingHints.DriveBack.Resolve(),
            IconPath = "refresh",
            Colour = UI.RingColour.DriveBack,
            FillColor = ItemFill,
            OnPressed = _ => { menu.Close(); Apply(near, source, target, writeBack: true); },
        });
        page.AddItem(new UI.ContextMenuItem
        {
            Label = Cancel.Resolve(),
            IconPath = "close",
            Colour = UI.RingColour.Cancel,
            FillColor = CancelFill,
            OnPressed = _ => menu.Close(),
        });
        menu.OpenPage(page, MemberActionsRelay.BuildMenuContext(near, world!.LocalUser));
        return true;
    }

    public static void Apply(Component near, IField source, IField target, bool writeBack)
    {
        if (source.IsDestroyed || target.IsDestroyed || !RefusalFor(source, target).IsEmpty)
            return;
        var slot = ElementInspector.OwnerOf(target).Slot;
        if (slot == null || slot.IsDestroyed)
            return;
        try
        {
            ApplyMethod.MakeGenericMethod(target.ValueType).Invoke(null, new object[] { near, slot, source, target, writeBack });
        }
        catch (TargetInvocationException ex) when (ex.InnerException is UnauthorizedAccessException or InvalidOperationException)
        {
            ToolNotice.Say(near.World, ValueCardConversion.NotTaken.Resolve(), Refused.Resolve());
        }
    }

    private static readonly MethodInfo ApplyMethod = typeof(FieldDriveOffer).GetMethod(nameof(ApplyTyped), BindingFlags.NonPublic | BindingFlags.Static)!;

    private static void ApplyTyped<T>(Component near, Slot slot, IField source, IField target, bool writeBack)
    {
        if (target is ILinkable linkable && CopyValueOf(linkable) is CopyValue<T> existing)
        {
            // already driven by a CopyValue so swap its source, two field edits in one step
            var manager = UndoManager.ForLocalUser(near.World);
            using var batch = manager != null ? manager.BeginBatch(Drive) : default;
            IField sourceRef = existing.Source;
            object? before = sourceRef.BoxedValue;
            existing.Source.Target = (IField<T>)source;
            InspectorUndo.RecordEdit(near, sourceRef, before, sourceRef.BoxedValue);
            bool wasBack = existing.WriteBack.Value;
            existing.WriteBack.Value = writeBack;
            InspectorUndo.RecordEdit(near, existing.WriteBack, wasBack, existing.WriteBack.Value);
            return;
        }
        var copy = slot.AttachComponent<CopyValue<T>>();
        copy.Source.Target = (IField<T>)source;
        copy.WriteBack.Value = writeBack;
        copy.Target.DriveTarget((IField<T>)target);
        ComponentUndo.RecordAttach(near, copy);
    }

    public static Component? CopyValueOf(ILinkable field)
        => ElementInspector.OwnerOf(field.ActiveLink).Component is { IsDestroyed: false } owner
           && owner.GetType().IsGenericType && owner.GetType().GetGenericTypeDefinition() == typeof(CopyValue<>)
            ? owner
            : null;
}
