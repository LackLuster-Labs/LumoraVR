// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Assets.Interop.Unity;
using Lumora.Core.Components.UI;
using Lumora.Core.Localization;
using Lumora.Core.Logging;
using Lumora.Core.Management;
using Lumora.Core.Math;
using Lumora.Core.Templates;

namespace Lumora.Core.Components.Import;

[ComponentCategory("Assets/Import")]
public sealed partial class UnityPackageImportPanel : ImportPanel
{
    public readonly Sync<int> MaxTextureSize = new(-1);
    private UnityPackageReport? _report;
    private UnityImportCandidate? _selected;
    private UnityImportResult? _result;
    private LocaleText? _error;
    // a refusal of our own, shown in place of the result's English
    private LocaleText? _failure;
    private bool _reading;
    private bool _importing;

    protected override LocaleText TitleText => UnityImportLocale.Title;
    protected override float2 CanvasSize => new float2(460f, 600f);

    private static readonly color BodyColor = DashTheme.Text;
    private static readonly color GoodColor = DashTheme.Positive;
    private static readonly color LossColor = DashTheme.Warning;
    private static readonly color MutedColor = DashTheme.TextDim;

    protected override void OpenRoot(UIBuilder ui)
    {
        if (_report == null && _error == null)
        {
            BeginRead();
            Message(ui, PackageImportLocale.Reading, UnityImportLocale.Unpacking, BodyColor);
            return;
        }
        if (_error is { } error)
        {
            Message(ui, PackageImportLocale.CantRead, error, LossColor);
            return;
        }
        if (_importing)
        {
            Message(ui, PackageImportLocale.Importing, UnityImportLocale.BringingIn(_selected?.Name), BodyColor);
            return;
        }
        if (_result != null)
        {
            if (_outfit is { Set.Length: > 0 })
                BuildWorn(ui);
            else if (_outfit != null)
                BuildClothing(ui);
            else
                BuildOutcome(ui);
            return;
        }
        BuildContents(ui);
    }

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
            UnityPackageReport? report = null;
            LocaleText? error = null;
            try
            {
                report = UnityPackageImporter.Read(path);
                if (report.Candidates.Count == 0)
                    error = UnityImportLocale.Empty;
            }
            catch (Exception ex)
            {
                error = ex is InvalidDataException or IOException ? LocaleText.Plain(ex.Message) : UnityImportLocale.NotUnity(ex.Message);
            }

