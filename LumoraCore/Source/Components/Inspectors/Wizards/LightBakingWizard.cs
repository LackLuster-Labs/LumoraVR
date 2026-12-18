// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Assets;
using Lumora.Core.Components.UI;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Security;

namespace Lumora.Core.Components;

[ComponentCategory("Utility/Inspectors")]
public sealed class LightBakingWizard : Component, IInspectorActionHandler
{
    public readonly SyncRef<Slot> Root;
    public readonly SyncRef<BakedLighting> Lighting;
    public readonly SyncRef<Light> SourceLight;
    public readonly Sync<LightmapQuality> Quality;
    [Range(0.01f, 10f)] public readonly Sync<float> TexelSize;
    [Range(0, 16)] public readonly Sync<int> Bounces;
    public readonly Sync<bool> Directional;
    public readonly Sync<bool> Interior;
    public readonly Sync<bool> SkyFromWorld;
    public readonly Sync<BakedLightMode> LightMode;
    public readonly Sync<bool> DynamicShadows;
    public readonly Sync<string> Result;
    public readonly Sync<int> Step;

    private readonly SyncRef<Slot> _page;
    private readonly SyncRef<Text> _status;
    private readonly SyncRef<Button> _bakeButton;
    private readonly SyncRef<Button> _cancelButton;
    private readonly SyncRef<Button> _clearButton;
    private readonly Sync<int> _revision;
    private readonly Sync<int> _builtRevision;
    private Slot? _seenRoot;
    private BakedLighting? _seenLighting;
    private double _nextStatus;
    private Text? _estimateText;
    private (Slot?, float, bool, int, int, bool, long) _estimateKey;
    private BakedLighting.AtlasEstimate? _estimate;
    private double _estimateAt = double.MinValue;

    private static LocaleText EstimateLine(int megabytes, int limit, int meshes)
        => "LightBaking.Estimate".AsLocale("Lightmap estimate: about {0} MB of the {1} MB one bake can hold, {2} meshes", megabytes, limit, meshes);
    private static LocaleText GpuLine(int megabytes, int free)
        => "LightBaking.EstimateGpu".AsLocale("baking it takes about {0} MB of video memory, {1} MB is free for it", megabytes, free);
    private static LocaleText TooBig(float fit, float flat)
        => "LightBaking.TooBig".AsLocale("Too big at this texel size: {0} m per texel or more fits, or {1} m with normal map support off", fit, flat);
    private static LocaleText TooBigFlatOnly(float flat)
        => "LightBaking.TooBigFlat".AsLocale("Too big with normal map support on at any texel size; turn it off and use {0} m per texel or more", flat);
    private static readonly LocaleText TooMany
        = "LightBaking.TooMany".AsLocale("Too many meshes for one bake at any texel size; bake smaller roots one at a time");

    public bool Busy => Lighting.Target is { IsDestroyed: false } bake && (bake.IsBaking || bake.BakeRequested);

    public LightBakingWizard()
    {
        Root = new(this); Lighting = new(this); SourceLight = new(this);
        Quality = new(this, LightmapQuality.Medium); TexelSize = new(this, 0.2f); Bounces = new(this, 3);
        Directional = new(this, true); Interior = new(this, false); SkyFromWorld = new(this, true);
        LightMode = new(this, BakedLightMode.Static); DynamicShadows = new(this, false);
        Result = new(this, ""); Step = new(this, 0);
        _page = new(this); _status = new(this);
        _bakeButton = new(this); _cancelButton = new(this); _clearButton = new(this);
        _revision = new(this, 0); _builtRevision = new(this, -1);
        Root.MarkUiState(); Lighting.MarkUiState(); SourceLight.MarkUiState();
        Quality.MarkUiState(); TexelSize.MarkUiState(); Bounces.MarkUiState(); Directional.MarkUiState(); Interior.MarkUiState(); SkyFromWorld.MarkUiState();
        LightMode.MarkUiState(); DynamicShadows.MarkUiState(); Result.MarkUiState(); Step.MarkUiState(); _revision.MarkUiState();
    }

