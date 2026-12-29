// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core;
using Lumora.Core.Components.UI;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Networking.Session;
using Lumora.Core.Security;

namespace Lumora.Core.Components;

// the authority builds the rows, presses run against the pressing peers lights with the collider wizard permission
// checks and make one undo step each
[ComponentCategory("Utility/Inspectors")]
public sealed class LightingWizard : Component, IInspectorActionHandler
{
    public readonly SyncRef<Slot> Root;
    public readonly Sync<bool> IncludeDisabled;
    public readonly SyncRef<Light> Selected;
    public readonly Sync<bool> ShowAudit;
    public readonly Sync<string> Result;

    private readonly SyncRef<Slot> _listContent;
    private readonly Sync<int> _revision;
    private readonly Sync<int> _builtRevision;

    private const float RowHeight = 28f;

    private readonly List<Light> _lights = new();
    private readonly List<LocaleText> _audit = new();
    private readonly Dictionary<User, int> _waiting = new();
    private bool _recheckArmed;

    private static LocaleText UndoStep(string action) => "LightingWizard.Undo".AsLocale("Lighting: {0}", action);

    private static string ActionName(string action) => action switch
    {
        "alloff" => "LightingWizard.Action.AllOff".AsLocale("Shadows off, everything").Resolve(),
        "allon" => WizardLocale.AllOnButton.Resolve(),
        "fadeall" => "LightingWizard.Action.FadeAll".AsLocale("Fade distant shadows").Resolve(),
        "toggle" => WizardLocale.ToggleShadow.Resolve(),
        "cycle" => "LightingWizard.Action.Cycle".AsLocale("Cycle its shadow").Resolve(),
        "fade" => "LightingWizard.Action.Fade".AsLocale("Fade its shadow").Resolve(),
        "tospot" => "LightingWizard.Action.ToSpot".AsLocale("Convert to spot").Resolve(),
        "halve" => "LightingWizard.Action.Halve".AsLocale("Halve its cascades").Resolve(),
        _ => action,
    };

    public LightingWizard()
    {
        Root = new SyncRef<Slot>(this);
        IncludeDisabled = new Sync<bool>(this, false);
        Selected = new SyncRef<Light>(this);
        ShowAudit = new Sync<bool>(this, false);
        Result = new Sync<string>(this, string.Empty);
        _listContent = new SyncRef<Slot>(this);
        _revision = new Sync<int>(this, 0);
        _builtRevision = new Sync<int>(this, -1);
        Root.MarkUiState();
        IncludeDisabled.MarkUiState();
        Selected.MarkUiState();
        ShowAudit.MarkUiState();
        Result.MarkUiState();
        _revision.MarkUiState();
    }

    public static LightingWizard Spawn(World world)
    {
        if (world?.RootSlot == null)
            return null!;

        var panelSlot = world.RootSlot.AddSlot("Lighting");
        panelSlot.Persistent.Value = false;
        panelSlot.Tag.Value = "Developer";
        // canvas units are slot units, at scale 1 this panel is hundreds of metres across -xlinka
        InspectorSpawnPose.PlaceInFront(panelSlot, world, InspectorUI.PanelScale);

        var wizard = panelSlot.AttachComponent<LightingWizard>();
        wizard.Root.Target = world.RootSlot;
        return wizard;
    }

    public override void OnAttach()
    {
        base.OnAttach();

        var theme = Slot.GetOrAttachComponent<UITheme>();

        var shell = Slot.GetOrAttachComponent<PanelShell>();
        shell.SetTitle(WizardLocale.LightingTitle);
        shell.Size.Value = new float2(680f, 1000f);
        theme.ApplyTo(shell);
        shell.RebuildContent(BuildLayout);
    }

    public override void OnStart()
    {
        base.OnStart();
        SessionEditConsent.Changed += OnEditConsentChanged;
        UndoManager.Replayed += OnUndoReplayed;
    }

    public override void OnDestroy()
    {
        SessionEditConsent.Changed -= OnEditConsentChanged;
        UndoManager.Replayed -= OnUndoReplayed;
        base.OnDestroy();
    }

    private void OnEditConsentChanged(World world, User who)
    {
        if (!IsDestroyed && ReferenceEquals(world, World) && World?.IsAuthority == true)
            Dirty();
    }

