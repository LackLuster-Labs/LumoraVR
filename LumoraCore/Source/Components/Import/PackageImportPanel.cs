// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Assets.Interop;
using Lumora.Core.Components.UI;
using Lumora.Core.Localization;
using Lumora.Core.Logging;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Import;

[ComponentCategory("Assets/Import")]
public sealed class PackageImportPanel : ImportPanel
{
    public readonly Sync<int> MaxTextureSize = new(-1);
    private PackageInspection? _report;
    private PackageImportResult? _result;
    private LocaleText? _error;
    private bool _reading;
    private bool _importing;
    private bool _createCloudVariables = EngineSettings.CreateCloudVariablesOnImport;

    protected override LocaleText TitleText => PackageImportLocale.Title;
    protected override float2 CanvasSize => new float2(460f, 600f);

    private static readonly color HeadingColor = DashTheme.Text;
    private static readonly color BodyColor = DashTheme.Text;
    private static readonly color GoodColor = DashTheme.Positive;
    private static readonly color LossColor = DashTheme.Warning;
    private static readonly color MutedColor = DashTheme.TextDim;

    protected override void OpenRoot(UIBuilder ui)
    {
        if (_report == null && _error == null)
        {
            BeginRead();
            BuildReading(ui);
            return;
        }
        if (_error != null)
        {
            BuildError(ui);
            return;
        }
        if (_importing)
        {
            BuildImporting(ui);
            return;
        }
        if (_result != null)
        {
            BuildOutcome(ui);
            return;
        }
        BuildReport(ui);
    }

    private void BuildImporting(UIBuilder ui)
    {
        var body = SetupSection(ui, PackageImportLocale.Importing, backButton: false);
        body.PushStyle().FlexibleHeight(1f);
        var msg = body.Text(PackageImportLocale.Converting, 14f, BodyColor);
        msg.HorizontalAlignment.Value = TextHorizontalAlignment.Center;
        msg.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        msg.WordWrap.Value = true;
        body.PopStyle();
    }

    private void BuildOutcome(UIBuilder ui)
    {
        var r = _result!;
        var section = SetupSection(ui, r.Succeeded ? PackageImportLocale.Imported : PackageImportLocale.Failed, backButton: false);
        var body = ScrollContent(section);

        if (!r.Succeeded)
        {
            Line(body, r.FailureReason, 13f, LossColor);
            Spacer(body, 8f);
            SetupGrid(section);
            GridButton(section, ImportLocale.Close, () => Slot.Destroy(), icon: "close");
            return;
        }

        Line(body, ShownName(_report?.Name), 15f, HeadingColor);
        Spacer(body, 4f);

        Line(body, PackageImportLocale.BroughtIn, 12f, HeadingColor);
        Line(body, PackageImportLocale.SlotsAndComponents(r.SlotsCreated, r.ComponentsAttached), 12f, GoodColor);
        Line(body, PackageImportLocale.MeshesAndTextures(r.MeshesConverted, r.TexturesImported, r.AudioImported), 12f, GoodColor);
        foreach (var note in r.TextureResizeNotes)
            Line(body, note, 12f, LossColor);

        Spacer(body, 8f);
        Line(body, PackageImportLocale.LeftBehind, 12f, HeadingColor);
        if (r.ComponentsSkipped > 0)
            Line(body, PackageImportLocale.Unmatched(r.ComponentsSkipped), 12f, LossColor);
        if (r.AssetsFailed > 0)
            Line(body, PackageImportLocale.AssetsFailed(r.AssetsFailed), 12f, LossColor);
        if (r.ComponentsSkipped == 0 && r.AssetsFailed == 0)
            Line(body, PackageImportLocale.Nothing, 12f, GoodColor);

        if (r.ScriptsMade > 0)
        {
            Spacer(body, 8f);
            Line(body, PackageImportLocale.Scripts, 12f, HeadingColor);
            Line(body, PackageImportLocale.ScriptsMade(r.ScriptsMade, r.ScriptsRunning), 12f, GoodColor);
            Line(body, PackageImportLocale.NodesCarried(r.ScriptNodesConverted), 12f, GoodColor);
            if (r.ScriptNodesUnconverted > 0)
            {
                Line(body, PackageImportLocale.NodesMissing(r.ScriptNodesUnconverted), 12f, LossColor);
                foreach (var (name, count) in r.UnconvertedNodes.OrderByDescending(p => p.Value).Take(6))
                    Line(body, $"  {count}x {name}", 11f, LossColor);
                if (r.UnconvertedNodes.Count > 6)
                    Line(body, PackageImportLocale.MoreKinds(r.UnconvertedNodes.Count - 6), 11f, MutedColor);
            }
        }

        Spacer(body, 6f);
        Line(body, PackageImportLocale.Pruned(r.SlotsPruned), 11f, MutedColor);

        Spacer(body, 8f);
        SetupGrid(section);
        GridButton(section, PackageImportLocale.LogDetails, DumpToLog, icon: "prompt");
        GridButton(section, ImportLocale.Close, () => Slot.Destroy(), icon: "close");
    }

