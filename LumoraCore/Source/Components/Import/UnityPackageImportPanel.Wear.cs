// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Helio.UI;
using Lumora.Core.Assets.Interop.Unity;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Components.UI;
using Lumora.Core.Localization;
using Lumora.Core.Logging;
using Lumora.Core.Math;
using Lumora.Core.Security;

namespace Lumora.Core.Components.Import;

// clothing that isn't an avatar going on one of the person's own avatars, worn, standing in the world or fetched from
// the inventory. someone else's never, there's no asking yet -xlinka
public sealed partial class UnityPackageImportPanel
{
    private InventoryPicker? _picker;
    private LocaleText _wearStatus;
    // the avatar the last import of this window built, clothing from another package can go straight on it
    private Slot? _built;

    private void BuildClothingCandidate(UIBuilder ui, UnityImportCandidate c, UnityClothing info)
    {
        var section = SetupSection(ui, ClothingImportLocale.ForAvatar);
        TextureSizeButton(section, MaxTextureSize, BuildCandidate);
        var body = ScrollContent(section);
        Line(body, c.Name, 15f, BodyColor);
        Line(body, UnityImportLocale.From(c.SourcePath), 11f, MutedColor);
        string onto = string.Join(", ", info.LinksOnto.Take(3));
        string meshes = string.Join(", ", info.Follows.Take(3));
        Line(body, info.ByNames ? ClothingImportLocale.ByNames
            : meshes.Length > 0 ? ClothingImportLocale.MadeForFollows(onto, meshes) : ClothingImportLocale.MadeFor(onto), 12f, GoodColor);
        if (info.BodyShapes.Count > 0)
            Line(body, ClothingImportLocale.PullsIn(info.BodyShapes.Count, string.Join(", ", info.BodyShapes.Take(2))
                + (info.BodyShapes.Count > 2 ? $" +{info.BodyShapes.Count - 2}" : "")), 12f, MutedColor);
        if (!_wearStatus.IsEmpty)
            Line(body, _wearStatus, 12f, LossColor);
        Spacer(body, 4f);
        Heading(body, ClothingImportLocale.PutItOn, default);

        var worn = WornAvatar();
        if (worn == null)
            ChoiceRow(body, "avatar", ClothingImportLocale.OnMe, ClothingImportLocale.NotWearing, MutedColor, off: true);
        else if (WearRefusal(worn, out _) is { } refused)
            ChoiceRow(body, "avatar", ClothingImportLocale.OnMe, refused, MutedColor, off: true);
        else
        {
            var (found, total) = UnityClothing.Fit(c, worn);
            ChoiceRow(body, "avatar", ClothingImportLocale.OnMe, total > 0 ? ClothingImportLocale.WornNowFit(worn.SlotName.Value ?? "", found, total)
                : ClothingImportLocale.WornNow(worn.SlotName.Value ?? ""), GoodColor, primary: true, click: () => Wear(worn));
        }
        int here = StandingAvatars().Count(a => WearRefusal(a, out _) == null);
        ChoiceRow(body, "location", ClothingImportLocale.StandingHere, ClothingImportLocale.InThisWorld(here), MutedColor,
            off: here == 0 && StandingAvatars().Count == 0, click: () => OpenPage(BuildStanding));
        ChoiceRow(body, "inventory", ClothingImportLocale.OnSaved, ClothingImportLocale.FromInventory, MutedColor, click: OpenSaved);
        Spacer(body, 4f);
        SetupGrid(section);
        GridButton(section, UnityImportLocale.AsObject, () => RunImport(asAvatar: false), icon: "package");
        GridButton(section, ImportLocale.Close, () => Slot.Destroy(), icon: "close");
    }

    private Slot? WornAvatar()
    {
        var world = ResolveTargetWorld();
        var manager = world?.LocalUser?.Root?.GetRegisteredComponent<AvatarEquipManager>();
        return manager?.CurrentAvatar.Target is { IsDestroyed: false } avatar && OwnParts.Component<AvatarForm>(avatar) != null ? avatar : null;
    }

    private List<Slot> StandingAvatars()
    {
        var world = ResolveTargetWorld();
        var worn = WornAvatar();
        var found = new List<Slot>();
        if (world?.RootSlot == null)
            return found;
        foreach (var form in world.RootSlot.GetComponentsInChildren<AvatarForm>())
        {
            var at = form.Slot;
            if (form.IsDestroyed || ReferenceEquals(at, worn) || worn != null && at.IsDescendantOf(worn) || found.Any(f => at.IsDescendantOf(f)))
                continue;
            found.Add(at);
        }
        return found;
    }

