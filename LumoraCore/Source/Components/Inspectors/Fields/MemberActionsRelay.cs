// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Reflection;
using Helio.UI;
using Lumora.Core;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components;

[ComponentCategory("Utility/Inspectors")]
public class MemberActionsRelay : Component
{
    public readonly SyncRef<IWorldElement> TargetMember;

    public MemberActionsRelay()
    {
        TargetMember = new SyncRef<IWorldElement>(this);
    }

    private IField? Field => TargetMember.Target as IField;

    // config-locked members arent edited in-world, reset, break-link and the vector mutators no-op on them
    // or theyd record an undo step for a write the datamodel already refused -xlinka
    private bool IsLocked => TargetMember.Target is SyncElement { IsConfigLocked: true };

    private static readonly float[] ItemFill = { 0.16f, 0.15f, 0.24f, 0.92f };
    private static readonly float[] CancelFill = { 0.30f, 0.30f, 0.32f, 0.92f };

    [SyncMethod]
    public void OnActionsPressed(Button button, UIInteractionContext context)
    {
        var member = TargetMember.Target;
        if (member == null || member.IsDestroyed)
            return;

        var userRoot = context.Actor?.Root?.Slot;
        var menu = UI.ContextMenuSystem.Of(userRoot);
        if (menu == null || menu.IsShown)
            return;

        var page = new UI.ContextMenuPage(ShapeOf(member) is (SkinnedMeshRenderer mesh, int shape) ? mesh.BlendShapeName(shape) ?? InspectorLocale.MemberFallback.Resolve() : (member as ISyncMember)?.Name ?? InspectorLocale.MemberFallback.Resolve());
        var field = Field;

        bool nodes = false;
        if (World != null && Interaction.ScriptNodeTool.ForLocalUser(World) is { } tool && Lumora.Core.Scripting.ScriptFieldNodes.Offers(member).Count > 0)
        {
            tool.PopulateFieldActions(page, member, () => menu.Close());
            nodes = true;
        }

        if (field != null)
        {
            page.AddItem(new UI.ContextMenuItem
            {
                Label = InspectorLocale.ResetDefault.Resolve(),
                Hint = UI.RingHints.ResetDefault.Resolve(),
                IconPath = "refresh",
                Colour = UI.RingColour.ResetDefault,
                FillColor = ItemFill,
                OnPressed = _ => { menu.Close(); ResetToDefault(); },
            });
        }

        if (member is ILinkable linkable && linkable.IsLinked)
        {
            string label = (linkable.IsDriven ? InspectorLocale.BreakDrive : InspectorLocale.BreakLink).Resolve();
            page.AddItem(new UI.ContextMenuItem
            {
                Label = label,
                Hint = UI.RingHints.BreakDrive.Resolve(),
                IconPath = "leave",
                Colour = UI.RingColour.BreakDrive,
                FillColor = ItemFill,
                OnPressed = _ => { menu.Close(); BreakLink(); },
            });
            if (ElementInspector.OwnerOf(linkable.ActiveLink).Component is { IsDestroyed: false } driver)
            {
                page.AddItem(new UI.ContextMenuItem
                {
                    Label = (linkable.IsDriven ? OpenDriverLabel : OpenLinkLabel).Resolve(),
                    Hint = UI.RingHints.OpenDriver.Resolve(),
                    IconPath = "inspect",
                    Colour = UI.RingColour.OpenDriver,
                    FillColor = ItemFill,
                    OnPressed = _ => { menu.Close(); OpenDriver(driver); },
                });
            }
        }

        // vector helpers for float2/3/4 values. floatQ left out on purpose, spreading one quaternion component to all
        // four gives garbage rotations
        // normalize alone would be fine but the rotation editor is euler and raw components just confuse
        var comps = field != null ? VectorFloatFields(field.ValueType) : null;
        if (comps != null)
        {
            var vectorPage = page;
            if (nodes)
            {
                vectorPage = new UI.ContextMenuPage(VectorLabel.Resolve());
                page.AddItem(new UI.ContextMenuItem { Label = VectorLabel.Resolve(), Hint = UI.RingHints.Vector.Resolve(), IconPath = "move", Colour = UI.RingColour.Vector, FillColor = ItemFill, SubPage = vectorPage });
            }
            AddVectorItems(vectorPage, menu, comps);
        }

        page.AddItem(new UI.ContextMenuItem
        {
            Label = InspectorLocale.MenuCancel.Resolve(),
            IconPath = "close",
            Colour = UI.RingColour.Cancel,
            FillColor = CancelFill,
            OnPressed = _ => menu.Close(),
        });

        menu.OpenPage(page, BuildMenuContext(this, context.Actor));
    }

    private static readonly Localization.LocaleText VectorLabel = Localization.LocaleText.Keyed("Inspector.Member.Vector", "Vector");
    private static readonly Localization.LocaleText OpenDriverLabel = Localization.LocaleText.Keyed("Inspector.Member.OpenDriver", "Open Driver");
    private static readonly Localization.LocaleText OpenLinkLabel = Localization.LocaleText.Keyed("Inspector.Member.OpenLink", "Open Link");