    public static LightBakingWizard? Spawn(World world, Light? light = null, BakedLighting? lighting = null, Slot? root = null)
    {
        if (world?.RootSlot == null || !world.AllowsWorldEditing) return null;
        lighting ??= light == null ? null : FindBake(light);
        root ??= lighting?.BakeScope ?? light?.Slot.Parent ?? world.RootSlot;
        if (root.World != world || light != null && light.World != world || lighting != null && lighting.World != world) return null;
        var panel = world.AddSpawnSlot(world.RootSlot, "Light Baking");
        panel.Persistent.Value = false;
        panel.Tag.Value = "Developer";
        InspectorSpawnPose.PlaceInFront(panel, world, InspectorUI.PanelScale);
        var wizard = panel.AttachComponent<LightBakingWizard>();
        wizard.Root.Target = root;
        wizard.SourceLight.Target = light!;
        wizard.Lighting.Target = (lighting ?? FindAt(root))!;
        wizard._seenRoot = root;
        wizard._seenLighting = wizard.Lighting.Target;
        wizard.ReadSettings();
        if (wizard.Busy) wizard.Step.Value = 1;
        wizard._revision.Value++;
        return wizard;
    }

    public static BakedLighting? FindBake(Light light)
    {
        if (BakedLight.For(light)?.Lighting.Target is { IsDestroyed: false } assigned) return assigned;
        for (var at = light.Slot; at != null; at = at.Parent)
            if (FindAt(at) is { } lighting) return lighting;
        return null;
    }

    private static BakedLighting? FindAt(Slot root) => root.GetComponentsInChildren<BakedLighting>()
        .FirstOrDefault(b => !b.IsDestroyed && b.BakeScope == root);

    public override void OnAttach()
    {
        base.OnAttach();
        var theme = Slot.GetOrAttachComponent<UITheme>();
        var shell = Slot.GetOrAttachComponent<PanelShell>();
        shell.SetTitle(LightBakingLocale.Title);
        shell.Size.Value = new float2(720f, 900f);
        theme.ApplyTo(shell);
        shell.RebuildContent(BuildLayout);
    }

    private void BuildLayout(UIBuilder ui)
    {
        InspectorUI.ApplyTheme(ui, Slot);
        var layout = ui.Current.AttachComponent<VerticalLayout>();
        layout.Spacing.Value = 8f;
        layout.PaddingLeft.Value = layout.PaddingRight.Value = 10f;
        layout.PaddingTop.Value = layout.PaddingBottom.Value = 10f;
        layout.StretchWidth.Value = true;
        layout.StretchHeight.Value = false;
        var host = ui.Current.AddSlot("Pages");
        host.AttachComponent<RectTransform>();
        host.AttachComponent<LayoutElement>().FlexibleHeight.Value = 1f;
        var scrollUi = new UIBuilder(host);
        InspectorUI.ApplyTheme(scrollUi, Slot);
        var scroll = scrollUi.ScrollRect(out var content, null, InspectorUI.PaneColor);
        scroll.RowsActOnRelease.Value = true;
        InspectorUI.FillParent(scroll.Slot.GetComponent<RectTransform>()!);
        var column = content.Slot.AttachComponent<VerticalLayout>();
        column.Spacing.Value = 6f;
        column.StretchWidth.Value = true;
        column.StretchHeight.Value = false;
        _page.Target = content.Slot;
        InspectorUI.FixedRow(ui.Current, "Bake status", 84f, out var statusUi, Slot);
        _status.Target = statusUi.Text(LightBakingLocale.Ready, InspectorUI.FontSize, InspectorUI.TextColor);
        _status.Target.WordWrap.Value = true;
    }