    // null when this person may dress it. a Market avatar that takes added parts gets a line in tag
    private LocaleText? WearRefusal(Slot avatar, out LocaleText tag)
    {
        tag = default;
        var world = avatar.World;
        var me = world?.LocalUser;
        var wearer = avatar.ActiveUserRoot?.ActiveUser;
        if (wearer != null && !ReferenceEquals(wearer, me))
        {
            tag = ClothingImportLocale.Theirs;
            return ClothingImportLocale.WornBy(wearer.UserName.Value ?? "");
        }
        string? account = ItemSeals.ActingAccount(world);
        if (ItemSeals.SealOf(avatar) is { } seal && !seal.IsOwnedBy(account))
        {
            if (seal.IsLicensed && seal.AddsParts && MarketLicences.HoldOf(seal.Listing, account) is MarketHold.Own or MarketHold.Unknown)
            {
                tag = ClothingImportLocale.Market;
                return null;
            }
            tag = ClothingImportLocale.Locked;
            return seal.IsLicensed ? ClothingImportLocale.NoAddedParts : ClothingImportLocale.ProtectedBy(ItemSeals.NameOf(world, seal.Owner));
        }
        if (wearer == null && ItemSeals.SealOf(avatar) == null && ItemSeals.BringerOf(avatar) is { } bringer && !ReferenceEquals(bringer, me))
        {
            tag = ClothingImportLocale.Theirs;
            return ClothingImportLocale.BroughtBy(bringer.UserName.Value ?? "");
        }
        return null;
    }

    private void BuildStanding(UIBuilder ui)
    {
        var c = _selected!;
        var section = SetupSection(ui, ClothingImportLocale.PutItOn);
        var body = ScrollContent(section);
        Heading(body, ClothingImportLocale.InWorld, default);
        var avatars = StandingAvatars();
        if (avatars.Count == 0)
            Line(body, ClothingImportLocale.NoneHere, 12f, MutedColor);
        foreach (var avatar in avatars)
        {
            var name = avatar.SlotName.Value ?? "";
            if (WearRefusal(avatar, out var tag) is { } refused)
            {
                ChoiceRow(body, ItemSeals.SealOf(avatar) != null ? "shield" : "lock", LocaleText.Plain(name), refused, MutedColor, off: true, tag: tag);
                continue;
            }
            var (found, total) = UnityClothing.Fit(c, avatar);
            var target = avatar;
            ChoiceRow(body, tag.IsEmpty ? "avatar" : "market", LocaleText.Plain(name),
                !tag.IsEmpty ? ClothingImportLocale.TakesParts : total > 0 ? ClothingImportLocale.Fit(found, total) : ClothingImportLocale.Yours,
                total > 0 && found < total ? LossColor : MutedColor, tag: tag.IsEmpty ? (LocaleText?)null : tag, click: () => Wear(target));
        }
        Spacer(body, 4f);
        SetupGrid(section);
        GridButton(section, ImportLocale.Close, () => Slot.Destroy(), icon: "close");
    }

    private void OpenSaved()
    {
        _picker ??= new InventoryPicker(() => new CloudInventorySource(), () => ResolveTargetWorld(), () => !IsDestroyed,
            () => RunSynchronously(() => { if (!IsDestroyed && !_importing && _result == null) OpenPage(BuildSaved); }));
        _picker.Open(items: true);
        OpenPage(BuildSaved);
    }