    // on this panel a tab on the drivers slot with the driver unfolded, on any other panel the drivers usual inspector
    private void OpenDriver(Component driver)
    {
        if (driver.IsDestroyed || driver.Slot is not { IsDestroyed: false } slot || World == null)
            return;
        if (Slot.GetComponentInParent<SceneInspectorPanel>() is { IsDestroyed: false } panel)
        {
            panel.OpenTab(slot);
            if (!SceneInspectorPanel.IsExpanded(panel.ExpandedComponents, driver.ReferenceID.RawValue))
                panel.ExpandedComponents.Add(driver.ReferenceID.RawValue);
            return;
        }
        ElementInspector.Open(World, driver, Slot.GlobalPosition);
    }

    private void AddVectorItems(UI.ContextMenuPage page, UI.ContextMenuSystem menu, FieldInfo[] comps)
    {
        page.AddItem(new UI.ContextMenuItem
        {
            Label = InspectorLocale.Normalize.Resolve(),
            Hint = UI.RingHints.Normalise.Resolve(),
            Colour = UI.RingColour.Normalise,
            FillColor = ItemFill,
            OnPressed = _ => { menu.Close(); MutateVector(comps, Normalize); },
        });
        page.AddItem(new UI.ContextMenuItem
        {
            Label = InspectorLocale.SetAllAverage.Resolve(),
            Hint = UI.RingHints.Average.Resolve(),
            Colour = UI.RingColour.Average,
            FillColor = ItemFill,
            OnPressed = _ => { menu.Close(); MutateVector(comps, SetAllToAverage); },
        });
        for (int i = 0; i < comps.Length; i++)
        {
            int axis = i; // captured per item
            page.AddItem(new UI.ContextMenuItem
            {
                Label = InspectorLocale.SetAllTo(comps[i].Name.ToUpperInvariant()).Resolve(),
                Hint = UI.RingHints.AllAxes.Resolve(),
                Colour = UI.RingColour.Axes[i],
                FillColor = ItemFill,
                OnPressed = _ => { menu.Close(); MutateVector(comps, v => SetAllToComponent(v, axis)); },
            });
        }
    }

    // menu context aimed at the pressing users laser hand, right hand owns the menu on desktop
    // the edge-close raycast needs a pointer to track or the menu bloody dismisses itself instantly
    // shared by every inspector flow that opens a menu from a UI press
    internal static UI.ContextMenuContext BuildMenuContext(Component source, User? actor)
    {
        Slot? pointer = null;
        var side = Input.Chirality.Right;
        var userRoot = actor?.Root?.Slot;
        if (userRoot != null)
        {
            foreach (var hand in OwnParts.Components<Interaction.HandTool>(userRoot))
            {
                if (hand.Laser == null)
                    continue;
                pointer = hand.Laser.Slot;
                side = hand.Side.Value;
                if (hand.Side.Value == Input.Chirality.Right)
                    break;
            }
        }
        return new UI.ContextMenuContext { Target = source.Slot, Pointer = pointer ?? source.Slot, Side = side };
    }

    // fresh never-initialized twin of the worker. list elements dont resolve cos MemberIndex is the list position
    // NEVER cache into shared WorkerInitInfo, the apply-defaults loop stamps every non-null entry on new instances
    private void ResetToDefault()
    {
        var field = Field;
        if (field == null || field.IsDestroyed || IsLocked)
            return;

        object? def = null;
        if (field is ISyncMember syncMember && field is SyncElement element && element.Parent is Worker worker)
        {
            var info = WorkerInitializer.GetInitInfo(worker.GetType());
            int index = syncMember.MemberIndex;
            if (info.DefaultValues != null && index >= 0 && index < info.DefaultValues.Length)
                def = info.DefaultValues[index];
            def ??= ConstructorDefault(worker.GetType(), index);
        }
        def ??= DefaultForType(field.ValueType);

        object? before = field.BoxedValue;
        field.BoxedValue = def!;
        InspectorUndo.RecordEdit(this, field, before, field.BoxedValue);
    }

    private static object? ConstructorDefault(Type workerType, int memberIndex)
    {
        try
        {
            if (Activator.CreateInstance(workerType) is not Worker twin)
                return null;
            var member = memberIndex >= 0 && memberIndex < twin.SyncMemberCount
                ? twin.GetSyncMember(memberIndex)
                : null;
            // refs excluded, a twins ref default is always null and its boxed form isnt a value
            return member is IField field && member is not ISyncRef ? field.BoxedValue : null;
        }
        catch
        {
            return null; // a ctor that needs world context falls through to the type default
        }
    }

