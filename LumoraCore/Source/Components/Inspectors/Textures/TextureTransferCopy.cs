// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Assets;
using Lumora.Core.Components.UI;
using Lumora.Core.Localization;
using Lumora.Core.Networking.Session;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Security;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components;

public sealed class TextureTransferOutcome
{
    // not empty = nothing was written
    public LocaleText Refusal;
    // who has to say yes before the new avatar can change
    public User? Ask;
    public int Materials, Textures, Others, Blocks, Slots, Skipped, Already, Driven, Refused, Links, Kept;

    public bool Done => Refusal.IsEmpty;
}

// copy each referenced asset once and remap references before the old avatar can be removed
// protection checks use the presser and the source avatar stays read-only - xlinka
public static class TextureTransferCopy
{
    public const string GroupName = "Transferred";

    // WHAT STOPS IT
    // read for the viewer while the panel shows and again for the presser on a press, the gate still has the last word

    public static LocaleText Refusal(TextureTransferPlan plan, User? actor, out User? ask)
    {
        ask = null;
        var from = plan.FromRoot;
        var to = plan.ToRoot;
        if (from == null || to == null)
            return LocaleText.Empty;
        if (plan.Same)
            return TransferTextureLocale.Same;
        if (plan.Nested)
            return TransferTextureLocale.Nested;
        var world = to.World;
        string? account = ItemSeals.AccountOf(actor);
        if (ProtectionAgainst(from, to, account) is { } seal)
            return seal.State == SealState.Broken
                ? TransferTextureLocale.ProtectedBroken(NameOf(from))
                : TransferTextureLocale.Protected(ItemSeals.NameOf(world, seal.Owner), NameOf(from));
        if ((WizardReach.Of(to) & WizardUnder.Marked) != 0)
            return TransferTextureLocale.ToMarked(NameOf(to));
        if (ItemSeals.Judge(to, account, SealRule.Inspect, out _, out var blocking) == SealVerdict.Refused)
            return TransferTextureLocale.ToProtected(NameOf(to), ItemSeals.NameOf(world, blocking?.Owner));
        // the host and builders are people too, nobody changes what someone holds or wears without their yes
        var person = SessionEditConsent.PersonOf(to, actor);
        if (person != null && !SessionEditConsent.Allows(person, actor))
        {
            ask = person;
            return TransferTextureLocale.NeedsYes(NameOf(to), SessionPermissionsPanel.DisplayName(person));
        }
        return LocaleText.Empty;
    }

    // a signed protection on the old avatar, above it or anywhere in it, that isn't the presser's own and isn't
    // over the new avatar as well. a broken one refuses everyone, the owner too
    public static AvatarProtection? ProtectionAgainst(Slot from, Slot to, string? account)
    {
        var world = from.World;
        if (world == null || ItemSeals.CountIn(world) == 0)
            return null;
        foreach (var seal in ItemSeals.In(world))
        {
            if (seal.IsDestroyed || !seal.IsSigned || !ItemSeals.Covers(seal, from) || ItemSeals.Covers(seal, to) || ItemSeals.IsIntruder(seal))
                continue;
            if (seal.State != SealState.Broken && seal.IsOwnedBy(account))
                continue;
            return seal;
        }
        return null;
    }

    public static string NameOf(Slot? slot) => slot?.Name.Value is { Length: > 0 } name ? name : TransferTextureLocale.Unnamed.Resolve();

    // THE PRESS, on the presser's machine with the presser's history