    // undo runs on the presser's machine, the revision makes the authority rebuild
    private void OnUndoReplayed(UndoManager manager, IUndoBatch batch)
    {
        if (!IsDestroyed && ReferenceEquals(manager.World, World) && WizardReach.Touches(batch, Root.Target ?? World?.RootSlot))
            Dirty();
    }

    // opener, for the ask rows. the authority builds every row so its own local user is the wrong viewer
    private User? Viewer => ItemSeals.BringerOf(Slot) ?? World?.LocalUser;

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

        Collect();
        if (ShowAudit.Value)
            RunAudit();
        else
            _audit.Clear();
        FindWaiting(Viewer);
        BuildGlobals(container);
        BuildBudget(container);
        BuildActions(container);
        BuildList(container);
        BuildDetail(container);
        BuildAudit(container);
    }

    // runs on whichever machine needs the list, the authority for the rows, a pressers machine for its press
    private void Collect()
    {
        _lights.Clear();
        var root = Root.Target ?? World?.RootSlot;
        if (root == null || root.IsDestroyed)
            return;

        foreach (var light in root.GetComponentsInChildren<Light>())
        {
            if (light == null || light.IsDestroyed)
                continue;
            if (!IncludeDisabled.Value && !light.Enabled.Value)
                continue;
            _lights.Add(light);
        }
    }

    // owners of lights the viewer can't edit without their consent, and how many
    private void FindWaiting(User? viewer)
    {
        _waiting.Clear();
        foreach (var light in _lights)
        {
            if (light.Slot == null || WizardReach.Hidden(light.Slot))
                continue;
            if (WizardReach.Judge(light.Slot, WizardReach.Of(light.Slot), viewer, false, null, out var person) == WizardSkip.NoYes && person != null)
                _waiting[person] = _waiting.TryGetValue(person, out int held) ? held + 1 : 1;
        }
    }

    private void BuildGlobals(Slot container)
    {
        WindowLook.Section(container, WizardLocale.Global, Slot);
        AddInfo(container, "Shadow quality", WizardLocale.ShadowQuality(WizardLocale.ShadowQualityName(EngineSettings.ShadowQuality)), InspectorUI.TextColor);
        AddInfo(container, "Shadow distance", WizardLocale.ShadowDistance(EngineSettings.ShadowDistanceScale), InspectorUI.TextColor);
        AddInfo(container, "Shadowed lights", WizardLocale.ShadowedLights(EngineSettings.ShadowedLights, EngineSettings.ShadowedLightsVR), InspectorUI.TextColor);
        AddButton(container, WizardLocale.CycleQuality, "quality", "refresh");
    }

    // point light shadow passes = 6 cube faces, 2 hemispheres on the Hard preset
    private static int PointPasses => EngineSettings.ShadowQuality == 0 ? 2 : 6;

    private void BuildBudget(Slot container)
    {
        int casters = 0;
        int passes = 0;
        int unshadowed = 0;

        foreach (var light in _lights)
        {
            if (light.IsDestroyed)
                continue;
            bool casts = light.Shadows.Value != ShadowType.None && light.ShadowStrength.Value > 0.001f;
            if (!casts)
            {
                unshadowed++;
                continue;
            }
            casters++;
            passes += light.Type.Value switch
            {
                LightType.Point => PointPasses,
                LightType.Directional => light.ShadowSplits.Value switch
                {
                    ShadowSplitMode.Four => 4,
                    ShadowSplitMode.Two => 2,
                    _ => 1,
                },
                _ => 1,
            };
        }

        WindowLook.Section(container, WizardLocale.Cost, Slot);
        AddInfo(container, "Lights", WizardLocale.LightCount(_lights.Count, unshadowed, casters), InspectorUI.TextColor);
        AddInfo(container, "Shadow passes / frame", WizardLocale.Passes(passes),
            passes > 24 ? InspectorLook.Danger : passes > 8 ? DashTheme.Warning : InspectorUI.TextColor);
        AddInfo(container, "Casting now", WizardLocale.CastingNow(ShadowBudgetPlanner.LastGranted, ShadowBudgetPlanner.LastCandidates, ShadowBudgetPlanner.LastBudget),
            InspectorUI.TextColor);
        AddInfo(container, null, WizardLocale.NearlyFree, InspectorUI.MutedColor);
    }

    private void BuildActions(Slot container)
    {
        WindowLook.Section(container, WizardLocale.Actions, Slot);
        AddButton(container, WizardLocale.RunAudit, "audit", "inspect");
        AddButton(container, WizardLocale.AllOffButton, "alloff", "minus");
        AddButton(container, WizardLocale.AllOnButton, "allon", "plus");
        AddButton(container, WizardLocale.FadeAllButton, "fadeall", "scale");
        AddButton(container, IncludeDisabled.Value ? WizardLocale.HidingNothing : WizardLocale.IncludeDisabled, "toggledisabled", "filter");
        // written in the presser's words on the presser's machine
        if (!string.IsNullOrEmpty(Result.Value))
            AddInfo(container, null, LocaleText.Plain(Result.Value), InspectorLook.Soft);
        long left = WizardReach.AskRows(container, this, _waiting, Viewer, Slot);
        // a refusal or wait can expire without either record changing, recheck then
        if (left > 0 && !_recheckArmed && World != null)
        {
            _recheckArmed = true;
            World.RunInSeconds(left + 1, () =>
            {
                _recheckArmed = false;
                if (!IsDestroyed)
                    Dirty();
            });
        }
    }

    private void BuildList(Slot container)
    {
        WindowLook.Section(container, WizardLocale.LightsSection, Slot);
        if (_lights.Count == 0)
        {
            AddInfo(container, null, WizardLocale.NoLights, InspectorUI.MutedColor);
            return;
        }

        var selected = Selected.Target;
        foreach (var light in _lights)
        {
            bool picked = ReferenceEquals(light, selected);
            bool casts = light.Shadows.Value != ShadowType.None && light.ShadowStrength.Value > 0.001f;
            var (cost, count) = !casts ? ("free", 0)
                : light.Type.Value switch
                {
                    LightType.Point => ("passes", PointPasses),
                    LightType.Directional => ("cascades", light.ShadowSplits.Value == ShadowSplitMode.Four ? 4 : light.ShadowSplits.Value == ShadowSplitMode.Two ? 2 : 1),
                    _ => ("passes", 1),
                };

            var label = WizardLocale.LightRow($"{(picked ? "> " : "  ")}{light.Slot.SlotName.Value}", light.Type.Value.ToString(),
                cost, count, light.ShadowFadeDistance.Value, !light.Enabled.Value);

            AddPick(container, label, "sel:" + light.ReferenceID.RawValue.ToString(CultureInfo.InvariantCulture), picked,
                casts || picked ? InspectorUI.TextColor : InspectorUI.MutedColor);
        }
    }

    private void BuildDetail(Slot container)
    {
        var light = SelectedLight();
        if (light == null)
            return;

        WindowLook.Section(container, WizardLocale.Selected(light.Slot.SlotName.Value), Slot);
        AddInfo(container, "Shadows", WizardLocale.Shadows(light.Shadows.Value.ToString()), InspectorUI.TextColor);
        AddInfo(container, "Strength", WizardLocale.Strength(light.ShadowStrength.Value), InspectorUI.TextColor);
        AddInfo(container, "Range", WizardLocale.Range(light.Range.Value), InspectorUI.TextColor);
        if (light.Type.Value == LightType.Directional)
            AddInfo(container, "Cascades", WizardLocale.Cascades(light.ShadowSplits.Value.ToString(), light.ShadowMaxDistance.Value), InspectorUI.TextColor);

        AddButton(container, WizardLocale.ToggleShadow, "toggle", "eye");
        AddButton(container, WizardLocale.CycleShadow, "cycle", "refresh");
        AddButton(container, WizardLocale.FadeShadow, "fade", "scale");
        if (light.Type.Value == LightType.Point)
            AddButton(container, WizardLocale.ToSpot, "tospot", "laser");
        if (light.Type.Value == LightType.Directional)
            AddButton(container, WizardLocale.HalveCascades, "halve", "minus");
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

    private Light? SelectedLight() => Selected.Target is { IsDestroyed: false, Slot: not null } light ? light : null;

    public void HandleInspectorAction(string action)
    {
        if (action.StartsWith("sel:", StringComparison.Ordinal))
        {
            if (ulong.TryParse(action[4..], NumberStyles.None, CultureInfo.InvariantCulture, out ulong id)
                && World?.ReferenceController?.GetObjectOrNull(new RefID(id)) is Light light)
                Selected.Target = ReferenceEquals(Selected.Target, light) ? null! : light;
            Dirty();
            return;
        }
        if (action.StartsWith("ask:", StringComparison.Ordinal))
        {
            WizardReach.Ask(World, action[4..]);
            return;
        }

        switch (action)
        {
            case "quality":
                EngineSettings.ShadowQuality = (EngineSettings.ShadowQuality + 1) % EngineSettings.ShadowQualityOptions.Length;
                Dirty();
                return;

            case "toggledisabled":
                IncludeDisabled.Value = !IncludeDisabled.Value;
                Selected.Target = null!;
                Dirty();
                return;

            // the authority builds the audit, so it shows whoever pressed
            case "audit":
                ShowAudit.Value = true;
                Dirty();
                return;

            case "alloff":
            case "allon":
            case "fadeall":
                ApplyToAll(action);
                return;

            case "toggle":
            case "cycle":
            case "fade":
            case "tospot":
            case "halve":
                ApplyToSelected(action);
                return;

            case "jump":
                {
                    var light = SelectedLight();
                    var userRoot = World?.LocalUser?.Root?.Slot;
                    if (light != null && userRoot != null && !userRoot.IsDestroyed)
                        userRoot.GlobalPosition = light.Slot.GlobalPosition + new float3(0f, 0f, 1.2f);
                    return;
                }
        }
    }

    // presser's own view of the lights, the rows came from the authority's list which is useless here
    private void ApplyToAll(string action)
    {
        var world = World;
        if (world == null)
            return;
        Collect();
        var me = world.LocalUser;
        bool seals = ItemSeals.CountIn(world) > 0;
        string? account = ItemSeals.AccountOf(me);
        var skips = new int[(int)WizardSkip.Marked + 1];
        var writes = new int[(int)WizardWrite.Refused + 1];
        string name = ActionName(action);
        var step = UndoStep(name);
        var undo = UndoManager.ForLocalUser(world);
        using (undo != null ? undo.BeginBatch(step) : default)
        {
            foreach (var light in _lights)
            {
                if (light is not { IsDestroyed: false, Slot: { } slot } || WizardReach.Hidden(slot))
                    continue;
                var skip = WizardReach.Judge(slot, WizardReach.Of(slot), me, seals, account, out _);
                if (skip != WizardSkip.None)
                {
                    skips[(int)skip]++;
                    continue;
                }
                if (action == "fadeall" && light.Type.Value == LightType.Directional)
                    continue;
                var write = action switch
                {
                    "alloff" => WizardReach.Set(light.Shadows, ShadowType.None, apply: true, undo, step),
                    "allon" => WizardReach.Set(light.Shadows, ShadowType.Hard, apply: true, undo, step),
                    _ => WizardReach.Set(light.ShadowFadeDistance, 8f, apply: true, undo, step),
                };
                writes[(int)write]++;
            }
        }
        Result.Value = Said(name, writes, skips);
        Dirty();
    }

    private void ApplyToSelected(string action)
    {
        var world = World;
        var light = SelectedLight();
        if (world == null || light == null || WizardReach.Hidden(light.Slot))
        {
            Dirty();
            return;
        }
        var me = world.LocalUser;
        var skips = new int[(int)WizardSkip.Marked + 1];
        var writes = new int[(int)WizardWrite.Refused + 1];
        string name = ActionName(action);
        var step = UndoStep(name);
        var skip = WizardReach.Judge(light.Slot, WizardReach.Of(light.Slot), me, ItemSeals.CountIn(world) > 0, ItemSeals.AccountOf(me), out _);
        if (skip != WizardSkip.None)
        {
            skips[(int)skip]++;
        }
        else
        {
            var undo = UndoManager.ForLocalUser(world);
            using (undo != null ? undo.BeginBatch(step) : default)
            {
                WizardWrite? write = action switch
                {
                    "toggle" => WizardReach.Set(light.Shadows, light.Shadows.Value == ShadowType.None ? ShadowType.Hard : ShadowType.None, apply: true, undo, step),
                    "cycle" => WizardReach.Set(light.Shadows, light.Shadows.Value switch
                    {
                        ShadowType.None => ShadowType.Hard,
                        ShadowType.Hard => ShadowType.Soft,
                        _ => ShadowType.None,
                    }, apply: true, undo, step),
                    "fade" => WizardReach.Set(light.ShadowFadeDistance, light.ShadowFadeDistance.Value > 0f ? 0f : 8f, apply: true, undo, step),
                    "tospot" when light.Type.Value == LightType.Point => WizardReach.Set(light.Type, LightType.Spot, apply: true, undo, step),
                    "halve" => WizardReach.Set(light.ShadowMaxDistance, MathF.Max(5f, light.ShadowMaxDistance.Value * 0.5f), apply: true, undo, step),
                    _ => null,
                };
                if (write is { } landed)
                    writes[(int)landed]++;
            }
        }
        Result.Value = Said(name, writes, skips);
        Dirty();
    }

    private static string Said(string action, int[] writes, int[] skips)
    {
        string line = WizardReach.Done(action, WizardReach.Number(writes[(int)WizardWrite.Changed])).Resolve();
        if (writes[(int)WizardWrite.Already] > 0)
            line += ", " + WizardReach.AlreadyWere(WizardReach.Number(writes[(int)WizardWrite.Already])).Resolve();
        line += ".";
        var parts = new List<string>();
        for (var skip = WizardSkip.Person; skip <= WizardSkip.Marked; skip++)
        {
            if (skips[(int)skip] > 0)
                parts.Add(WizardReach.SkipText(skip, WizardReach.Number(skips[(int)skip])).Resolve());
        }
        if (writes[(int)WizardWrite.Driven] > 0)
            parts.Add(WizardReach.DrivenText(WizardReach.Number(writes[(int)WizardWrite.Driven])).Resolve());
        if (writes[(int)WizardWrite.Refused] > 0)
            parts.Add(WizardReach.RefusedText(WizardReach.Number(writes[(int)WizardWrite.Refused])).Resolve());
        if (parts.Count > 0)
            line += " " + WizardReach.LeftAlone(string.Join(", ", parts)).Resolve();
        return line;
    }

    // every check is a real cost in this engine, not general advice
    private void RunAudit()
    {
        _audit.Clear();

        if (_lights.Count == 0)
        {
            _audit.Add(WizardLocale.NoLights);
            return;
        }

        int suns = 0;
        foreach (var light in _lights)
        {
            if (light == null || light.IsDestroyed)
                continue;

            string name = light.Slot.SlotName.Value;
            bool casts = light.Shadows.Value != ShadowType.None && light.ShadowStrength.Value > 0.001f;

            if (light.Type.Value == LightType.Directional)
            {
                suns++;
                if (casts && light.ShadowMaxDistance.Value > 80f)
                    _audit.Add(WizardLocale.AuditSunFar(name, light.ShadowMaxDistance.Value));
                if (casts && light.ShadowSplits.Value == ShadowSplitMode.Four && light.ShadowMaxDistance.Value <= 60f)
                    _audit.Add(WizardLocale.AuditFourShort(name));
            }

            if (light.Type.Value == LightType.Point && casts && light.ShadowFadeDistance.Value <= 0f)
                _audit.Add(WizardLocale.AuditNoFade(name));

            if (light.Type.Value == LightType.Point && casts && light.Range.Value <= 6f)
                _audit.Add(WizardLocale.AuditShortPoint(name));

            if (casts && !light.Enabled.Value)
                _audit.Add(WizardLocale.AuditDisabled(name));

            if (light.ShadowStrength.Value <= 0.001f && light.Shadows.Value != ShadowType.None)
                _audit.Add(WizardLocale.AuditZeroStrength(name));
        }

        if (suns > 1)
            _audit.Add(WizardLocale.AuditSuns(suns));

        if (_audit.Count == 0)
            _audit.Add(WizardLocale.AuditLightsClean);
    }
}