    public override void OnChanges()
    {
        base.OnChanges();
        if (World?.IsAuthority != true) return;
        using var upkeep = World.DataModelPermissions?.EnterUiUpkeep(this);
        if (_seenRoot != Root.Target)
        {
            _seenRoot = Root.Target;
            Lighting.Target = (Root.Target is { IsDestroyed: false } root ? FindAt(root) : null)!;
            _seenLighting = Lighting.Target;
            ReadSettings();
            Step.Value = 0;
            Result.Value = "";
            _revision.Value++;
        }
        else if (_seenLighting != Lighting.Target)
        {
            _seenLighting = Lighting.Target;
            ReadSettings();
            _revision.Value++;
        }
        if (_builtRevision.Value != _revision.Value)
        {
            _builtRevision.Value = _revision.Value;
            Rebuild();
        }
        RefreshStatus();
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        double now = World?.Time?.TotalTime ?? 0;
        if (World?.IsAuthority != true || now < _nextStatus) return;
        _nextStatus = now + 0.25;
        using var upkeep = World.DataModelPermissions?.EnterUiUpkeep(this);
        RefreshStatus();
    }

    private void ReadSettings()
    {
        if (Lighting.Target is { IsDestroyed: false } bake)
        {
            Quality.Value = bake.Quality.Value; TexelSize.Value = bake.TexelSize.Value; Bounces.Value = bake.Bounces.Value;
            Directional.Value = bake.Directional.Value; Interior.Value = bake.Interior.Value; SkyFromWorld.Value = bake.SkyFromWorld.Value;
        }
        if (SourceLight.Target is { } light && BakedLight.For(light) is { } existing)
        {
            LightMode.Value = existing.Mode.Value;
            DynamicShadows.Value = existing.DynamicShadows.Value;
        }
    }

    private IEnumerable<MeshRenderer> BakeRenderers(Slot root)
    {
        foreach (var renderer in root.GetComponentsInChildren<MeshRenderer>())
        {
            var receiver = LightmapReceiver.For(renderer);
            if (BakedLighting.CanMark(renderer) && (receiver == null || receiver.Enabled.Value
                && (receiver.Lighting.Target == null || receiver.Lighting.Target == Lighting.Target))) yield return renderer;
        }
    }

    // same estimate the bake checks, redone on input changes and at most twice a second while dragging - xlinka
    public BakedLighting.AtlasEstimate? Estimate(bool fresh = false)
    {
        if (Root.Target is not { IsDestroyed: false } root || root.World != World) return null;
        int page = System.Math.Clamp(Lighting.Target?.MaxAtlasSize.Value ?? 2048, 2048, 8192);
        float texel = System.Math.Clamp(TexelSize.Value, 0.01f, 10f);
        // free vram wobbles the whole time the wizard is open so it only counts in 64 MB steps - xlinka
        var key = (root, texel, Directional.Value, page, _revision.Value, LightmapAsset.BlockCompressed, LightmapAsset.BakeVideoMemoryBytes >> 26);
        double now = World?.Time?.TotalTime ?? 0;
        if (_estimate != null && (_estimateKey == key || !fresh && now - _estimateAt < 0.5)) return _estimate;
        _estimateKey = key;
        _estimateAt = now;
        _estimate = BakedLighting.EstimateAtlas(root, BakeRenderers(root), texel, Directional.Value, page);
        return _estimate;
    }

    private string EstimateText(BakedLighting.AtlasEstimate estimate)
    {
        string line = EstimateLine(estimate.Megabytes, BakedLighting.AtlasEstimate.LimitMegabytes, estimate.Meshes).Resolve();
        if (estimate.GpuBudget > 0) line += "; " + GpuLine(estimate.GpuMegabytes, estimate.GpuBudgetMegabytes).Resolve();
        if (estimate.Fits) return line;
        var advice = estimate.FitTexel > 0f ? TooBig(estimate.FitTexel, estimate.FitTexelFlat)
            : estimate.FitTexelFlat > 0f ? TooBigFlatOnly(estimate.FitTexelFlat) : TooMany;
        return line + ". " + advice.Resolve();
    }