    // internal so ImportDispatcher can drive a silent package import, same as it already can for images, models,
    // videos and shaders -xlinka
    internal void RunImport()
    {
        if (_importing || _result != null || TakingRaw || !CanInteract || RefuseSpawn())
            return;

        var path = Paths.Count > 0 ? Paths[0] : null;
        var world = ResolveTargetWorld();
        if (string.IsNullOrEmpty(path) || world == null)
            return;

        bool createCloudVariables = _createCloudVariables;
        _importing = true;
        OpenPage(OpenRoot);

        // position only, identity rotation, the packages authored rotation stays in WORLD space
        var anchor = world.AddSpawnSlot(world.RootSlot, "Imported Package");
        anchor.GlobalPosition = Slot.GlobalPosition;

        world.StartTask(async () =>
        {
            PackageImportResult result;
            try
            {
                result = await PackageObjectImporter.ImportAsync(path, anchor, MaxTextureSize.Value, createCloudVariables);
            }
            catch (Exception ex)
            {
                Logger.Error($"PackageImport: '{Path.GetFileName(path)}' threw: {ex}");
                result = new PackageImportResult { FailureReason = ex.Message };
            }
            // log the outcome too, the dialog is gone once closed and the log is all thats left to go on - xlinka
            if (result.Succeeded)
                Logger.Log($"PackageImport: '{Path.GetFileName(path)}' brought in {result.SlotsCreated} slots, {result.ComponentsAttached} components, "
                    + $"{result.ScriptsMade} scripts ({result.ScriptsRunning} ready), left behind {result.ComponentsSkipped} components, "
                    + $"{result.ScriptNodesUnconverted} nodes, {result.AssetsFailed} assets");
            else
                Logger.Warn($"PackageImport: '{Path.GetFileName(path)}' failed: {result.FailureReason}");

            await WorldContext.ToWorld();
            if (!anchor.IsDestroyed && !result.Succeeded)
                anchor.Destroy();

            if (IsDestroyed)
                return;

            _result = result;
            _importing = false;
            OpenPage(OpenRoot);
        });
    }

    // reading a large package inflates a multi MB graph and sniffs every asset, way too much for the world update
    // thread, so read on a worker then reopen the page
    private void BeginRead()
    {
        if (_reading)
            return;
        _reading = true;

        var path = Paths.Count > 0 ? Paths[0] : null;
        if (string.IsNullOrEmpty(path))
        {
            _error = PackageImportLocale.NoFile;
            _reading = false;
            return;
        }

        var world = ResolveTargetWorld();
        world?.StartTask(async () =>
        {
            await WorldContext.ToBackground();

            PackageInspection? report = null;
            string? error = null;
            try
            {
                report = PackageInspector.Inspect(path);
            }
            catch (Exception ex)
            {
                error = ex.Message;
            }

            await WorldContext.ToWorld();
            if (IsDestroyed || TakingRaw)
                return;

            _report = report;
            var failure = error ?? (report is { HasObjectGraph: false } ? report.FailureReason : null);
            _error = failure != null ? LocaleText.Plain(failure) : (LocaleText?)null;
            _reading = false;
            OpenPage(OpenRoot);
        });
    }

