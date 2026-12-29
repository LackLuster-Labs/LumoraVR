// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Gizmos;
using Lumora.Core.Components.UI;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Physics;
using Lumora.Core.Assets;

namespace Lumora.Core.Components;

[ComponentCategory("Utility/Inspectors")]
public sealed class ReflectionWizard : Component, IInspectorActionHandler
{
    public readonly SyncRef<Slot> Root;
    public readonly Sync<bool> IncludeDisabled;
    public readonly Sync<int> SelectedIndex;

    private readonly SyncRef<Slot> _listContent;
    private readonly Sync<int> _revision;
    private readonly Sync<int> _builtRevision;
    // the host builds the page, so an audit asked for on a guest is a count the host runs it from
    private readonly Sync<int> _auditAsked;
    private int _auditShown;

    private const float RowHeight = 28f;
    private const string TestSphereName = "ProbeTestSphere";
    private const int TempLayer = 1 << 2;

    private readonly List<ReflectionProbe> _probes = new();
    private readonly List<LocaleText> _audit = new();

    public ReflectionWizard()
    {
        Root = new SyncRef<Slot>(this);
        IncludeDisabled = new Sync<bool>(this, false);
        SelectedIndex = new Sync<int>(this, -1);
        _listContent = new SyncRef<Slot>(this);
        _revision = new Sync<int>(this, 0);
        _builtRevision = new Sync<int>(this, -1);
        _auditAsked = new Sync<int>(this, 0);
    }

    public static ReflectionWizard Spawn(World world)
    {
        if (world?.RootSlot == null)
            return null!;

        var panelSlot = world.RootSlot.AddSlot("Reflection Probes");
        panelSlot.Persistent.Value = false;
        panelSlot.Tag.Value = "Developer";
        // canvas units are slot units, at scale 1 this panel is hundreds of metres across -xlinka
        InspectorSpawnPose.PlaceInFront(panelSlot, world, InspectorUI.PanelScale);

        var wizard = panelSlot.AttachComponent<ReflectionWizard>();
        wizard.Root.Target = world.RootSlot;
        return wizard;
    }

    public override void OnAttach()
    {
        base.OnAttach();

        var theme = Slot.GetOrAttachComponent<UITheme>();

        var shell = Slot.GetOrAttachComponent<PanelShell>();
        shell.SetTitle(WizardLocale.ProbeTitle);
        shell.Size.Value = new float2(660f, 1000f);
        theme.ApplyTo(shell);
        shell.RebuildContent(BuildLayout);
    }

    private void BuildLayout(UIBuilder ui)
    {
        var page = ui.Current;
        InspectorUI.ApplyTheme(ui, Slot);

        var vLayout = page.AttachComponent<VerticalLayout>();
        vLayout.Spacing.Value = 6f;
        vLayout.PaddingLeft.Value = 6f;
        vLayout.PaddingRight.Value = 6f;
        vLayout.PaddingTop.Value = 6f;
        vLayout.PaddingBottom.Value = 6f;
        vLayout.StretchWidth.Value = true;
        vLayout.StretchHeight.Value = false;

        var host = page.AddSlot("List");
        host.AttachComponent<RectTransform>();
        var hostLE = host.AttachComponent<LayoutElement>();
        hostLE.FlexibleHeight.Value = 1f;
        hostLE.MinHeight.Value = 260f;

        var scrollUi = new UIBuilder(host);
        InspectorUI.ApplyTheme(scrollUi, Slot);
        var scroll = scrollUi.ScrollRect(out var content, null, InspectorUI.PaneColor);
        scroll.RowsActOnRelease.Value = true;
        InspectorUI.FillParent(scroll.Slot.GetComponent<RectTransform>()!);

        var contentLayout = content.Slot.AttachComponent<VerticalLayout>();
        contentLayout.Spacing.Value = 2f;
        contentLayout.StretchWidth.Value = true;
        contentLayout.StretchHeight.Value = false;
        _listContent.Target = content.Slot;
    }