    // releases the incoming drive/link so the member is hand-editable again
    // a link IS a reference member, clearing it records as a normal field edit and undo re-points the link, which re-grants it
    private void BreakLink()
    {
        var member = TargetMember.Target;
        if (member is not ILinkable linkable || member.IsDestroyed || IsLocked)
            return;
        var link = linkable.ActiveLink;
        if (link == null)
            return;

        // a claim showing in a shape weight has no link of its own to clear, so the shape goes on the mesh's left alone list
        // and nothing claims it again on any machine or after the next equip
        if (link is IYieldingLink)
        {
            LeaveShapeAlone(member);
            return;
        }

        if (link is not IField linkField)
        {
            link.ReleaseLink();
            return;
        }
        // a nodes drive is only a copy made from its binding, clear just the drive and the
        // bloody thing is back on the next load
        // undo restores the binding and the drive follows - xlinka
        if (ElementInspector.OwnerOf(link).Component is Scripting.IScriptDrive drive
            && Lumora.Core.Scripting.ScriptDriveLinks.BindingOf(drive, member) is { } binding && binding.IsWriteAllowedQuietly())
        {
            IField bindingField = binding;
            object? bound = bindingField.BoxedValue;
            binding.Target = null!;
            link.ReleaseLink();
            if (binding.Value.IsNull)
                InspectorUndo.Record(this, new FieldEditUndoBatch(bindingField, bound, bindingField.BoxedValue, UndoLocale.BreakDrive, mergeable: false));
            return;
        }
        object? before = linkField.BoxedValue;
        link.ReleaseLink();
        InspectorUndo.RecordEdit(this, linkField, before, linkField.BoxedValue);
    }

    private static (SkinnedMeshRenderer Mesh, int Shape)? ShapeOf(IWorldElement? member)
    {
        if (member is not Sync<float> weight || weight.Parent is not SyncFieldList<float> weights
            || weights.Parent is not SkinnedMeshRenderer mesh || !ReferenceEquals(weights, mesh.BlendShapeWeights))
            return null;
        int shape = weights.IndexOfElement(weight);
        return shape >= 0 ? (mesh, shape) : null;
    }

    private void LeaveShapeAlone(IWorldElement member)
    {
        if (ShapeOf(member) is not (SkinnedMeshRenderer mesh, int shape) || mesh.BlendShapeName(shape) is not { Length: > 0 } name)
            return;
        for (int i = 0; i < mesh.ShapesLeftAlone.Count; i++)
        {
            if (mesh.ShapesLeftAlone[i] == name)
                return;
        }
        var step = ListElementUndoBatch.Add(mesh.ShapesLeftAlone, out var added);
        if (added is not Sync<string> entry)
            return;
        entry.Value = name;
        InspectorUndo.Record(World, step);
    }

    private static object? DefaultForType(Type type)
    {
        // no captured default and a zero quaternion is INVALID, it fucks all the rotation math downstream, so
        // rotations reset to identity
        if (type == typeof(floatQ))
            return floatQ.Identity;
        if (type.IsValueType)
            return Activator.CreateInstance(type);
        return type == typeof(string) ? "" : null;
    }

    // public float fields named x/y/z/w in order, matches the vector value types
    // null when the type isnt vector-shaped, fewer than two components, or is a rotation
    private static FieldInfo[]? VectorFloatFields(Type type)
    {
        if (type == typeof(floatQ))
            return null;
        var found = new List<FieldInfo>(4);
        foreach (var name in new[] { "x", "y", "z", "w" })
        {
            var f = type.GetField(name, BindingFlags.Public | BindingFlags.Instance);
            if (f == null || f.FieldType != typeof(float))
                break;
            found.Add(f);
        }
        return found.Count >= 2 ? found.ToArray() : null;
    }

    // reads the components, runs the transform, writes the whole value back as one undo step
    private void MutateVector(FieldInfo[] comps, Func<float[], float[]?> transform)
    {
        var field = Field;
        if (field == null || field.IsDestroyed || IsLocked)
            return;

        object? working = field.BoxedValue;
        if (working == null)
            return;
        var values = new float[comps.Length];
        for (int i = 0; i < comps.Length; i++)
            values[i] = (float)comps[i].GetValue(working)!;

        var next = transform(values);
        if (next == null)
            return;

        object? before = field.BoxedValue; // separate boxing so the mutation below can't alias it
        for (int i = 0; i < comps.Length; i++)
            comps[i].SetValue(working, next[i]);
        field.BoxedValue = working;
        InspectorUndo.RecordEdit(this, field, before, field.BoxedValue);
    }

    private static float[]? Normalize(float[] v)
    {
        float sum = 0f;
        for (int i = 0; i < v.Length; i++)
            sum += v[i] * v[i];
        float mag = MathF.Sqrt(sum);
        if (mag < 1e-9f)
            return null; // zero vector has no direction to keep
        var result = new float[v.Length];
        for (int i = 0; i < v.Length; i++)
            result[i] = v[i] / mag;
        return result;
    }

    private static float[] SetAllToAverage(float[] v)
    {
        float sum = 0f;
        for (int i = 0; i < v.Length; i++)
            sum += v[i];
        float avg = sum / v.Length;
        var result = new float[v.Length];
        for (int i = 0; i < v.Length; i++)
            result[i] = avg;
        return result;
    }

    private static float[] SetAllToComponent(float[] v, int axis)
    {
        var result = new float[v.Length];
        for (int i = 0; i < v.Length; i++)
            result[i] = v[axis];
        return result;
    }
}