    // a renderer with its own receiver off stays out of the atlas and goes to the baked probes - xlinka
    public (int Meshes, int Lights, int Excluded, int ProbeLit) CountContent()
    {
        if (Root.Target is not { IsDestroyed: false } root || root.World != World) return default;
        int meshes = 0, lights = 0, excluded = 0, probeLit = 0;
        foreach (var renderer in root.GetComponentsInChildren<MeshRenderer>())
        {
            var receiver = LightmapReceiver.For(renderer);
            bool ours = receiver == null || receiver.Lighting.Target == null || receiver.Lighting.Target == Lighting.Target;
            if (!BakedLighting.CanMark(renderer) || !ours) excluded++;
            else if (receiver != null && !receiver.Enabled.Value) probeLit++;
            else meshes++;
        }
        foreach (var light in root.GetComponentsInChildren<Light>())
        {
            var baked = BakedLight.For(light);
            var mode = light == SourceLight.Target ? LightMode.Value : baked?.Mode.Value ?? BakedLightMode.Static;
            if (BakedLighting.CanMark(light) && mode != BakedLightMode.Realtime && (baked == null || baked.Enabled.Value
                && (baked.Lighting.Target == null || baked.Lighting.Target == Lighting.Target))) lights++;
        }
        return (meshes, lights, excluded, probeLit);
    }

    private LocaleText? Problem(bool forBake, bool requireMeshes = true)
    {
        if (!World.AllowsWorldEditing) return LightBakingLocale.EditingOff;
        if (forBake && !World.IsAuthority) return LightBakingLocale.HostOnly;
        if (Root.Target is not { IsDestroyed: false } root || root.World != World || WizardReach.Hidden(root)
            || WizardReach.Judge(root, WizardReach.Of(root), World.LocalUser, ItemSeals.CountIn(World) > 0,
                ItemSeals.AccountOf(World.LocalUser), out _) != WizardSkip.None) return LightBakingLocale.BadScope;
        if (SourceLight.Target is { } light && (light.IsDestroyed || light.Slot != root && !light.Slot.IsDescendantOf(root)))
            return LightBakingLocale.LightOutside;
        if (Lighting.Target is { } bake && (bake.IsDestroyed || bake.World != World || bake.BakeScope != root))
            return LightBakingLocale.WrongBake;
        if (forBake && SourceLight.Target is { } source)
        {
            var assigned = BakedLight.For(source);
            if (!BakedLighting.CanMark(source) || assigned != null && (!assigned.Enabled.Value
                || assigned.Lighting.Target != null && assigned.Lighting.Target != Lighting.Target)) return LightBakingLocale.LightExcluded;
        }
        if (forBake && SourceLight.Target != null && LightMode.Value == BakedLightMode.Realtime) return LightBakingLocale.Realtime;
        if (requireMeshes && CountContent().Meshes == 0) return LightBakingLocale.NoMeshes;
        return null;
    }