    public override void OnChanges()
    {
        base.OnChanges();
        if (World?.IsAuthority != true)
            return;
        using var keep = World.DataModelPermissions?.EnterUiUpkeep(this);
        if (_builtRevision.Value == _revision.Value)
            return;
        _builtRevision.Value = _revision.Value;
        Rebuild();
    }

    private void Dirty() => _revision.Value++;

    private void Rebuild()
    {
        var container = _listContent.Target;
        if (container == null || container.IsDestroyed)
            return;
        container.DestroyChildren();

        CollectProbes();
        if (_auditShown != _auditAsked.Value)
        {
            _auditShown = _auditAsked.Value;
            RunAudit();
        }

        BuildWorldState(container);
        BuildActions(container);
        BuildProbeList(container);
        BuildSelectedDetail(container);
        BuildAudit(container);
    }

    private void CollectProbes()
    {
        _probes.Clear();
        var root = Root.Target ?? World?.RootSlot;
        if (root == null || root.IsDestroyed)
            return;

        foreach (var probe in root.GetComponentsInChildren<ReflectionProbe>())
        {
            if (probe == null || probe.IsDestroyed)
                continue;
            if (!IncludeDisabled.Value && !probe.Enabled.Value)
                continue;
            _probes.Add(probe);
        }
    }

    private void BuildWorldState(Slot container)
    {
        WindowLook.Section(container, WizardLocale.ProbeWorld, Slot);

        AddInfo(container, "Reflections",
            EngineSettings.ReflectionsEnabled ? WizardLocale.ReflectionsOn : WizardLocale.ReflectionsOff,
            EngineSettings.ReflectionsEnabled ? InspectorUI.TextColor : InspectorLook.Danger);

        // the sky is the only other specular source and every shipped template uses the gradient skybox whose hook
        // keeps sky reflections off
        // so a probe is usually the ONLY reflection in the world, when it fails theres fuck all left
        var world = World;
        bool skyReflects = false;
        string? skyLabel = null;
        if (world?.RootSlot != null)
        {
            var gradient = world.RootSlot.GetComponentInChildren<GradientSkybox>();
            var skybox = world.RootSlot.GetComponentInChildren<Skybox>();
            if (skybox != null)
            {
                skyLabel = "Skybox";
                skyReflects = skybox.ReflectionsFromSky.Value;
            }
            else if (gradient != null)
            {
                skyLabel = "GradientSkybox";
                skyReflects = false;
            }
        }
        var sky = skyLabel == null ? WizardLocale.SkyNone
            : skyReflects ? WizardLocale.SkyReflects(skyLabel) : WizardLocale.SkyNoReflection(skyLabel);
        AddInfo(container, "Sky", sky, skyReflects ? InspectorUI.TextColor : InspectorUI.MutedColor);

        AddInfo(container, "Probes found", WizardLocale.ProbesFound(_probes.Count),
            _probes.Count > 0 ? InspectorUI.TextColor : InspectorUI.MutedColor);

        int always = 0;
        foreach (var probe in _probes)
        {
            if (probe.UpdateMode.Value == ProbeUpdateMode.Always)
                always++;
        }
        AddInfo(container, "Always-update", WizardLocale.AlwaysUpdate(always),
            always == 0 ? InspectorUI.TextColor : InspectorLook.Danger);
    }

    private void BuildActions(Slot container)
    {
        WindowLook.Section(container, WizardLocale.Actions, Slot);
        AddButton(container, WizardLocale.BakeAll, "bakeall", "camera", InspectorLook.Tone.Accent);
        AddButton(container, WizardLocale.ShowVolumes, "volumes", "eye");
        AddButton(container, WizardLocale.HideVolumes, "novolumes", "close");
        AddButton(container, WizardLocale.RunAudit, "audit", "inspect");
        AddButton(container, IncludeDisabled.Value ? WizardLocale.HidingNothing : WizardLocale.IncludeDisabled, "toggledisabled", "filter");
        AddButton(container, WizardLocale.ClearTest, "cleartest", "trash", InspectorLook.Tone.Danger);
    }