    private void BuildSaved(UIBuilder ui)
    {
        var picker = _picker!;
        var section = SetupSection(ui, ClothingImportLocale.SavedAvatars);
        var body = ScrollContent(section);
        var tiles = picker.Tiles(out _);
        if (picker.Load == InventoryPicker.LoadState.Loading)
            Line(body, ClothingImportLocale.Loading, 12f, MutedColor);
        else if (!string.IsNullOrEmpty(picker.Problem))
            Line(body, LocaleText.Plain(picker.Problem), 12f, LossColor);
        int avatars = 0;
        foreach (var tile in tiles)
        {
            var at = tile;
            if (tile.IsUp)
                ChoiceRow(body, "back", ClothingImportLocale.Up, default, MutedColor, click: () => { picker.Step(at); OpenPage(BuildSaved); });
            else if (tile.Entry.IsFolder)
                ChoiceRow(body, "folder", LocaleText.Plain(tile.Name), LocaleText.Plain(tile.Meta ?? ""), MutedColor, click: () => { picker.Step(at); OpenPage(BuildSaved); });
            else if (tile.Entry.IsAvatar)
            {
                avatars++;
                ChoiceRow(body, "avatar", LocaleText.Plain(tile.Name), LocaleText.Plain(tile.Meta ?? ""), MutedColor, off: !tile.Enabled,
                    click: () => FetchAndWear(at.Entry));
            }
        }
        if (avatars == 0 && picker.Load == InventoryPicker.LoadState.Loaded)
            Line(body, ClothingImportLocale.NoSavedAvatars, 12f, MutedColor);
        Spacer(body, 4f);
        SetupGrid(section);
        GridButton(section, ImportLocale.Close, () => Slot.Destroy(), icon: "close");
    }

    private void FetchAndWear(InventoryEntry entry)
    {
        if (!CanInteract || _importing)
            return;
        _importing = true;
        OpenPage(ui => Message(ui, PackageImportLocale.Importing, ClothingImportLocale.Fetching(entry.Name), BodyColor));
        AvatarWear.Stand(World, entry, report =>
        {
            if (IsDestroyed || !report.Ended)
                return;
            _importing = false;
            if (report.Step == AvatarWear.Step.Standing && report.Avatar is { IsDestroyed: false } avatar)
            {
                if (WearRefusal(avatar, out _) is { } refused)
                {
                    _wearStatus = refused;
                    OpenPage(BuildCandidate);
                    return;
                }
                Wear(avatar);
                return;
            }
            _wearStatus = report.Words;
            OpenPage(BuildCandidate);
        });
    }

    internal void Wear(Slot avatar)
    {
        if (!CanInteract || _importing || TakingRaw || _report == null || _selected == null || avatar.IsDestroyed || RefuseSpawn())
            return;
        if (WearRefusal(avatar, out _) is { } refused)
        {
            _wearStatus = refused;
            OpenPage(BuildCandidate);
            return;
        }
        var world = avatar.World;
        if (world == null || !ReferenceEquals(world, ResolveTargetWorld()))
            return;
        var report = _report;
        var candidate = _selected;
        _wearStatus = default;
        _importing = true;
        OpenPage(ui => Message(ui, PackageImportLocale.Importing, ClothingImportLocale.PuttingOn(candidate.Name, avatar.SlotName.Value ?? ""), BodyColor));

        var target = world.AddSpawnSlot(world.RootSlot, candidate.Name);
        target.GlobalPosition = avatar.GlobalPosition;
        target.GlobalRotation = avatar.GlobalRotation;
        candidate.WearOn = avatar;
        world.StartTask(async () =>
        {
            UnityImportResult result;
            try
            {
                result = await UnityPackageImporter.ImportAsync(report, candidate, target, asAvatar: false, maxTextureSize: MaxTextureSize.Value);
            }
            catch (Exception ex)
            {
                result = new UnityImportResult { FailureReason = ex.Message };
            }
            await WorldContext.ToWorld();
            candidate.WearOn = null;
            var outfit = UnityOutfit.Of(result);
            if (!result.Succeeded || outfit == null || outfit.Pieces.Count == 0)
            {
                if (outfit != null && !avatar.IsDestroyed)
                    UnityOutfit.TakeOff(avatar, outfit.Set);
                if (result.Succeeded)
                    result.FailureReason = LocaleManager.ResolveEnglish(ClothingImportLocale.NothingWent);
            }
            else
            {
                var made = UnityOutfit.SetSlots(avatar, outfit.Set);
                if (made.Count > 0)
                    InspectorUndo.Record(world, SlotExistenceUndoBatch.Created(world, made, UndoLocale.SpawnItem));
            }
            if (!target.IsDestroyed && (target.ChildCount == 0 || !result.Succeeded))
                target.Destroy();
            if (IsDestroyed)
                return;
            _result = result;
            _outfit = result.Succeeded ? outfit : null;
            _importing = false;
            OpenPage(OpenRoot);
        });
    }