    public static TextureTransferOutcome Run(TextureTransferPlan plan, User? actor, UndoManager? undo, LocaleText step)
    {
        var outcome = new TextureTransferOutcome();
        var from = plan.FromRoot;
        var to = plan.ToRoot;
        var world = to?.World;
        if (from == null || to == null || world == null)
        {
            outcome.Refusal = TransferTextureLocale.NeedBoth;
            return outcome;
        }
        outcome.Refusal = Refusal(plan, actor, out outcome.Ask);
        if (!outcome.Done)
            return outcome;
        if (world.DataModelPermissions is { } gate && !gate.AllowsPlacingUnder(null, to))
        {
            outcome.Refusal = TransferTextureLocale.SessionRefuses(NameOf(to));
            return outcome;
        }

        var work = new List<(TransferRow Row, Component Source)>();
        foreach (var row in plan.Rows)
        {
            if (row.From?.Material is Component { IsDestroyed: false } source)
                work.Add((row, source));
            else
                outcome.Skipped++;
        }
        var blocks = BlockPairs(plan);
        if (work.Count == 0 && blocks.Count == 0)
        {
            outcome.Refusal = TransferTextureLocale.NothingToDo;
            return outcome;
        }

        var gather = new Gather(from, to);
        foreach (var (_, source) in work)
            gather.Take(source);
        foreach (var (_, old) in blocks)
        {
            for (int i = 0; i < old.MaterialPropertyBlocks.Count; i++)
            {
                if (old.MaterialPropertyBlocks[i] is Component block)
                    gather.Take(block);
            }
        }
        outcome.Kept = gather.Kept;

        // each part on its own too, a material can sit inside some other protected thing than the avatar
        string? account = ItemSeals.AccountOf(actor);
        foreach (var part in gather.Order)
        {
            if (part.Slot is { } at && ItemSeals.RefusesComponentOut(at, to, account))
            {
                var seal = ItemSeals.SealOf(at);
                outcome.Refusal = seal?.State == SealState.Broken
                    ? TransferTextureLocale.ProtectedBroken(NameOf(at))
                    : TransferTextureLocale.Protected(ItemSeals.NameOf(world, seal?.Owner), NameOf(at));
                return outcome;
            }
            if (!ComponentExecutionPolicy.CanAttach(part.GetType(), world))
            {
                outcome.Refusal = TransferTextureLocale.CantCopy(TextureTransferPlan.KindName(part));
                return outcome;
            }
        }

        using (undo != null ? undo.BeginBatch(step) : default)
        {
            var created = new List<Slot>();
            var before = new Dictionary<Component, MaterialSlotsUndoBatch.State>();
            var copies = new Dictionary<Component, Component>();
            try
            {
                CopyParts(gather, to, created, copies, outcome);
                Remap(copies, from, to, outcome);
                foreach (var (row, source) in work)
                {
                    var wanted = copies.TryGetValue(source, out var copy) ? copy : gather.IsOwn(source) ? source : null;
                    if (wanted is not IAssetProvider<MaterialAsset> material)
                    {
                        outcome.Refused++;
                        continue;
                    }
                    if (ReferenceEquals(row.To.Material, material) && row.To.Field != null)
                    {
                        outcome.Already++;
                        continue;
                    }
                    var renderer = row.To.Owner.Renderer;
                    if (!before.ContainsKey(renderer))
                        before[renderer] = MaterialSlotsUndoBatch.Capture(renderer);
                    Count(outcome, WriteSlot(row.To, material));
                }
                foreach (var (fresh, old) in blocks)
                {
                    if (!before.ContainsKey(fresh))
                        before[fresh] = MaterialSlotsUndoBatch.Capture(fresh);
                    WriteBlocks(fresh, old, copies, gather, outcome);
                }
            }
            catch (UnauthorizedAccessException ex)
            {
                // the gate said no part way, what did land is still one step to undo
                LumoraLogger.Warn($"TransferTextures: refused part way: {ex.Message}");
                outcome.Refused++;
            }
            finally
            {
                // recorded in the order it happened so an undo puts the slots back first and takes the copies out last
                if (undo != null)
                {
                    if (created.Count > 0)
                        undo.Record(SlotExistenceUndoBatch.Created(world, created, step));
                    foreach (var (renderer, state) in before)
                        undo.Record(MaterialSlotsUndoBatch.Between(renderer, state, step));
                }
            }
        }
        return outcome;
    }