    private void Rebuild()
    {
        if (_page.Target is not { IsDestroyed: false } page) return;
        page.DestroyChildren();
        _bakeButton.Target = null!;
        _cancelButton.Target = null!;
        _clearButton.Target = null!;
        _estimateText = null;
        _estimate = null;
        WindowLook.Section(page, Step.Value == 0 ? LightBakingLocale.Setup : LightBakingLocale.Review, Slot);
        if (SourceLight.Target is { IsDestroyed: false } light) Info(page, LightBakingLocale.ForLight(light.Slot.Name.Value));
        if (Step.Value == 0)
        {
            Info(page, LightBakingLocale.ScopeHelp);
            Field(page, Root, LightBakingLocale.Scope, nameof(Root));
            Field(page, Lighting, LightBakingLocale.Existing, nameof(Lighting));
            InspectorUI.FixedRow(page, "Presets", InspectorUI.RowHeight, out var presets, Slot);
            InspectorLook.Button(presets, this, "draft", LightBakingLocale.Draft, 0f, null, size: WindowLook.ButtonSize).ActOnRelease.Value = true;
            InspectorLook.Button(presets, this, "balanced", LightBakingLocale.Balanced, 0f, null, size: WindowLook.ButtonSize).ActOnRelease.Value = true;
            InspectorLook.Button(presets, this, "detailed", LightBakingLocale.Detailed, 0f, null, size: WindowLook.ButtonSize).ActOnRelease.Value = true;
            Field(page, Quality, LightBakingLocale.Quality, nameof(Quality));
            Field(page, TexelSize, LightBakingLocale.TexelSize, nameof(TexelSize));
            Field(page, Bounces, LightBakingLocale.Bounces, nameof(Bounces));
            Field(page, Directional, LightBakingLocale.Directional, nameof(Directional));
            Field(page, Interior, LightBakingLocale.Interior, nameof(Interior));
            Field(page, SkyFromWorld, LightBakingLocale.SkyFromWorld, nameof(SkyFromWorld));
            if (SourceLight.Target != null)
            {
                Field(page, LightMode, LightBakingLocale.LightMode, nameof(LightMode));
                Field(page, DynamicShadows, LightBakingLocale.DynamicShadows, nameof(DynamicShadows));
            }
            _estimateText = Info(page, LightBakingLocale.Ready);
            Button(page, "review", LightBakingLocale.Next);
        }
        else
        {
            var counts = CountContent();
            Info(page, LightBakingLocale.ScopeName(Root.Target?.Name.Value ?? "—"));
            Info(page, LightBakingLocale.Meshes(counts.Meshes));
            Info(page, LightBakingLocale.Lights(counts.Lights));
            Info(page, LightBakingLocale.LeftOut(counts.Excluded));
            if (counts.ProbeLit > 0) Info(page, LightBakingLocale.ProbeLit(counts.ProbeLit));
            _estimateText = Info(page, LightBakingLocale.Ready);
            Info(page, LightBakingLocale.StaticHelp);
            Info(page, LightBakingLocale.Exclusions);
            Info(page, LightBakingLocale.PauseHelp);
            Info(page, LightBakingLocale.SaveHelp);
            if (Lighting.Target == null) Info(page, LightBakingLocale.NewBake);
            if (Problem(false) is { } problem) Info(page, problem);
            _bakeButton.Target = Button(page, "bake", LightBakingLocale.Bake);
            _cancelButton.Target = Button(page, "cancel", LightBakingLocale.Cancel);
            _clearButton.Target = Button(page, "clear", LightBakingLocale.Clear);
            if (Lighting.Target != null) Button(page, "inspect", LightBakingLocale.Inspect);
            Button(page, "back", LightBakingLocale.Back);
        }
    }

    private void RefreshStatus()
    {
        var bake = Lighting.Target;
        string status = !string.IsNullOrEmpty(Result.Value) ? Result.Value
            : bake is { IsDestroyed: false } ? (bake.IsBaking ? $"{bake.Progress:P0} — {bake.Status}" : bake.Status)
            : LightBakingLocale.Ready.Resolve();
        if (_status.Target is { IsDestroyed: false } label && label.Content.Value != status) label.Content.Value = status;
        if (_bakeButton.Target is { } start) start.Interactable.Value = !Busy;
        if (_cancelButton.Target is { } cancel) cancel.Interactable.Value = Busy;
        if (_clearButton.Target is { } clear) clear.Interactable.Value = !Busy && bake is { IsDestroyed: false }
            && (bake.Data.Target != null || bake.ImportedColor.Target != null || bake.ImportedProbes.Target != null);
        if (_estimateText is { IsDestroyed: false } shown && Estimate() is { } estimate)
        {
            string text = EstimateText(estimate);
            if (shown.Content.Value != text) shown.Content.Value = text;
        }
    }

    private void Field(Slot page, ISyncMember member, LocaleText label, string name)
    {
        EditorRowBuilder.Build(member, LocaleManager.ResolveEnglish(in label), GetType().GetField(name), page, Slot);
        var row = page.Children.LastOrDefault();
        LocaleTextRegistry.Bind(row?.FindChild("Text", false)?.GetComponent<Text>(), label);
    }