            await WorldContext.ToWorld();
            if (IsDestroyed || TakingRaw)
            {
                report?.Dispose();
                return;
            }
            _report = report;
            _error = error;
            _reading = false;
            OpenPage(OpenRoot);
        });
    }

    private void BuildContents(UIBuilder ui)
    {
        var report = _report!;
        var section = SetupSection(ui, PackageImportLocale.Contents, backButton: false);
        var body = ScrollContent(section);
        Line(body, report.Archive.Name, 15f, BodyColor);
        Line(body, UnityImportLocale.ModelsMaterialsTextures(report.Models, report.Materials, report.Textures), 12f, MutedColor);
        if (report.Animations > 0)
            Line(body, UnityImportLocale.ClipsAndControllers(report.AnimationClips, report.AnimatorControllers), 12f, MutedColor);
        Spacer(body, 6f);

        var inline = InlineListing(report);
        Listing(body, report.Candidates.Where(c => c.Section == inline));
        foreach (var listing in new[] { UnityImportCandidate.Listing.World, UnityImportCandidate.Listing.Scene, UnityImportCandidate.Listing.OlderScene,
            UnityImportCandidate.Listing.Prefab, UnityImportCandidate.Listing.ModelFile })
        {
            if (listing == inline)
                continue;
            var entries = report.Candidates.Where(c => c.Section == listing).ToList();
            if (entries.Count == 0)
                continue;
            int files = entries.Select(c => c.SourcePath).Distinct().Count();
            var shown = listing;
            ActionButton(body, Count(listing, entries.Count, files),
                () => { if (CanInteract) OpenPage(ui2 => BuildListing(ui2, shown)); }, icon: "files");
        }

        Spacer(body, 8f);
        Line(body, PackageImportLocale.NotCarriedOver, 12f, BodyColor);
        if (report.Shaders > 0)
            Line(body, UnityImportLocale.Shaders(report.Shaders), 12f, LossColor);
        if (report.Scripts > 0)
            Line(body, UnityImportLocale.Scripts(report.Scripts), 12f, LossColor);
        foreach (var note in report.Notes.Take(4))
            Line(body, note, 11f, MutedColor);

        Spacer(body, 8f);
        SetupGrid(section);
        GridButton(section, ImportLocale.AsRaw, AsRawFile, BackColor, icon: "document");
        GridButton(section, ImportLocale.Close, () => Slot.Destroy(), icon: "close");
    }

    // what the package is for shown first, its avatars, else a world that really is one, else whatever comes first
    private static UnityImportCandidate.Listing InlineListing(UnityPackageReport report)
    {
        if (report.Candidates.Any(c => c.Section == UnityImportCandidate.Listing.Scene))
            return UnityImportCandidate.Listing.Scene;
        if (report.Candidates.Any(c => c.IsAvatar))
            return report.Candidates.Where(c => c.IsAvatar).Min(c => c.Section);
        if (report.Candidates.Any(c => c.IsWorld && c.WorldWeight >= UnityWorldCandidates.PlainlyAWorld))
            return UnityImportCandidate.Listing.World;
        return report.Candidates.Where(c => !c.IsWorld).Select(c => c.Section).DefaultIfEmpty(UnityImportCandidate.Listing.World).Min();
    }

    private void BuildListing(UIBuilder ui, UnityImportCandidate.Listing listing)
    {
        var section = SetupSection(ui, ListingTitle(listing));
        var body = ScrollContent(section);
        Listing(body, _report!.Candidates.Where(c => c.Section == listing));
    }

    private void Listing(UIBuilder body, System.Collections.Generic.IEnumerable<UnityImportCandidate> candidates)
    {
        string? group = null;
        foreach (var candidate in candidates)
        {
            bool modelFile = candidate.Section == UnityImportCandidate.Listing.ModelFile;
            if (!modelFile && candidate.SourcePath != group)
            {
                group = candidate.SourcePath;
                Spacer(body, 2f);
                Line(body, candidate.SourceName, 12f, MutedColor);
            }
            var picked = candidate;
            ActionButton(body, modelFile ? Path.GetFileName(candidate.SourcePath) : candidate.Name, () => Pick(picked), primary: candidate.IsAvatar,
                icon: candidate.IsAvatar ? "avatar" : candidate.IsWorld ? "worlds" : "package");
        }
    }

    private static LocaleText ListingTitle(UnityImportCandidate.Listing listing) => listing switch
    {
        UnityImportCandidate.Listing.World => UnityImportLocale.Worlds,
        UnityImportCandidate.Listing.Scene => UnityImportLocale.Scenes,
        UnityImportCandidate.Listing.OlderScene => UnityImportLocale.OlderScenes,
        UnityImportCandidate.Listing.Prefab => UnityImportLocale.Prefabs,
        _ => UnityImportLocale.ModelFiles,
    };

    private static LocaleText Count(UnityImportCandidate.Listing listing, int entries, int files) => listing switch
    {
        UnityImportCandidate.Listing.ModelFile => UnityImportLocale.ListingCount(ListingTitle(listing), entries),
        UnityImportCandidate.Listing.Prefab => UnityImportLocale.ListingCount(ListingTitle(listing), entries),
        UnityImportCandidate.Listing.World => UnityImportLocale.ListingCount(ListingTitle(listing), entries),
        UnityImportCandidate.Listing.OlderScene => UnityImportLocale.ListingInFiles(ListingTitle(listing), entries, files),
        _ => UnityImportLocale.ListingInScenes(ListingTitle(listing), entries, files),
    };

    // a scene avatar's full setup is read when picked, off the world thread
    private void Pick(UnityImportCandidate candidate)
    {
        if (!CanInteract || _report == null)
            return;
        _selected = candidate;
        if (candidate.IsPrepared)
        {
            OpenPage(BuildCandidate);
            return;
        }
        var report = _report;
        OpenPage(ui => Message(ui, UnityImportLocale.ReadingSetup, UnityImportLocale.ReadingHow(candidate.SourceName, candidate.Name), BodyColor));
        ResolveTargetWorld()?.StartTask(async () =>
        {
            await WorldContext.ToBackground();
            try
            {
                candidate.Prepare(report.Archive);
            }
            catch (Exception ex)
            {
                candidate.Notes.Add(UnityImportLocale.SetupUnreadable(ex.Message).Resolve());
            }
            await WorldContext.ToWorld();
            if (IsDestroyed || !ReferenceEquals(_selected, candidate))
                return;
            OpenPage(BuildCandidate);
        });
    }

    private void BuildCandidate(UIBuilder ui)
    {
        var c = _selected!;
        if (c.IsWorld)
        {
            BuildWorldCandidate(ui, c);
            return;
        }
        if (!c.IsAvatar && UnityClothing.Read(c) is { } clothing)
        {
            BuildClothingCandidate(ui, c, clothing);
            return;
        }
        var section = SetupSection(ui, c.IsAvatar ? UnityImportLocale.Avatar : UnityImportLocale.Model);
        TextureSizeButton(section, MaxTextureSize, BuildCandidate);
        var body = ScrollContent(section);
        Line(body, c.Name, 15f, BodyColor);
        Line(body, UnityImportLocale.From(c.SourcePath), 11f, MutedColor);
        if (c.OwnObjects)
            Line(body, UnityImportLocale.OwnMeshes(c.Meshes.Count), 11f, MutedColor);
        else
            Line(body, UnityImportLocale.ModelFile(Path.GetFileName(c.Model.Path)), 11f, MutedColor);
        if (c.Parts.Count > 0)
            Line(body, UnityImportLocale.PlacedModels(c.Parts.Count, string.Join(", ", c.Parts.Select(p => p.Root.Name).Distinct().Take(8))), 12f, GoodColor);
        foreach (var note in c.Notes.Take(4))
            Line(body, note, 11f, MutedColor);
        int materials = c.MaterialGuids().Distinct().Count();
        if (materials > 0)
            Line(body, UnityImportLocale.MaterialsSet(materials), 12f, GoodColor);
        int off = c.ActiveById.Count(a => !a.Value) + c.EnabledById.Count(a => !a.Value) + c.ActiveByName.Count(a => !a.Value);
        if (off > 0)
            Line(body, UnityImportLocale.SwitchedOff(off), 12f, MutedColor);
        if (c.IsAvatar)
            Line(body, c.Descriptor != null ? UnityImportLocale.HasDescriptor : UnityImportLocale.HasRig, 12f, GoodColor);
        if (c.Links.Count > 0)
            Line(body, UnityImportLocale.FuryLinks(c.Links.Count), 12f, BodyColor);
        if (c.Toggles.Count > 0)
            Line(body, UnityImportLocale.FuryToggles(c.Toggles.Count), 12f, GoodColor);
        if (c.Gestures.Count > 0)
            Line(body, UnityImportLocale.FuryGestures(c.Gestures.Count), 12f, GoodColor);
        if (c.Constraints.Count > 0)
            Line(body, UnityImportLocale.Constraints(c.Constraints.Count), 12f, GoodColor);
        if (c.RigParts.Count > 0)
            Line(body, UnityImportLocale.BodySolvers(c.RigParts.Count), 12f, GoodColor);
        if (c.LeftBehind.Count > 0)
            Line(body, UnityImportLocale.FuryLeftBehind(string.Join(", ", c.LeftBehind.Select(f => f.Value > 1 ? $"{f.Key} x{f.Value}" : f.Key))), 12f, LossColor);

        Spacer(body, 8f);
        SetupGrid(section);
        GridButton(section, UnityImportLocale.AsAvatar, () => RunImport(asAvatar: true), primary: c.IsAvatar, icon: "avatar");
        GridButton(section, UnityImportLocale.AsObject, () => RunImport(asAvatar: false), primary: !c.IsAvatar, icon: "package");
    }

    private void BuildWorldCandidate(UIBuilder ui, UnityImportCandidate c)
    {
        var section = SetupSection(ui, UnityImportLocale.World);
        TextureSizeButton(section, MaxTextureSize, page => BuildWorldCandidate(page, c));
        var body = ScrollContent(section);
        Line(body, c.Name, 15f, BodyColor);
        Line(body, UnityImportLocale.From(c.SourcePath), 11f, MutedColor);
        Line(body, UnityImportLocale.WorldObjects(c.WorldObjects, c.Renderers), 12f, GoodColor);
        Line(body, UnityImportLocale.WorldHere, 12f, MutedColor);
        Line(body, UnityImportLocale.WorldScripts, 12f, LossColor);
        Spacer(body, 8f);
        SetupGrid(section);
        GridButton(section, UnityImportLocale.OpenAsNewWorld, RunNewWorldImport, primary: true, icon: "new-world");
        GridButton(section, UnityImportLocale.ImportWorld, RunWorldImport, icon: "worlds");
        GridButton(section, ImportLocale.Close, () => Slot.Destroy(), icon: "close");
    }

    // built behind the world the user is in, then opened whole. a package with no ground of its own goes on the Grid's -xlinka
    internal void RunNewWorldImport()
    {
        if (!CanInteract || _importing || TakingRaw || _report == null || _selected?.WorldFile == null)
            return;
        var manager = Engine.Current?.WorldManager;
        var here = World;
        if (manager == null || here == null)
            return;
        var report = _report;
        var candidate = _selected;
        string template = candidate.WorldHasGround ? "" : "Grid";
        var world = manager.HostNewWorld(template, candidate.Name, EngineSettings.DefaultJoinLevel, 16,
            WorldTemplates.DefaultMode(template), focus: false);
        if (world == null)
        {
            _result = new UnityImportResult { FailureReason = LocaleManager.ResolveEnglish(UnityImportLocale.NoNewWorld) };
            _failure = UnityImportLocale.NoNewWorld;
            OpenPage(OpenRoot);
            return;
        }
        _importing = true;
        OpenPage(OpenRoot);

        world.StartTask(async () =>
        {
            UnityImportResult result;
            try
            {
                // template first, its spawns decide how the import admits users
                await WorldContext.ToBackground();
                while (world.IsLoading)
                    await Task.Delay(50);
                await WorldContext.ToWorld();
                var target = world.RootSlot.AddSlot(candidate.Name);
                await WorldContext.ToBackground();
                result = await UnityWorldImporter.ImportAsync(report, candidate.WorldFile, target, ownWorld: true, maxTextureSize: MaxTextureSize.Value);
            }
            catch (Exception ex)
            {
                result = new UnityImportResult { FailureReason = ex.Message };
            }
            here.RunSynchronously(() =>
            {
                if (result.Succeeded)
                    manager.SwitchToWorld(world);
                else
                    manager.DestroyWorld(world);
                if (IsDestroyed)
                    return;
                _result = result;
                _importing = false;
                if (result.Succeeded)
                {
                    foreach (var note in result.Notes)
                        Logger.Log("UnityWorld: " + note);
                    Slot.Destroy();
                }
                else
                {
                    OpenPage(OpenRoot);
                }
            });
        });
    }

    internal void RunWorldImport()
    {
        if (!CanInteract || _importing || TakingRaw || _report == null || _selected?.WorldFile == null || RefuseSpawn())
            return;
        var world = ResolveTargetWorld();
        if (world == null)
            return;
        var report = _report;
        var candidate = _selected;
        _importing = true;
        OpenPage(OpenRoot);

        var target = world.AddSpawnSlot(world.RootSlot, candidate.Name);
        target.GlobalPosition = Slot.GlobalPosition;
        target.GlobalRotation = floatQ.Identity;

        world.StartTask(async () =>
        {
            await WorldContext.ToBackground();
            UnityImportResult result;
            try
            {
                result = await UnityWorldImporter.ImportAsync(report, candidate.WorldFile, target, maxTextureSize: MaxTextureSize.Value);
            }
            catch (Exception ex)
            {
                result = new UnityImportResult { FailureReason = ex.Message };
            }
            await WorldContext.ToWorld();
            if (!result.Succeeded && !target.IsDestroyed)
                target.Destroy();
            if (IsDestroyed)
                return;
            _result = result;
            _importing = false;
            OpenPage(OpenRoot);
        });
    }

    internal void RunImport(bool asAvatar)
    {
        if (!CanInteract || _importing || TakingRaw || _report == null || _selected == null || RefuseSpawn())
            return;
        var world = ResolveTargetWorld();
        if (world == null)
            return;
        var report = _report;
        var candidate = _selected;
        _importing = true;
        OpenPage(OpenRoot);

        var target = world.AddSpawnSlot(world.RootSlot, candidate.Name);
        target.GlobalPosition = Slot.GlobalPosition;
        target.GlobalRotation = Slot.GlobalRotation;

        world.StartTask(async () =>
        {
            UnityImportResult result;
            try
            {
                result = await UnityPackageImporter.ImportAsync(report, candidate, target, asAvatar, maxTextureSize: MaxTextureSize.Value);
            }
            catch (Exception ex)
            {
                result = new UnityImportResult { FailureReason = ex.Message };
            }
            await WorldContext.ToWorld();
            if (!result.Succeeded && !target.IsDestroyed)
                target.Destroy();
            else if (asAvatar && !target.IsDestroyed)
                Lumora.Core.Security.ItemSeals.ProtectImported(target);
            if (IsDestroyed)
                return;
            _result = result;
            _outfit = result.Succeeded && asAvatar && UnityOutfit.Of(result) is { IsEmpty: false } outfit ? outfit : null;
            _built = result.Succeeded && asAvatar && !target.IsDestroyed ? OwnParts.Component<Avatar.AvatarForm>(target)?.Slot ?? result.Root : null;
            _importing = false;
            OpenPage(OpenRoot);
        });
    }

    private void BuildOutcome(UIBuilder ui)
    {
        ReleaseClaim(Panel?.ContentSlot);
        var r = _result!;
        var section = SetupSection(ui, r.Succeeded ? PackageImportLocale.Imported : PackageImportLocale.Failed, backButton: false);
        var body = ScrollContent(section);
        if (!r.Succeeded)
        {
            Line(body, _failure ?? r.FailureReason, 13f, LossColor);
        }
        else
        {
            Line(body, _selected?.Name, 15f, BodyColor);
            if (!_selected!.IsWorld)
                Line(body, UnityImportLocale.SurfacesMatched(r.SurfacesMatched), 12f, GoodColor);
            if (r.SurfacesUnmatched > 0)
                Line(body, UnityImportLocale.SurfacesUnmatched(r.SurfacesUnmatched), 12f, LossColor);
            if (r.MaterialsByFamily.Count > 0)
                Line(body, string.Join(", ", r.MaterialsByFamily.Select(f => UnityImportLocale.Family(f.Value, Family(f.Key)).Resolve())), 12f, BodyColor);
            Line(body, UnityImportLocale.Textures(r.TexturesImported), 12f, BodyColor);
            if (r.Models > 0)
                Line(body, UnityImportLocale.MoreModels(r.Models), 12f, GoodColor);
            if (r.Chains > 0 || r.ChainsSkipped > 0)
                Line(body, r.ChainsSkipped > 0 ? UnityImportLocale.ChainsSkipped(r.Chains, r.Colliders, r.ChainsSkipped) : UnityImportLocale.Chains(r.Chains, r.Colliders),
                    12f, r.ChainsSkipped > 0 ? LossColor : GoodColor);
            if (r.VisemesMapped)
                Line(body, UnityImportLocale.Visemes, 12f, GoodColor);
            if (r.Links > 0 || r.LinksSkipped > 0)
                Line(body, r.LinksSkipped > 0 ? UnityImportLocale.LinksSkipped(r.Links, r.LinksSkipped) : UnityImportLocale.Links(r.Links),
                    12f, r.LinksSkipped > 0 || r.LinkWarnings.Count > 0 ? LossColor : BodyColor);
            if (r.LinkBonesMatched > 0 || r.LinkBonesMerged > 0 || r.LinkBonesKept > 0)
                Line(body, UnityImportLocale.LinkBones(r.LinkBonesMatched, r.LinkBonesMerged, r.LinkBonesKept), 12f, BodyColor);
            foreach (var warning in r.LinkWarnings.Distinct())
                Line(body, warning, 12f, LossColor);
            if (r.Toggles > 0)
                Line(body, UnityImportLocale.Switches(r.Toggles), 12f, GoodColor);
            if (r.Sliders > 0)
                Line(body, UnityImportLocale.Dials(r.Sliders), 12f, GoodColor);
            if (r.Pads > 0)
                Line(body, UnityImportLocale.Pads(r.Pads), 12f, GoodColor);
            if (r.Gestures > 0)
                Line(body, UnityImportLocale.Gestures(r.Gestures), 12f, GoodColor);
            if (r.Constraints > 0)
                Line(body, UnityImportLocale.Constraints(r.Constraints), 12f, GoodColor);
            if (r.BodySolvers > 0)
                Line(body, UnityImportLocale.BodySolvers(r.BodySolvers), 12f, GoodColor);
            if (r.Contacts > 0)
                Line(body, UnityImportLocale.Contacts(r.Contacts), 12f, GoodColor);
            if (r.Animations > 0)
                Line(body, UnityImportLocale.ClipsConverted(r.Animations), 12f, GoodColor);
            if (r.AnimationControllers > 0)
                Line(body, UnityImportLocale.LiveControllers(r.AnimationControllers), 12f, GoodColor);
            foreach (var note in r.Notes.Take(6))
                Line(body, note, 11f, MutedColor);
        }
        Spacer(body, 8f);
        SetupGrid(section);
        GridButton(section, UnityImportLocale.Another, () =>
        {
            _result = null;
            _failure = null;
            _outfit = null;
            _wearStatus = default;
            ClaimCanvas(Panel?.ContentSlot, ImportingUser);
            OpenPage(OpenRoot);
        }, icon: "back");
        GridButton(section, ImportLocale.Close, () => Slot.Destroy(), icon: "close");
    }

    private static LocaleText Family(UnityShaderFamily family) => family switch
    {
        UnityShaderFamily.Poiyomi => UnityImportLocale.Poiyomi,
        UnityShaderFamily.LilToon => UnityImportLocale.LilToon,
        UnityShaderFamily.UnityChanToon => UnityImportLocale.ChanToon,
        UnityShaderFamily.MToon => UnityImportLocale.MToon,
        UnityShaderFamily.Xiexe => UnityImportLocale.Xiexe,
        UnityShaderFamily.Toon => UnityImportLocale.Toon,
        UnityShaderFamily.Standard => UnityImportLocale.Standard,
        UnityShaderFamily.StandardSpecular => UnityImportLocale.StandardSpecular,
        UnityShaderFamily.Unlit => UnityImportLocale.Unlit,
        _ => UnityImportLocale.UnknownShader,
    };

    public override void OnDestroy()
    {
        // thousands of extracted files go with it, half a second of deleting that doesn't belong on a frame
        if (_report is { } report)
            Task.Run(report.Dispose);
        _report = null;
        base.OnDestroy();
    }

    private void Message(UIBuilder ui, in LocaleText title, in LocaleText text, color tint)
    {
        var body = SetupSection(ui, title, backButton: false);
        body.PushStyle().FlexibleHeight(1f);
        var msg = body.Text(text, 14f, tint);
        msg.HorizontalAlignment.Value = TextHorizontalAlignment.Center;
        msg.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        msg.WordWrap.Value = true;
        body.PopStyle();
        // a big package unpacks for a while, the file itself needs none of that so its on offer from the start
        if (_error != null || _reading)
        {
            SetupGrid(body);
            GridButton(body, ImportLocale.AsRaw, AsRawFile, BackColor, icon: "document");
            GridButton(body, ImportLocale.Close, () => Slot.Destroy(), icon: "close");
        }
    }

    private static void Line(UIBuilder ui, in LocaleText text, float size, color tint)
    {
        if (text.IsEmpty)
            return;
        ui.PushStyle().MinHeight(size + 7f).FlexibleHeight(0f);
        var label = ui.Text(in text, size, tint);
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