    private static void Count(TextureTransferOutcome outcome, WizardWrite write)
    {
        switch (write)
        {
            case WizardWrite.Changed: outcome.Slots++; break;
            case WizardWrite.Already: outcome.Already++; break;
            case WizardWrite.Driven: outcome.Driven++; break;
            default: outcome.Refused++; break;
        }
    }

    // a new renderer and the old one it was matched with, when the new one takes a slot from it and the old one
    // carries property blocks
    private static List<(MeshRenderer Fresh, MeshRenderer Old)> BlockPairs(TextureTransferPlan plan)
    {
        var pairs = new List<(MeshRenderer, MeshRenderer)>();
        foreach (var fresh in plan.To)
        {
            if (fresh.Renderer is not MeshRenderer drawn || fresh.Pair?.Renderer is not MeshRenderer old || old.MaterialPropertyBlocks.Count == 0)
                continue;
            foreach (var row in plan.Rows)
            {
                if (ReferenceEquals(row.To.Owner, fresh) && ReferenceEquals(row.From?.Owner, fresh.Pair))
                {
                    pairs.Add((drawn, old));
                    break;
                }
            }
        }
        return pairs;
    }

    // retain references to assets that need their own slot hierarchy; this operation does not copy their objects
    // copy other dependencies under the first material that needs them - xlinka
    private sealed class Gather
    {
        private readonly Slot _from;
        private readonly Slot _to;
        public readonly List<Component> Order = new();
        public readonly Dictionary<Component, Component> RootOf = new();
        private readonly HashSet<Component> _seen = new();
        public int Kept;

        public Gather(Slot from, Slot to)
        {
            _from = from;
            _to = to;
        }

        public bool IsOwn(Component part) => part.Slot is { } at && ItemSeals.IsWithin(at, _to);

        public void Take(Component root)
        {
            if (IsOwn(root))
                return;
            Visit(root, root);
        }

        private void Visit(Component part, Component root)
        {
            if (!_seen.Add(part))
                return;
            Order.Add(part);
            RootOf[part] = root;
            foreach (var reference in RefsOf(part))
            {
                if (reference is ISyncDelegate || reference.Target is not Component { IsDestroyed: false } target
                    || ReferenceEquals(target, part) || !IsAsset(target) || IsOwn(target))
                    continue;
                if (target is IAssetSlotDependencies carrier && HasSlots(carrier))
                {
                    if (_seen.Add(target) && target.Slot is { } at && ItemSeals.IsWithin(at, _from))
                        Kept++;
                    continue;
                }
                Visit(target, root);
            }
        }

        private static bool HasSlots(IAssetSlotDependencies carrier)
        {
            foreach (var slot in carrier.SlotDependencies)
            {
                if (slot != null)
                    return true;
            }
            return false;
        }
    }

    private static bool IsAsset(Component component) => component is IAssetProvider || component.PreserveWithAssets;

    private static void CopyParts(Gather gather, Slot to, List<Slot> created, Dictionary<Component, Component> copies, TextureTransferOutcome outcome)
    {
        Slot? group = null;
        var homes = new Dictionary<Component, Slot>();
        foreach (var part in gather.Order)
        {
            var root = gather.RootOf[part];
            Slot place;
            if (ReferenceEquals(root, part))
            {
                group ??= Group(to, created);
                place = group.AddSlot(part.Slot?.Name.Value is { Length: > 0 } name ? name : part.GetType().Name);
                created.Add(place);
                homes[part] = place;
            }
            else if (!homes.TryGetValue(root, out place!))
            {
                continue;
            }
            Component? copy;
            try
            {
                copy = ComponentTransfer.Copy(part, place);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or InvalidOperationException)
            {
                LumoraLogger.Warn($"TransferTextures: {part.GetType().Name} not copied: {ex.Message}");
                copy = null;
            }
            if (copy == null)
            {
                outcome.Refused++;
                continue;
            }
            copies[part] = copy;
            switch (copy)
            {
                case MaterialPropertyBlockProvider:
                    break;
                case IAssetProvider<MaterialAsset>:
                    outcome.Materials++;
                    break;
                case IAssetProvider<TextureAsset> or IAssetProvider<CubemapAsset>:
                    outcome.Textures++;
                    break;
                default:
                    outcome.Others++;
                    break;
            }
        }
    }