    private void BuildProbeList(Slot container)
    {
        WindowLook.Section(container, WizardLocale.ProbeSection, Slot);

        if (_probes.Count == 0)
        {
            AddInfo(container, null, WizardLocale.NoProbes, InspectorUI.MutedColor);
            return;
        }

        for (int i = 0; i < _probes.Count; i++)
        {
            var probe = _probes[i];
            var size = probe.Size.Value;
            // the reach that applies. MaxDistance 0 means unlimited, nasty trap, so show it
            var reach = probe.MaxDistance.Value <= 0f ? WizardLocale.Unlimited : LocaleText.Plain($"{probe.MaxDistance.Value:0.#}m");
            var label = WizardLocale.ProbeRow($"{(i == SelectedIndex.Value ? "> " : "  ")}{probe.Slot.SlotName.Value}",
                $"{size.x:0.#}x{size.y:0.#}x{size.z:0.#}", probe.UpdateMode.Value.ToString(), reach,
                probe.Interior.Value, !probe.Enabled.Value);

            AddPick(container, label, "sel:" + i, i == SelectedIndex.Value, InspectorUI.TextColor);
        }
    }

    private void BuildSelectedDetail(Slot container)
    {
        var probe = SelectedProbe();
        if (probe == null)
            return;

        WindowLook.Section(container, WizardLocale.Selected(probe.Slot.SlotName.Value), Slot);

        AddInfo(container, "Capture at", WizardLocale.CaptureAt(Describe(probe.Slot.LocalPointToGlobal(probe.OriginOffset.Value))), InspectorUI.TextColor);
        AddInfo(container, "Box", WizardLocale.Box(Describe(probe.Size.Value)), InspectorUI.TextColor);
        AddInfo(container, "Blend", WizardLocale.Blend(probe.BlendDistance.Value), InspectorUI.TextColor);
        AddInfo(container, "Ambient", WizardLocale.Ambient(probe.AmbientMode.Value.ToString()), InspectorUI.TextColor);

        AddButton(container, WizardLocale.Bake, "bake", "camera", InspectorLook.Tone.Accent);
        AddButton(container, WizardLocale.Gizmo, "gizmo", "eye");
        AddButton(container, WizardLocale.TestSphere, "test", "plus");
        AddButton(container, WizardLocale.Refit, "refit", "scale");
        AddButton(container, WizardLocale.Interior, "interior", "home");
        AddButton(container, WizardLocale.Once, "once", "refresh");
        AddButton(container, WizardLocale.Live, "live", "live");
        AddButton(container, WizardLocale.JumpHere, "jump", "location");
    }

    private void BuildAudit(Slot container)
    {
        if (_audit.Count == 0)
            return;

        WindowLook.Section(container, WizardLocale.Audit(_audit.Count), Slot);
        foreach (var line in _audit)
            AddInfo(container, null, line, InspectorLook.Danger);
    }

    private void AddButton(Slot container, in LocaleText label, string action, string icon,
        InspectorLook.Tone tone = InspectorLook.Tone.Plain)
    {
        InspectorUI.FixedRow(container, LocaleManager.ResolveEnglish(in label), RowHeight, out var ui, Slot);
        InspectorLook.Button(ui, this, action, in label, 0f, icon, tone, WindowLook.ButtonSize);
    }

    private void AddPick(Slot container, in LocaleText label, string action, bool picked, color ink)
    {
        InspectorUI.FixedRow(container, LocaleManager.ResolveEnglish(in label), RowHeight, out var ui, Slot);
        var button = WindowLook.Lefted(InspectorLook.Button(ui, this, action, in label, 0f, null, InspectorLook.Tone.Sunk, WindowLook.ButtonSize));
        WindowLook.Picked(button, picked, ink);
    }

    // the row slot keeps the English name, the line shows in each machine's language
    private void AddInfo(Slot container, string? name, in LocaleText line, color tint)
    {
        InspectorUI.FixedRow(container, name ?? LocaleManager.ResolveEnglish(in line), RowHeight, out var ui, Slot);
        ui.PushStyle();
        ui.TextColor(tint);
        ui.Text(in line);
        ui.PopStyle();
    }