    private void BuildWorn(UIBuilder ui)
    {
        var outfit = _outfit!;
        var avatar = outfit.Avatar;
        bool worn = ReferenceEquals(avatar, WornAvatar());
        string folder = UnityOutfit.Folder + " / " + outfit.Set;
        var section = SetupSection(ui, ClothingImportLocale.Title, backButton: false);
        var body = ScrollContent(section);
        Line(body, ClothingImportLocale.IsOn(outfit.Set, avatar.SlotName.Value ?? ""), 15f, BodyColor);
        Line(body, worn ? ClothingImportLocale.OnWorn(folder) : ClothingImportLocale.OnStanding(folder), 12f, MutedColor);
        Spacer(body, 2f);
        var pieces = outfit.Pieces.Where(p => !p.Gone).ToList();
        Heading(body, LocaleText.Plain(outfit.Set), ClothingImportLocale.Pieces(pieces.Count));
        foreach (var piece in pieces)
            PieceRow(body, outfit, piece);
        Spacer(body, 4f);
        NoteBox(body, "save", ClothingImportLocale.KeepIt, _wearStatus.IsEmpty ? ClothingImportLocale.KeepText(avatar.SlotName.Value ?? "") : _wearStatus);
        Spacer(body, 4f);
        SetupGrid(section);
        bool saved = AvatarWear.OwnItemOf(avatar) is { Market: false };
        GridButton(section, saved ? ClothingImportLocale.UpdateSaved : ClothingImportLocale.SaveAvatar, () => Keep(avatar, asNew: false), primary: true, icon: "save");
        GridButton(section, ClothingImportLocale.SaveNew, () => Keep(avatar, asNew: true), icon: "plus");
        GridButton(section, ClothingImportLocale.TakeOff, () =>
        {
            UnityOutfit.TakeOff(avatar, outfit.Set);
            _outfit = null;
            _result = null;
            _wearStatus = default;
            OpenPage(OpenRoot);
        }, DashTheme.Negative, icon: "trash");
        GridButton(section, ClothingImportLocale.Done, FinishClothing, icon: "check");
    }

    private void Keep(Slot avatar, bool asNew)
    {
        if (!CanInteract || avatar.IsDestroyed)
            return;
        _wearStatus = ClothingImportLocale.Saving;
        OpenPage(BuildWorn);
        void Done(InventoryResult result)
        {
            if (IsDestroyed)
                return;
            _wearStatus = LocaleText.Plain(result.Message ?? "");
            if (_outfit != null)
                OpenPage(BuildWorn);
        }
        if (!asNew)
        {
            AvatarWear.Keep(World, avatar, Done);
            return;
        }
        var world = World;
        _ = Inventory.SaveItemHereAsync(avatar, avatar.Name).ContinueWith(t =>
        {
            var result = t.Status == TaskStatus.RanToCompletion ? t.Result : InventoryResult.Failure(InventoryScreenLocale.Failed.Resolve());
            if (result.Ok)
                world.RunSynchronously(() => AvatarWear.NoteSaved(avatar, result.ItemId, avatar.Name, Inventory.Root));
            world.RunSynchronously(() => Done(result));
        });
    }

    // clothing from another package straight onto the avatar this window just built, desktop only, a headset has no
    // file picker so it gets told to bring the package in instead
    private static Input.IFileDialogs? FileDialogs
    {
        get
        {
            var input = Engine.Current?.InputInterface;
            return input == null || input.IsVRActive ? null : input.FileDialogs;
        }
    }

    private void AddClothingPackage()
    {
        var built = _built;
        if (!CanInteract || built == null || built.IsDestroyed || FileDialogs is not { } dialogs)
            return;
        var world = World;
        dialogs.PickOpen(ClothingImportLocale.AddPackage.Resolve(), "", "*.unitypackage;Packages", path =>
        {
            if (string.IsNullOrEmpty(path) || world == null)
                return;
            world.RunSynchronously(() => ReadClothing(path, built));
        });
    }