    // the new avatar's own Assets holder, the one a load fills, and a slot in it for what came across
    private static Slot Group(Slot to, List<Slot> created)
    {
        var holder = to.FindChild(ObjectAssetHolders.AssetsName) is { IsDestroyed: false, IsLocalElement: false } own ? own : null;
        if (holder == null)
        {
            holder = to.AddSlot(ObjectAssetHolders.AssetsName);
            created.Add(holder);
        }
        var group = holder.FindChild(GroupName) is { IsDestroyed: false, IsLocalElement: false } kept ? kept : null;
        if (group == null)
        {
            group = holder.AddSlot(GroupName);
            created.Add(group);
        }
        return group;
    }

    // the copies point at each other. what still points into the old avatar goes to the same place on the new one
    // when the new one has it, else it is a link left behind and counted
    private static void Remap(Dictionary<Component, Component> copies, Slot from, Slot to, TextureTransferOutcome outcome)
    {
        foreach (var (_, copy) in copies)
        {
            foreach (var reference in RefsOf(copy))
            {
                if (reference is ISyncDelegate || reference.Value.IsNull || reference is SyncElement { IsBlockedByDrive: true })
                    continue;
                var target = reference.Target;
                if (target == null || target.IsDestroyed)
                    continue;
                if (target is Component part && copies.TryGetValue(part, out var mapped))
                {
                    if (!reference.TrySet(mapped))
                        outcome.Links++;
                    continue;
                }
                // a shader graph left where it is was counted as kept already
                if (target is IAssetSlotDependencies)
                    continue;
                if (ReferenceEquals(OwnerOf(target), copy) || SlotOf(target) is not { } at || !ItemSeals.IsWithin(at, from))
                    continue;
                if (Mirror(target, from, to) is { } mirror && reference.TrySet(mirror))
                    continue;
                outcome.Links++;
            }
        }
    }

    // MATERIAL SLOTS

    private static WizardWrite WriteSlot(TransferSlot slot, IAssetProvider<MaterialAsset> material)
    {
        var field = slot.Field;
        try
        {
            // an empty list draws nothing, its first entry is the slot
            if (field == null && slot.Owner.Renderer is MeshRenderer drawn)
                field = drawn.Materials.Count > 0 ? drawn.Materials.GetElement(0) : drawn.Materials.Add();
            return Put(field, material);
        }
        catch (UnauthorizedAccessException ex)
        {
            LumoraLogger.Warn($"TransferTextures: refused: {ex.Message}");
            return WizardWrite.Refused;
        }
    }

    private static WizardWrite Put(ISyncRef? field, IWorldElement target)
    {
        if (field is not SyncElement element || field is not IField value || element.IsDestroyed)
            return WizardWrite.Refused;
        if (field.Value == target.ReferenceID)
            return WizardWrite.Already;
        if (element.IsHeldAgainstEdits)
            return WizardWrite.Driven;
        if (element.IsConfigLocked)
            return WizardWrite.Refused;
        FieldEdits.Put(value, target.ReferenceID);
        if (field.Value == target.ReferenceID)
            return WizardWrite.Changed;
        return element.IsDriven ? WizardWrite.Driven : WizardWrite.Refused;
    }

    private static void WriteBlocks(MeshRenderer fresh, MeshRenderer old, Dictionary<Component, Component> copies, Gather gather,
        TextureTransferOutcome outcome)
    {
        var list = fresh.MaterialPropertyBlocks;
        try
        {
            for (int i = 0; i < old.MaterialPropertyBlocks.Count; i++)
            {
                if (old.MaterialPropertyBlocks[i] is not Component source)
                    continue;
                var wanted = copies.TryGetValue(source, out var copy) ? copy : gather.IsOwn(source) ? source : null;
                if (wanted == null)
                {
                    outcome.Refused++;
                    continue;
                }
                var entry = i < list.Count ? list.GetElement(i) : list.Add();
                if (Put(entry, wanted) is WizardWrite.Changed or WizardWrite.Already)
                    outcome.Blocks++;
                else
                    outcome.Refused++;
            }
        }
        catch (UnauthorizedAccessException ex)
        {
            LumoraLogger.Warn($"TransferTextures: property blocks refused: {ex.Message}");
            outcome.Refused++;
        }
    }