    private void BuildReading(UIBuilder ui)
    {
        var body = SetupSection(ui, PackageImportLocale.Reading, backButton: false);
        body.PushStyle().FlexibleHeight(1f);
        var msg = body.Text(PackageImportLocale.ReadingBody, 14f, BodyColor);
        msg.HorizontalAlignment.Value = TextHorizontalAlignment.Center;
        msg.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        msg.WordWrap.Value = true;
        body.PopStyle();

        // the file itself needs none of the reading so its on offer from the start
        SetupGrid(body);
        GridButton(body, ImportLocale.AsRaw, AsRawFile, BackColor, icon: "document");
        GridButton(body, ImportLocale.Close, () => Slot.Destroy(), icon: "close");
    }

    private void BuildError(UIBuilder ui)
    {
        var body = SetupSection(ui, PackageImportLocale.CantRead, backButton: false);
        body.PushStyle().FlexibleHeight(1f);
        var msg = body.Text(_error ?? PackageImportLocale.UnknownError, 14f, LossColor);
        msg.HorizontalAlignment.Value = TextHorizontalAlignment.Center;
        msg.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        msg.WordWrap.Value = true;
        body.PopStyle();

        SetupGrid(body);
        GridButton(body, ImportLocale.AsRaw, AsRawFile, BackColor, icon: "document");
        GridButton(body, ImportLocale.Close, () => Slot.Destroy(), icon: "close");
    }

    private void BuildReport(UIBuilder ui)
    {
        var report = _report!;
        var section = SetupSection(ui, PackageImportLocale.Contents, backButton: false);
        TextureSizeButton(section, MaxTextureSize, BuildReport);
        var body = ScrollContent(section);

        Line(body, ShownName(report.Name), 15f, HeadingColor);
        int arrivingSlots = System.Math.Max(0, report.SlotCount - report.PrunableSlots);
        Line(body, PackageImportLocale.SlotsAndComponents(arrivingSlots, report.ComponentInstances - report.InstancesOfFate(PackageTypeFate.Stripped)), 12f, MutedColor);

        Spacer(body, 8f);
        // a setting not the main action, so its state is a switch and the accent stays for Import Package
        var cloud = ActionButton(body, _createCloudVariables ? PackageImportLocale.CreateCloudVariablesOn : PackageImportLocale.CreateCloudVariablesOff, () =>
        {
            if (!CanInteract)
                return;
            _createCloudVariables = !_createCloudVariables;
            EngineSettings.CreateCloudVariablesOnImport = _createCloudVariables;
            OpenPage(BuildReport);
        });
        SwitchOn(cloud.Slot, _createCloudVariables);
        Line(body, PackageImportLocale.CreateCloudVariablesHint, 11f, MutedColor);

        int stripped = report.InstancesOfFate(PackageTypeFate.Stripped);
        int convertible = report.InstancesOfFate(PackageTypeFate.Mapped);
        int considered = System.Math.Max(1, report.ComponentInstances - stripped);
        int percent = (int)System.Math.Round(100.0 * convertible / considered);

        Spacer(body, 6f);
        Line(body, PackageImportLocale.Maps(percent), 15f, percent >= 50 ? GoodColor : LossColor);
        Line(body, PackageImportLocale.OfCount(convertible, considered), 11f, MutedColor);

        Spacer(body, 8f);
        Line(body, PackageImportLocale.CarriedOver, 12f, HeadingColor);
        Line(body, Describe(report), 12f, BodyColor);

        Spacer(body, 8f);
        Line(body, PackageImportLocale.NotCarriedOver, 12f, HeadingColor);
        foreach (var line in LossLines(report))
            Line(body, line, 12f, LossColor);

        // mentioned once quietly in the muted count colour, its a note about what this importer does not an item on
        // the damage list
        if (stripped > 0)
        {
            Spacer(body, 6f);
            if (report.NodeInstances > 0)
                Line(body, PackageImportLocale.NodesBecomeScripts(report.NodeInstances), 11f, MutedColor);
            if (report.HandledInstances > 0)
                Line(body, PackageImportLocale.OursDoes(report.HandledInstances), 11f, MutedColor);
            if (report.PrunableSlots > 0)
                Line(body, PackageImportLocale.NodeSlotsPruned(report.PrunableSlots), 11f, MutedColor);
        }

        Spacer(body, 8f);
        ActionButton(section, PackageImportLocale.ImportPackage, () => { if (CanInteract) RunImport(); }, primary: true, icon: "save");
        SetupGrid(section);
        GridButton(section, ImportLocale.AsRaw, AsRawFile, BackColor, icon: "document");
        GridButton(section, PackageImportLocale.LogDetails, DumpToLog, icon: "prompt");
        GridButton(section, ImportLocale.Close, () => Slot.Destroy(), icon: "close");
    }