    private void ReadClothing(string path, Slot avatar)
    {
        if (IsDestroyed || _importing)
            return;
        _importing = true;
        OpenPage(ui => Message(ui, PackageImportLocale.Reading, UnityImportLocale.Unpacking, BodyColor));
        ResolveTargetWorld()?.StartTask(async () =>
        {
            await WorldContext.ToBackground();
            UnityPackageReport? report = null;
            UnityImportCandidate? found = null;
            try
            {
                report = UnityPackageImporter.Read(path);
                foreach (var candidate in report.Candidates.Where(c => !c.IsAvatar && !c.IsWorld))
                {
                    candidate.Prepare(report.Archive);
                    if (UnityClothing.Read(candidate) != null)
                    {
                        found = candidate;
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Warn($"UnityPackageImportPanel: '{Path.GetFileName(path)}' could not be read: {ex.Message}");
            }
            await WorldContext.ToWorld();
            _importing = false;
            if (IsDestroyed || found == null || report == null)
            {
                report?.Dispose();
                if (!IsDestroyed)
                {
                    _wearStatus = ClothingImportLocale.NoClothingIn;
                    OpenPage(OpenRoot);
                }
                return;
            }
            _report?.Dispose();
            _report = report;
            _selected = found;
            _result = null;
            _outfit = null;
            Wear(avatar);
        });
    }

    private void ChoiceRow(UIBuilder ui, string icon, in LocaleText title, in LocaleText sub, color subTint, bool primary = false, bool off = false,
        LocaleText? tag = null, Action? click = null)
    {
        var font = ui.Style.Font;
        var row = FixedRow(ui, "Choice", PieceHeight);
        var fill = primary ? DashTheme.AccentSoft : DashTheme.Surface;
        var panel = SettingsUI.Panel(row, fill, primary ? Soft(DashTheme.Accent, 0.7f) : DashTheme.Outline, DashTheme.RadiusControl);
        if (PaneIcons.WindowOf(row) is { } window)
            PaneIcons.Glyph(row, PaneIcons.Provider(window, icon), off ? DashTheme.TextMuted : primary ? BodyColor : MutedColor).HitTarget.Value = false;
        float left = PaneIcons.Inset + PaneIcons.Size + PaneIcons.Gap + 2f;
        float right = tag != null ? 96f : 16f;
        bool single = sub.IsEmpty;
        RowLabel(row, "Title", font, title, DashTheme.FontBody, off ? DashTheme.TextMuted : BodyColor, left, single ? 19f : 10f, 22f, right);
        if (!single)
            RowLabel(row, "Sub", font, sub, 12f, off ? DashTheme.TextMuted : subTint, left, 32f, 18f, right);
        if (tag is { } word)
        {
            var chip = SettingsUI.Child(row, "Tag", new float2(1f, 0.5f), new float2(1f, 0.5f), new float2(-88f, -11f), new float2(-14f, 11f));
            SettingsUI.Panel(chip, DashTheme.Field, DashTheme.OutlineStrong, DashTheme.RadiusChip);
            var label = SettingsUI.FillLabel(chip, "Word", font, 11f, DashTheme.TextDim);
            LocaleTextRegistry.Bind(label, word);
            label.HitTarget.Value = false;
        }
        if (off || click == null)
            return;
        var button = row.AttachComponent<RoundedButton>();
        button.CornerRadius.Value = DashTheme.RadiusControl;
        button.Clicked += (_, _) =>
        {
            if (CanInteract)
                click();
        };
        button.HoverEntered += _ => SettingsUI.SetFill(panel, primary ? Soft(DashTheme.Accent, 0.26f) : DashTheme.SurfaceHover);
        button.HoverExited += _ => SettingsUI.SetFill(panel, fill);
    }

    private static void NoteBox(UIBuilder ui, string icon, in LocaleText title, in LocaleText text)
    {
        var font = ui.Style.Font;
        var row = FixedRow(ui, "Note", 70f);
        SettingsUI.Panel(row, DashTheme.Field, Soft(DashTheme.Accent, 0.45f), DashTheme.RadiusControl);
        var iconHost = SettingsUI.Child(row, "IconHost", new float2(0f, 1f), new float2(0f, 1f), new float2(0f, -40f), new float2(50f, 0f));
        if (PaneIcons.WindowOf(row) is { } window)
            PaneIcons.Glyph(iconHost, PaneIcons.Provider(window, icon), DashTheme.Accent).HitTarget.Value = false;
        float left = PaneIcons.Inset + PaneIcons.Size + PaneIcons.Gap + 2f;
        RowLabel(row, "Title", font, title, 14f, BodyColor, left, 9f, 22f, 14f);
        var words = SettingsUI.Label(row, "Text", font, 12f, MutedColor, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, new float2(left, 8f), new float2(-14f, -32f));
        words.WordWrap.Value = true;
        words.Ellipsis.Value = false;
        words.VerticalAlignment.Value = TextVerticalAlignment.Top;
        LocaleTextRegistry.Bind(words, text);
        words.HitTarget.Value = false;
    }
}
