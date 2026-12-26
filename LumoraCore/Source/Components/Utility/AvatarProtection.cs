// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Helio.UI;
using Lumora.Core.Security;
using Lumora.Nexus.Cloud.Cdn;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components;

// binds the host, unlike ItemProtection. unsigned = inert, blocks nothing, never counted broken
// any field change fails the signature, blocks the owner too and authority removes the object. Enabled is ignored
// old saves name it ItemSeal, WorkerManager maps it -xlinka
[ComponentCategory("Utility")]
[SingleInstancePerSlot]
public sealed class AvatarProtection : Component, ICustomInspectorUI, IInspectorActionContextHandler
{
    [HideInInspector] public readonly Sync<string> OwnerId = new();
    [HideInInspector] public readonly Sync<string> KeyId = new();
    [HideInInspector] public readonly Sync<string> ItemId = new();
    [HideInInspector] public readonly Sync<int> Rules = new();
    [HideInInspector] public readonly Sync<long> IssuedAt = new();
    [HideInInspector] public readonly Sync<string> Signature = new();

    // retry delays in seconds while the owner's keys can't be fetched
    private static readonly float[] RetryAfter = { 5f, 15f, 60f, 300f };

    public SealState State { get; private set; } = SealState.Checking;

    // world thread, on every State change
    public event Action<AvatarProtection>? StateChanged;

    private Fields _checked;
    private int _generation;
    private int _retries;
    private Text? _stateText;

    private readonly record struct Fields(string OwnerId, string KeyId, string ItemId, int Rules, long IssuedAt, string Signature);

    public string Owner => OwnerId.Value ?? string.Empty;

    public SealRule Covers => (SealRule)(Rules.Value & (int)SealRule.All);

    // a market seal, its item id is a listing's
    public bool IsLicensed => (Rules.Value & (int)SealRule.Licensed) != 0;

    public bool AddsParts => IsLicensed && (Rules.Value & (int)SealRule.AddParts) != 0;

    public string? Listing => IsLicensed ? MarketLicences.ListingOf(ItemId.Value) : null;

    public bool IsOwnedBy(string? account) => !string.IsNullOrEmpty(account) && string.Equals(account, OwnerId.Value, StringComparison.Ordinal);

    public bool IsVerifiedOwner(User? user) => State == SealState.Verified && IsOwnedBy(ItemSeals.AccountOf(user));

    // has a signature to check, unsigned seals are inert
    public bool IsSigned => !string.IsNullOrEmpty(Signature.Value);

    public override void OnAwake()
    {
        base.OnAwake();
        OwnerId.MarkNonDrivable();
        KeyId.MarkNonDrivable();
        ItemId.MarkNonDrivable();
        Rules.MarkNonDrivable();
        IssuedAt.MarkNonDrivable();
        Signature.MarkNonDrivable();
        ItemSeals.Register(this);
    }

    // only on the attaching machine, never on a copy, paste or load
    public override void OnAttach()
    {
        base.OnAttach();
        ItemSeals.RequestFor(this);
    }

    public override void OnStart()
    {
        base.OnStart();
        Recheck(force: false);
        if (World?.IsAuthority == true)
            SealKeeper.For(World);
    }

    public override void OnChanges()
    {
        base.OnChanges();
        Recheck(force: false);
    }

    // runs inside the removal, a peers removal is still decoding here and thats the only moment that shows whose it was
    public override void OnPrepareDestroy()
    {
        ItemSeals.Unregister(this);
        ItemSeals.NoteGone(this);
        base.OnPrepareDestroy();
    }

    public override void OnDestroy()
    {
        ItemSeals.Unregister(this);
        base.OnDestroy();
    }

    internal void Write(SealGrant grant)
    {
        OwnerId.Value = grant.OwnerId;
        KeyId.Value = grant.KeyId;
        ItemId.Value = grant.ItemId;
        Rules.Value = grant.Rules;
        IssuedAt.Value = grant.IssuedAt;
        Signature.Value = grant.Signature;
    }

    internal void CopyFrom(AvatarProtection other)
    {
        OwnerId.Value = other.OwnerId.Value;
        KeyId.Value = other.KeyId.Value;
        ItemId.Value = other.ItemId.Value;
        Rules.Value = other.Rules.Value;
        IssuedAt.Value = other.IssuedAt.Value;
        Signature.Value = other.Signature.Value;
    }

    // CHECKING

    private Fields Read() => new(OwnerId.Value ?? string.Empty, KeyId.Value ?? string.Empty, ItemId.Value ?? string.Empty,
        Rules.Value, IssuedAt.Value, Signature.Value ?? string.Empty);