    // WALKING REFERENCES

    // every reference a worker holds, in lists and composite entries too
    public static IEnumerable<ISyncRef> RefsOf(Worker worker)
    {
        for (int i = 0; i < worker.SyncMemberCount; i++)
        {
            if (worker.GetSyncMember(i) is not { } member)
                continue;
            foreach (var reference in RefsIn(member))
                yield return reference;
        }
    }

    private static IEnumerable<ISyncRef> RefsIn(ISyncMember member)
    {
        if (member is ISyncRef reference)
        {
            yield return reference;
            yield break;
        }
        foreach (var (_, inner) in Worker.InnerMembers(member))
        {
            foreach (var found in RefsIn(inner))
                yield return found;
        }
    }

    private static Component? OwnerOf(IWorldElement? element)
    {
        for (int depth = 0; element != null && depth < 64; depth++)
        {
            if (element is Component component)
                return component;
            if (element is Slot)
                return null;
            element = (element as SyncElement)?.Parent;
        }
        return null;
    }

    private static Slot? SlotOf(IWorldElement? element)
    {
        for (int depth = 0; element != null && depth < 64; depth++)
        {
            if (element is Slot slot)
                return slot;
            if (element is Component component)
                return component.Slot;
            element = (element as SyncElement)?.Parent;
        }
        return null;
    }

    // the same slot by names and sibling order down from the avatar, then the same component or member on it
    public static IWorldElement? Mirror(IWorldElement target, Slot from, Slot to)
    {
        if (SlotOf(target) is not { } at || MirrorSlot(at, from, to) is not { } mirror)
            return null;
        switch (target)
        {
            case Slot:
                return mirror;
            case Component component:
                return SameOn(component, mirror);
            case ISyncMember member when member is SyncElement { Parent: Component owner }
                                        && SameOn(owner, mirror) is Worker twin:
            {
                int index = owner.IndexOfMember(member);
                return index >= 0 && index < twin.SyncMemberCount ? twin.GetSyncMember(index) as IWorldElement : null;
            }
        }
        return null;
    }

    private static Slot? MirrorSlot(Slot slot, Slot from, Slot to)
    {
        var chain = new List<(string Name, int Nth)>();
        for (var at = slot; !ReferenceEquals(at, from); at = at.Parent)
        {
            if (at?.Parent == null)
                return null;
            string name = at.Name.Value ?? string.Empty;
            int nth = 0;
            foreach (var sibling in at.Parent.Children)
            {
                if (ReferenceEquals(sibling, at))
                    break;
                if (sibling.Name.Value == name)
                    nth++;
            }
            chain.Add((name, nth));
        }
        var walk = to;
        for (int i = chain.Count - 1; i >= 0; i--)
        {
            var (name, nth) = chain[i];
            Slot? found = null;
            int seen = 0;
            foreach (var child in walk.Children)
            {
                if (child.Name.Value != name)
                    continue;
                if (seen++ == nth)
                {
                    found = child;
                    break;
                }
            }
            if (found == null)
                return null;
            walk = found;
        }
        return walk;
    }

    private static Component? SameOn(Component component, Slot mirror)
    {
        var type = component.GetType();
        int nth = 0;
        foreach (var other in component.Slot.Components)
        {
            if (ReferenceEquals(other, component))
                break;
            if (other.GetType() == type)
                nth++;
        }
        foreach (var other in mirror.Components)
        {
            if (other.GetType() == type && !other.IsDestroyed && nth-- == 0)
                return other;
        }
        return null;
    }
}