    private static void SwitchOn(Slot button, bool on)
    {
        if (button.GetComponentInChildren<Text>() is { } words)
        {
            words.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
            var rect = words.RectTransform!;
            rect.OffsetMin.Value = new float2(PaneIcons.Inset, rect.OffsetMin.Value.y);
            rect.OffsetMax.Value = new float2(-(PaneIcons.Inset + ToggleSwitch.TrackWidth + PaneIcons.Gap), rect.OffsetMax.Value.y);
        }
        var host = SettingsUI.Child(button, "Switch", new float2(1f, 0f), new float2(1f, 1f),
            new float2(-(PaneIcons.Inset + ToggleSwitch.TrackWidth), 0f), new float2(-PaneIcons.Inset, 0f));
        ToggleSwitch.Build(host, null, worded: false).SetValue(on, true);
    }

    private static LocaleText Describe(PackageInspection report)
    {
        int meshes = report.AssetsOfKind(PackageAssetKind.Mesh);
        int textures = report.AssetsOfKind(PackageAssetKind.Png)
                     + report.AssetsOfKind(PackageAssetKind.Jpeg)
                     + report.AssetsOfKind(PackageAssetKind.WebP)
                     + report.AssetsOfKind(PackageAssetKind.OpenExr);
        int audio = report.AssetsOfKind(PackageAssetKind.Wav) + report.AssetsOfKind(PackageAssetKind.Ogg);
        return PackageImportLocale.Described(report.InstancesOfFate(PackageTypeFate.Mapped), meshes, textures, audio);
    }

    private static IEnumerable<LocaleText> LossLines(PackageInspection report)
    {
        var shaders = report.OfFate(PackageTypeFate.Shader).ToList();
        if (shaders.Count > 0)
        {
            yield return PackageImportLocale.NoShaderMatch(shaders.Sum(s => s.Instances));
            foreach (var s in shaders.OrderByDescending(s => s.Instances).Take(4))
                yield return $"   {s.Instances}x {s.SimpleName}";
        }

        var missing = report.OfFate(PackageTypeFate.Unsupported)
            .OrderByDescending(t => t.Instances)
            .Take(5)
            .ToList();
        if (missing.Count > 0)
        {
            yield return PackageImportLocale.NoEquivalent(report.InstancesOfFate(PackageTypeFate.Unsupported));
            foreach (var t in missing)
                yield return $"   {t.Instances}x {t.SimpleName}";
        }
    }