    private void Recheck(bool force)
    {
        if (IsDestroyed || World == null || World.IsDisposed)
            return;
        var fields = Read();
        if (!force && fields.Equals(_checked) && _generation > 0)
            return;
        if (!fields.Equals(_checked))
            _retries = 0;
        _checked = fields;
        int generation = ++_generation;
        if (string.IsNullOrEmpty(fields.Signature))
        {
            SetState(SealState.Unsigned);
            return;
        }
        SetState(SealState.Checking);

        var directory = SealCloud.Directory;
        if (directory == null)
        {
            ScheduleRetry(generation);
            return;
        }
        var world = World;
        var seen = directory.Now;
        _ = Task.Run(async () =>
        {
            ProtectionDirectory.Verdict verdict;
            try
            {
                verdict = await directory.CheckAsync(fields.OwnerId, fields.KeyId, fields.ItemId, fields.Rules, fields.IssuedAt,
                    fields.Signature, seen).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                LumoraLogger.Warn($"Avatar Protection: checking one failed: {ex.Message}");
                verdict = ProtectionDirectory.Verdict.Unreachable;
            }
            world.RunSynchronously(() => Settle(generation, verdict));
        });
    }

    private void Settle(int generation, ProtectionDirectory.Verdict verdict)
    {
        if (IsDestroyed || generation != _generation)
            return;
        switch (verdict)
        {
            case ProtectionDirectory.Verdict.Verified:
                _retries = 0;
                SetState(SealState.Verified);
                SealCloud.Directory?.NameOf(Owner);
                break;
            case ProtectionDirectory.Verdict.Broken:
                _retries = 0;
                LumoraLogger.Warn($"Avatar Protection: the one on '{Slot?.Name.Value}' does not check out against {Owner}'s keys");
                SetState(SealState.Broken);
                break;
            default:
                ScheduleRetry(generation);
                break;
        }
    }

    internal void RetryIfWaiting()
    {
        if (!IsDestroyed && State == SealState.Checking && IsSigned)
            Recheck(force: true);
    }

    private void ScheduleRetry(int generation)
    {
        var world = World;
        if (world == null || world.IsDisposed)
            return;
        float wait = RetryAfter[System.Math.Min(_retries, RetryAfter.Length - 1)];
        _retries++;
        world.RunInSeconds(wait, () =>
        {
            if (!IsDestroyed && generation == _generation && State == SealState.Checking)
                Recheck(force: true);
        });
    }

    private void SetState(SealState state)
    {
        if (State == state)
            return;
        State = state;
        if (_stateText is { IsDestroyed: false } text)
            text.Content.Value = StateLabel(state);
        try
        {
            StateChanged?.Invoke(this);
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"Avatar Protection: a state listener failed: {ex.Message}");
        }
        ItemSeals.NoteState(this);
    }

    private static string StateLabel(SealState state) => state switch
    {
        SealState.Verified => ProtectionLocale.StateVerified.Resolve(),
        SealState.Broken => ProtectionLocale.StateBroken.Resolve(),
        SealState.Unsigned => ProtectionLocale.StateUnsigned.Resolve(),
        _ => ProtectionLocale.StateChecking.Resolve(),
    };

    // INSPECTOR

    public void BuildInspectorBody(UIBuilder ui)
    {
        InspectorStats.AddRow(ui, ProtectionLocale.InspectorOwner.Resolve(), ItemSeals.NameOf(World, Owner));
        _stateText = InspectorStats.AddRow(ui, ProtectionLocale.InspectorState.Resolve(), StateLabel(State));
        InspectorStats.AddRow(ui, ProtectionLocale.InspectorBlocks.Resolve(), BlocksLabel(Covers));
        InspectorStats.AddRow(ui, string.Empty, ProtectionLocale.InspectorForOthers.Resolve());
        InspectorUI.FixedRow(ui.Root, "RemoveProtection", InspectorUI.RowHeight, out var row, ui.Root);
        InspectorUI.RelayButton(row, this, "remove", ProtectionLocale.MenuRemove.Resolve(), 0f);
    }

    private static string BlocksLabel(SealRule rules)
    {
        var parts = new List<string>(4);
        if ((rules & SealRule.Equip) != 0)
            parts.Add(ProtectionLocale.RuleEquip.Resolve());
        if ((rules & SealRule.SaveCopy) != 0)
            parts.Add(ProtectionLocale.RuleSaveCopy.Resolve());
        if ((rules & SealRule.Export) != 0)
            parts.Add(ProtectionLocale.RuleExport.Resolve());
        if ((rules & SealRule.Inspect) != 0)
            parts.Add(ProtectionLocale.RuleInspect.Resolve());
        return string.Join(", ", parts);
    }

    public void HandleInspectorAction(string argument, UIInteractionContext context)
    {
        if (argument == "remove")
            ItemSeals.RemoveProtection(this);
    }
}