    private static string Describe(in float3 v) => $"{v.x:0.##}, {v.y:0.##}, {v.z:0.##}";

    private ReflectionProbe? SelectedProbe()
    {
        int index = SelectedIndex.Value;
        if (index < 0 || index >= _probes.Count)
            return null;
        var probe = _probes[index];
        return probe is { IsDestroyed: false } ? probe : null;
    }

    public void HandleInspectorAction(string action)
    {
        // presses run on the presser, a guest never built the list so it gathers its own, same order off the synced tree
        CollectProbes();
        if (action.StartsWith("sel:", StringComparison.Ordinal))
        {
            if (int.TryParse(action[4..], out int index))
                SelectedIndex.Value = index == SelectedIndex.Value ? -1 : index;
            Dirty();
            return;
        }

        switch (action)
        {
            case "bakeall":
                foreach (var probe in _probes)
                {
                    if (probe is { IsDestroyed: false })
                        probe.Rebake();
                }
                Dirty();
                return;

            case "toggledisabled":
                IncludeDisabled.Value = !IncludeDisabled.Value;
                SelectedIndex.Value = -1;
                Dirty();
                return;

            case "volumes":
                foreach (var probe in _probes)
                {
                    if (probe is { IsDestroyed: false })
                        GizmoHelper.SpawnGizmoFor(probe.Slot);
                }
                return;

            case "novolumes":
                foreach (var probe in _probes)
                {
                    if (probe is { IsDestroyed: false })
                        GizmoHelper.DestroyGizmo(probe.Slot);
                }
                return;

            case "audit":
                _auditAsked.Value++;
                Dirty();
                return;

            case "cleartest":
                ClearTestSpheres();
                return;

            case "bake":
                SelectedProbe()?.Rebake();
                return;

            case "gizmo":
                {
                    var probe = SelectedProbe();
                    if (probe != null)
                        GizmoHelper.ToggleGizmo(probe.Slot);
                    return;
                }

            case "test":
                DropTestSphere();
                return;

            case "refit":
                RefitSelected();
                Dirty();
                return;

            case "interior":
                {
                    var probe = SelectedProbe();
                    if (probe != null)
                    {
                        probe.Interior.Value = !probe.Interior.Value;
                        probe.Rebake();
                    }
                    Dirty();
                    return;
                }

            case "live":
                {
                    var probe = SelectedProbe();
                    if (probe != null) probe.UpdateMode.Value = ProbeUpdateMode.Always;
                    Dirty();
                    return;
                }
            case "once":
                {
                    var probe = SelectedProbe();
                    if (probe != null)
                        probe.UpdateMode.Value = ProbeUpdateMode.Once;
                    Dirty();
                    return;
                }

            case "jump":
                JumpToSelected();
                return;
        }
    }

    private void DropTestSphere()
    {
        var probe = SelectedProbe();
        var world = World;
        if (probe == null || world?.RootSlot == null)
            return;

        var slot = world.RootSlot.AddSlot(TestSphereName);
        slot.Persistent.Value = false;
        slot.Tag.Value = "Developer";
        slot.GlobalPosition = probe.Slot.LocalPointToGlobal(probe.OriginOffset.Value);

        var material = slot.AttachComponent<LitMaterial>();
        material.BaseColor.Value = new colorHDR(1f, 1f, 1f, 1f);
        material.Metallic.Value = 1f;
        material.Smoothness.Value = 0.95f;

        var mesh = slot.AttachComponent<Meshes.SphereMesh>();
        mesh.Radius.Value = 0.15f;
        mesh.Segments.Value = 32;
        mesh.Rings.Value = 20;

        var renderer = slot.AttachComponent<MeshRenderer>();
        renderer.Material.Target = material;
        renderer.Mesh.Target = mesh;
        renderer.ShadowCastMode.Value = ShadowCastMode.Off;
        slot.AttachComponent<RenderLayerOverride>().Layer.Value = 1 << 2;

        slot.AttachComponent<SphereCollider>().Radius.Value = 0.15f;
        slot.AttachComponent<Grabbable>();
    }