    private Button Button(Slot page, string action, LocaleText label)
    {
        InspectorUI.FixedRow(page, action, InspectorUI.RowHeight, out var ui, Slot);
        var (icon, tone) = action switch
        {
            "review" => ("forward", InspectorLook.Tone.Accent),
            "bake" => ("media-play", InspectorLook.Tone.Accent),
            "cancel" => ("media-stop", InspectorLook.Tone.Plain),
            "clear" => ("trash", InspectorLook.Tone.Danger),
            "inspect" => ("inspect", InspectorLook.Tone.Plain),
            "back" => ("back", InspectorLook.Tone.Plain),
            _ => ((string?)null, InspectorLook.Tone.Plain),
        };
        var button = WindowLook.Dimmable(InspectorLook.Centred(ui, this, action, label, icon, tone, WindowLook.ButtonSize,
            bold: tone == InspectorLook.Tone.Accent));
        button.ActOnRelease.Value = true;
        return button;
    }

    private Text Info(Slot page, LocaleText text)
    {
        InspectorUI.FixedRow(page, "Info", 40f, out var ui, Slot);
        var shown = ui.Text(text, InspectorUI.FontSize, InspectorUI.MutedColor);
        shown.WordWrap.Value = true;
        return shown;
    }

    public void HandleInspectorAction(string action)
    {
        if (action == "cancel") { Lighting.Target?.CancelBake(); return; }
        if (Busy) return;
        Result.Value = "";
        switch (action)
        {
            case "draft": Quality.Value = LightmapQuality.Low; TexelSize.Value = 0.5f; Bounces.Value = 1; break;
            case "balanced": Quality.Value = LightmapQuality.Medium; TexelSize.Value = 0.2f; Bounces.Value = 3; break;
            case "detailed": Quality.Value = LightmapQuality.High; TexelSize.Value = 0.1f; Bounces.Value = 5; break;
            case "review": Step.Value = 1; break;
            case "back": Step.Value = 0; break;
            case "inspect": if (Lighting.Target is { } bake) SceneInspectorPanel.Spawn(World, bake.Slot); break;
            case "clear":
                if (!World.IsAuthority) Result.Value = LightBakingLocale.HostOnly.Resolve();
                else if (Problem(false, requireMeshes: false) is { } problem) Result.Value = problem.Resolve();
                else if (Lighting.Target is { IsDestroyed: false } clear) clear.ClearBake();
                break;
            case "bake": StartBake(); break;
        }
        _revision.Value++;
    }

    public void StartBake()
    {
        if (Busy) return;
        Step.Value = 1;
        if (Problem(true) is { } problem) { Result.Value = problem.Resolve(); _revision.Value++; return; }
        if (!float.IsFinite(TexelSize.Value)) { Result.Value = LightBakingLocale.Refused("Invalid texel size").Resolve(); _revision.Value++; return; }
        // a bake that cannot be saved is refused before any work starts - xlinka
        if (Estimate(fresh: true) is { Fits: false } tooBig) { Result.Value = LightBakingLocale.Refused(EstimateText(tooBig)).Resolve(); _revision.Value++; return; }
        try
        {
            var bake = Lighting.Target ?? Root.Target!.AttachComponent<BakedLighting>();
            Lighting.Target = bake;
            _seenLighting = bake;
            bake.Quality.Value = (LightmapQuality)System.Math.Clamp((int)Quality.Value, 0, 3);
            bake.TexelSize.Value = System.Math.Clamp(TexelSize.Value, 0.01f, 10f);
            bake.Bounces.Value = System.Math.Clamp(Bounces.Value, 0, 16);
            bake.Directional.Value = Directional.Value;
            bake.Interior.Value = Interior.Value;
            bake.SkyFromWorld.Value = SkyFromWorld.Value;
            bake.MarkStaticScope(claimUnassigned: false);
            if (SourceLight.Target is { } light && BakedLight.For(light) is { } source)
            {
                if (source.Lighting.Target == bake)
                {
                    source.Mode.Value = (BakedLightMode)System.Math.Clamp((int)LightMode.Value, 0, 2);
                    source.DynamicShadows.Value = DynamicShadows.Value;
                }
            }
            Result.Value = "";
            bake.RequestBake();
        }
        catch (UnauthorizedAccessException e) { Result.Value = LightBakingLocale.Refused(e.Message).Resolve(); }
        _revision.Value++;
    }
}