    private void DumpToLog()
    {
        var report = _report;
        if (report == null)
            return;

        if (_result is { ScriptsMade: > 0 } result)
        {
            Logger.Log($"Package scripts: {result.ScriptsMade} made, {result.ScriptsRunning} ready to run; "
                     + $"{result.ScriptNodesConverted} nodes carried, {result.ScriptNodesUnconverted} not");
            foreach (var (name, count) in result.UnconvertedNodes.OrderByDescending(p => p.Value))
                Logger.Log($"  not carried: {count}x {name}");
            foreach (var (problem, count) in result.ScriptProblems.OrderByDescending(p => p.Value))
                Logger.Log($"  {count}x {problem}");
        }

        Logger.Log($"Package '{CleanName(report.Name)}' ({Path.GetFileName(report.SourcePath)}):");
        Logger.Log($"  {report.SlotCount} slots, {report.ComponentInstances} component instances, built with {report.EngineVersion}");
        foreach (PackageTypeFate fate in Enum.GetValues<PackageTypeFate>())
        {
            var group = report.OfFate(fate).OrderByDescending(t => t.Instances).ToList();
            if (group.Count == 0)
                continue;
            Logger.Log($"  -- {fate}: {group.Sum(t => t.Instances)} instances across {group.Count} types");
            // stripped nodes are summarised never listed, hundreds of node names is exactly the noise this log is
            // meant to cut
            // the few parts our own systems replace are worth naming
            if (fate == PackageTypeFate.Stripped)
            {
                foreach (var t in group.Where(t => !t.IsNode))
                    Logger.Log($"       {t.Instances,5}x {t.SimpleName} (done by our own systems)");
                continue;
            }
            foreach (var t in group)
            {
                var arrow = t.MappedTo != null ? " -> " + t.MappedTo : string.Empty;
                Logger.Log($"       {t.Instances,5}x {t.SimpleName}{arrow}");
            }
        }
        foreach (PackageAssetKind kind in Enum.GetValues<PackageAssetKind>())
        {
            int n = report.AssetsOfKind(kind);
            if (n > 0)
                Logger.Log($"  asset {kind}: {n}");
        }
        if (report.ExternalReferences.Count > 0)
        {
            Logger.Log($"  {report.ExternalReferences.Count} reference(s) point outside the package and are NOT fetched:");
            foreach (var r in report.ExternalReferences)
                Logger.Log("       " + r);
        }
    }

    private static LocaleText ShownName(string? name)
        => Stripped(name) is { Length: > 0 } cleaned ? LocaleText.Plain(cleaned) : PackageImportLocale.Untitled;

    private static string CleanName(string? name)
        => Stripped(name) is { Length: > 0 } cleaned ? cleaned : LocaleManager.ResolveEnglish(PackageImportLocale.Untitled);

    // package names often carry rich-text colour tags that would render as literal markup here
    private static string Stripped(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return string.Empty;

        var sb = new StringBuilder(name.Length);
        int depth = 0;
        foreach (char c in name)
        {
            if (c == '<') { depth++; continue; }
            if (c == '>') { if (depth > 0) depth--; continue; }
            if (depth == 0) sb.Append(c);
        }
        return sb.ToString().Trim();
    }

    // builder style stack not a nested UIBuilder, a private child bypasses the sections VerticalLayout
    // and every line collapses to the default 100x100 box, brilliant -xlinka
    private static void Line(UIBuilder ui, in LocaleText text, float size, color tint)
    {
        if (text.IsEmpty)
            return;

        float height = size + 7f;
        ui.PushStyle().MinHeight(height).FlexibleHeight(0f);
        var label = ui.Text(in text, size, tint);
        // merge the text's measured height with the min row height so wrapped names can grow
        var layout = label.Slot.GetComponent<LayoutElement>()!;
        layout.Precedence.Value = 0;
        layout.AllowZero.Value = true;
        label.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        label.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        label.WordWrap.Value = true;
        ui.PopStyle();
    }

    private static void Spacer(UIBuilder ui, float height)
    {
        ui.PushStyle().MinHeight(height).PreferredHeight(height).FlexibleHeight(0f);
        ui.Next("Spacer");
        ui.PopStyle();
    }
}