    private void ClearTestSpheres()
    {
        var world = World;
        if (world?.RootSlot == null)
            return;

        var doomed = new List<Slot>();
        foreach (var child in world.RootSlot.Children)
        {
            if (child.SlotName.Value == TestSphereName)
                doomed.Add(child);
        }
        foreach (var slot in doomed)
            slot.Destroy();
    }

    private void RefitSelected()
    {
        var probe = SelectedProbe();
        var parent = probe?.Slot?.Parent;
        if (probe == null || parent == null || parent.IsDestroyed)
            return;
        if (!SlotBoundsHelper.TryComputeWorldBounds(parent, out var bounds))
            return;

        var scale = probe.Slot.GlobalScale;
        var size = bounds.Size + new float3(1f, 1f, 1f);
        probe.Size.Value = new float3(
            size.x / SafeScale(scale.x),
            size.y / SafeScale(scale.y),
            size.z / SafeScale(scale.z));
        probe.Rebake();
    }

    private static float SafeScale(float value)
    {
        float magnitude = value < 0f ? -value : value;
        return magnitude < 1e-4f ? 1f : magnitude;
    }

    private void JumpToSelected()
    {
        var probe = SelectedProbe();
        var userRoot = World?.LocalUser?.Root?.Slot;
        if (probe == null || userRoot == null || userRoot.IsDestroyed)
            return;

        var target = probe.Slot.GlobalPosition + probe.OriginOffset.Value;
        userRoot.GlobalPosition = target + new float3(0f, 0f, 0.8f);
    }

    private void RunAudit()
    {
        _audit.Clear();

        if (!EngineSettings.ReflectionsEnabled)
            _audit.Add(WizardLocale.AuditReflectionsOff);

        if (_probes.Count == 0)
        {
            _audit.Add(WizardLocale.AuditNoProbes);
            return;
        }

        for (int i = 0; i < _probes.Count; i++)
        {
            var probe = _probes[i];
            if (probe == null || probe.IsDestroyed)
                continue;

            string name = probe.Slot.SlotName.Value;
            var size = probe.Size.Value;

            if (size.x <= 0.01f || size.y <= 0.01f || size.z <= 0.01f)
                _audit.Add(WizardLocale.AuditZeroAxis(name));

            // geometry on the probe's OWN slot gets captured from the inside by the probe
            foreach (var renderer in probe.Slot.GetComponents<MeshRenderer>())
            {
                if (renderer != null && !renderer.IsDestroyed)
                {
                    _audit.Add(WizardLocale.AuditOwnSlot(name));
                    break;
                }
            }

            if (probe.UpdateMode.Value == ProbeUpdateMode.Always)
                _audit.Add(WizardLocale.AuditAlways(name));

            if (probe.MaxDistance.Value > 0f)
            {
                float half = MathF.Max(size.x, MathF.Max(size.y, size.z)) * 0.5f;
                if (probe.MaxDistance.Value < half)
                    _audit.Add(WizardLocale.AuditReach(name, probe.MaxDistance.Value, half));
            }

            if (probe.BlendDistance.Value <= 0f && _probes.Count > 1)
                _audit.Add(WizardLocale.AuditSeam(name));

            if (probe.AmbientMode.Value == ProbeAmbientMode.Disabled && probe.Interior.Value)
                _audit.Add(WizardLocale.AuditUnlit(name));

            // two probes on the same spot fight and the user can't control which wins
            for (int j = i + 1; j < _probes.Count; j++)
            {
                var other = _probes[j];
                if (other == null || other.IsDestroyed)
                    continue;
                float distance = float3.Distance(probe.Slot.GlobalPosition, other.Slot.GlobalPosition);
                if (distance < 0.25f)
                    _audit.Add(WizardLocale.AuditOverlap(name, other.Slot.SlotName.Value, distance));
            }
        }

        if (_audit.Count == 0)
            _audit.Add(WizardLocale.AuditProbesClean);
    }
}
