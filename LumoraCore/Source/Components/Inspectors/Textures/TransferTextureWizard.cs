// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Assets;
using Lumora.Core.Components.UI;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Networking.Session;
using Lumora.Core.Security;

namespace Lumora.Core.Components;

// the authority builds the list but application rechecks the presser and records one undo step - xlinka
[ComponentCategory("Utility/Inspectors")]
public sealed class TransferTextureWizard : Component, IInspectorActionHandler
{
    public const float PanelWidth = 1240f;
    public const float PanelHeight = 1420f;
    public const int Thumbs = 4;

    private const float CardHeight = 176f;
    private const float RowHeight = 76f;
    private const float PickRowHeight = 72f;
    private const float ThumbSize = 64f;
    private const float FootHeight = 132f;
    private const float Spacing = 6f;

    public readonly SyncRef<Slot> From;
    public readonly SyncRef<Slot> To;
    public readonly Sync<string> Picks;
    public readonly Sync<string> Picking;
    public readonly Sync<string> Result;

    private readonly Sync<int> _revision;
    private readonly SyncRef<Slot> _top;
    private readonly SyncRef<Slot> _list;
    private readonly SyncRef<Slot> _foot;

    private bool _dirty = true;
    private bool _footDirty = true;
    private bool _recheckArmed;

    private static readonly color FromStripe = DashTheme.IconTeal;
    private static readonly color ToStripe = DashTheme.Accent;
    private static readonly color MissRow = new(DashTheme.Warning.r, DashTheme.Warning.g, DashTheme.Warning.b, 0.10f);
    private static readonly color SkipRow = new(DashTheme.Field.r, DashTheme.Field.g, DashTheme.Field.b, 0.55f);
    private static readonly color PickedRow = new(DashTheme.Accent.r, DashTheme.Accent.g, DashTheme.Accent.b, 0.12f);
    private static readonly color ThumbBack = new(0.06f, 0.06f, 0.09f, 1f);

    public TransferTextureWizard()
    {
        From = new SyncRef<Slot>(this);
        To = new SyncRef<Slot>(this);
        Picks = new Sync<string>(this, string.Empty);
        Picking = new Sync<string>(this, string.Empty);
        Result = new Sync<string>(this, string.Empty);
        _revision = new Sync<int>(this, 0);
        _top = new SyncRef<Slot>(this);
        _list = new SyncRef<Slot>(this);
        _foot = new SyncRef<Slot>(this);
        From.MarkUiState();
        To.MarkUiState();
        Picks.MarkUiState();
        Picking.MarkUiState();
        Result.MarkUiState();
        _revision.MarkUiState();
    }

    // same rule as the inspector, a world locked against edits has nothing here to change
    public static TransferTextureWizard? Spawn(World world, Slot? from = null, Slot? to = null)
    {
        if (world?.RootSlot == null || !world.AllowsWorldEditing)
            return null;
        var panelSlot = world.AddSpawnSlot(world.RootSlot, "Transfer Textures");
        panelSlot.Persistent.Value = false;
        panelSlot.Tag.Value = "Developer";
        InspectorSpawnPose.PlaceInFront(panelSlot, world, InspectorUI.PanelScale);
        var wizard = panelSlot.AttachComponent<TransferTextureWizard>();
        if (from != null && !from.IsDestroyed && !from.IsRootSlot)
            wizard.From.Target = from;
        if (to != null && !to.IsDestroyed && !to.IsRootSlot)
            wizard.To.Target = to;
        return wizard;
    }

    public override void OnAttach()
    {
        base.OnAttach();
        var theme = Slot.GetOrAttachComponent<UITheme>();
        var shell = Slot.GetOrAttachComponent<PanelShell>();
        shell.SetTitle(TransferTextureLocale.Title);
        shell.Size.Value = new float2(PanelWidth, PanelHeight);
        theme.ApplyTo(shell);
        shell.RebuildContent(BuildLayout);
    }

    public override void OnStart()
    {
        base.OnStart();
        SessionEditConsent.Changed += OnEditConsentChanged;
        UndoManager.Replayed += OnUndoReplayed;
        _dirty = _footDirty = true;
        MarkChangeDirty();
    }

    public override void OnDestroy()
    {
        SessionEditConsent.Changed -= OnEditConsentChanged;
        UndoManager.Replayed -= OnUndoReplayed;
        base.OnDestroy();
    }

    private void OnEditConsentChanged(World world, User who)
    {
        if (IsDestroyed || !ReferenceEquals(world, World) || World?.IsAuthority != true)
            return;
        _dirty = true;
        MarkChangeDirty();
    }

    // undo runs on the machine of whoever pressed it, from there the revision tells the authority to look again
    private void OnUndoReplayed(UndoManager manager, IUndoBatch batch)
    {
        if (IsDestroyed || !ReferenceEquals(manager.World, World))
            return;
        if (WizardReach.Touches(batch, To.Target) || WizardReach.Touches(batch, From.Target))
            Dirty();
    }

    // opener, for what the panel shows. the authority builds every row so its own user can't be the test
    private User? Viewer => ItemSeals.BringerOf(Slot) ?? World?.LocalUser;

    private void Dirty() => _revision.Value++;

    // a dropped card on one side, from the dropper's machine. a person or the world itself is no avatar
    public bool Take(Slot slot, bool isTo)
    {
        if (IsDestroyed || slot == null || slot.IsDestroyed || slot.IsRootSlot || slot.GetComponent<UserRoot>() != null
            || ReferenceEquals(slot, Slot) || slot.IsDescendantOf(Slot) || WizardReach.Hidden(slot))
        {
            Result.Value = TransferTextureLocale.DropRefused.Resolve();
            return false;
        }
        if (isTo)
            To.Target = slot;
        else
            From.Target = slot;
        Picks.Value = string.Empty;
        Picking.Value = string.Empty;
        Result.Value = string.Empty;
        return true;
    }

    private void BuildLayout(UIBuilder ui)
    {
        var page = ui.Current;
        InspectorUI.ApplyTheme(ui, Slot);
        var column = page.AttachComponent<VerticalLayout>();
        column.Spacing.Value = Spacing;
        column.PaddingLeft.Value = 8f;
        column.PaddingRight.Value = 8f;
        column.PaddingTop.Value = 8f;
        column.PaddingBottom.Value = 8f;
        column.StretchWidth.Value = true;
        column.StretchHeight.Value = false;

        var top = page.AddSlot("Top");
        top.AttachComponent<RectTransform>();
        var topElement = top.AttachComponent<LayoutElement>();
        topElement.MinHeight.Value = CardHeight;
        topElement.PreferredHeight.Value = CardHeight;
        var topLayout = top.AttachComponent<VerticalLayout>();
        topLayout.Spacing.Value = Spacing;
        topLayout.StretchWidth.Value = true;
        topLayout.StretchHeight.Value = false;
        _top.Target = top;

        var host = page.AddSlot("List");
        host.AttachComponent<RectTransform>();
        var hostElement = host.AttachComponent<LayoutElement>();
        hostElement.FlexibleHeight.Value = 1f;
        hostElement.MinHeight.Value = 300f;
        var scrollUi = new UIBuilder(host);
        InspectorUI.ApplyTheme(scrollUi, Slot);
        var scroll = scrollUi.ScrollRect(out var content, null, InspectorUI.PaneColor);
        scroll.RowsActOnRelease.Value = true;
        InspectorUI.FillParent(scroll.Slot.GetComponent<RectTransform>()!);
        var contentLayout = content.Slot.AttachComponent<VerticalLayout>();
        contentLayout.Spacing.Value = 3f;
        contentLayout.PaddingLeft.Value = 4f;
        contentLayout.PaddingRight.Value = 4f;
        contentLayout.PaddingTop.Value = 4f;
        contentLayout.StretchWidth.Value = true;
        contentLayout.StretchHeight.Value = false;
        _list.Target = content.Slot;

        var foot = page.AddSlot("Foot");
        foot.AttachComponent<RectTransform>();
        var footElement = foot.AttachComponent<LayoutElement>();
        footElement.MinHeight.Value = FootHeight;
        footElement.PreferredHeight.Value = FootHeight;
        var footLayout = foot.AttachComponent<VerticalLayout>();
        footLayout.Spacing.Value = Spacing;
        footLayout.StretchWidth.Value = true;
        footLayout.StretchHeight.Value = false;
        _foot.Target = foot;
    }

    public override void OnChanges()
    {
        base.OnChanges();
        if (World?.IsAuthority != true)
            return;
        using var keep = World.DataModelPermissions?.EnterUiUpkeep(this);
        if (From.Target is { IsDestroyed: true })
            From.Target = null!;
        if (To.Target is { IsDestroyed: true })
            To.Target = null!;
        bool sides = From.GetWasChangedAndClear() | To.GetWasChangedAndClear();
        bool other = Picks.GetWasChangedAndClear() | Picking.GetWasChangedAndClear() | _revision.GetWasChangedAndClear();
        if (sides || other)
            _dirty = true;
        if (Result.GetWasChangedAndClear())
            _footDirty = true;
        if (!_dirty && !_footDirty)
            return;
        var plan = TextureTransferPlan.Build(From.Target, To.Target, Picks.Value);
        if (_dirty)
        {
            _dirty = false;
            _footDirty = true;
            Rebuild(plan);
        }
        if (_footDirty)
        {
            _footDirty = false;
            RebuildFoot(plan);
        }
    }

    // THE TOP: both cards, then what stops it or what it adds up to

    private void Rebuild(TextureTransferPlan plan)
    {
        var top = _top.Target;
        var list = _list.Target;
        if (top == null || top.IsDestroyed || list == null || list.IsDestroyed || World == null)
            return;
        top.DestroyChildren();
        list.DestroyChildren();
        var viewer = Viewer;
        var refusal = TextureTransferCopy.Refusal(plan, viewer, out var ask);
        string? account = ItemSeals.AccountOf(viewer);
        // nothing of a protected avatar shows, the same as an inspector looking at it
        bool hidden = plan.FromRoot != null && plan.ToRoot != null && !plan.Same && !plan.Nested
                      && TextureTransferCopy.ProtectionAgainst(plan.FromRoot, plan.ToRoot, account) != null;
        hidden |= plan.FromRoot != null && ItemSeals.JudgeInside(plan.FromRoot, account, SealRule.Inspect, out _, out _) == SealVerdict.Refused;

        float height = CardsRow(top, plan, hidden);
        int notes = 1;
        if (plan.FromRoot == null || plan.ToRoot == null)
        {
            height += NoteRow(top, TransferTextureLocale.Intro, InspectorUI.MutedColor);
            notes++;
        }
        if (!refusal.IsEmpty)
        {
            height += NoteRow(top, refusal, DashTheme.Warning, "Refusal");
            notes++;
        }
        if (ask != null)
        {
            height += AskRow(top, ask, viewer, plan.ToRoot);
            notes++;
        }
        if (plan.Ready && !hidden)
        {
            height += SummaryRow(top, plan);
            notes++;
        }
        height += (notes - 1) * Spacing;
        if (top.GetComponent<LayoutElement>() is { } element)
        {
            element.MinHeight.Value = height;
            element.PreferredHeight.Value = height;
        }

        if (!plan.Ready || hidden)
            return;
        if (!string.IsNullOrEmpty(Picking.Value) && plan.RowOf(Picking.Value) is { } picking)
            PickerList(list, plan, picking);
        else
            MainList(list, plan);
    }

    private float CardsRow(Slot top, TextureTransferPlan plan, bool hidden)
    {
        InspectorUI.FixedRow(top, "Cards", CardHeight, out var ui, Slot);
        if (ui.Root.GetComponent<HorizontalLayout>() is { } layout)
            layout.Spacing.Value = 10f;
        Card(ui, plan.FromRoot, plan.From, false, hidden);

        var middle = Column(ui, "Between", 104f, out var mid);
        if (middle.GetComponent<VerticalLayout>() is { } stack)
            stack.Spacing.Value = 6f;
        Spacer(mid);
        Line(mid, LocaleText.Plain("→"), 46f, InspectorUI.AccentColor, 62f, TextHorizontalAlignment.Center);
        ButtonLine(mid, "swap", TransferTextureLocale.Swap, null, 34f);
        Spacer(mid);

        Card(ui, plan.ToRoot, plan.To, true, false);
        return CardHeight;
    }

    private void Card(UIBuilder ui, Slot? avatar, List<TransferRenderer> renderers, bool isTo, bool hidden)
    {
        ui.PushStyle();
        ui.FlexibleWidth(1f);
        var card = ui.Next(isTo ? "ToCard" : "FromCard");
        ui.PopStyle();
        var back = card.AttachComponent<Image>();
        back.Tint.Value = avatar != null ? DashTheme.GlassCard : DashTheme.Field;
        back.CornerRadius.Value = DashTheme.RadiusCard;
        var drop = card.AttachComponent<TransferTextureDrop>();
        drop.Wizard.Target = this;
        drop.IsTo.Value = isTo;
        var row = card.AttachComponent<HorizontalLayout>();
        row.Spacing.Value = 12f;
        row.PaddingLeft.Value = 0f;
        row.PaddingRight.Value = 12f;
        row.PaddingTop.Value = 12f;
        row.PaddingBottom.Value = 12f;
        row.StretchHeight.Value = true;
        row.StretchWidth.Value = false;
        var inner = new UIBuilder(card);
        InspectorUI.ApplyTheme(inner, Slot);

        inner.PushStyle();
        inner.MinWidth(6f);
        inner.PreferredWidth(6f);
        inner.FlexibleWidth(0f);
        var stripe = inner.Image(null, isTo ? ToStripe : FromStripe);
        stripe.CornerRadius.Value = 3f;
        inner.PopStyle();

        var cover = avatar != null && !hidden ? CoverOf(renderers) : null;
        ThumbCell(inner, cover, CardHeight - 24f);

        Column(inner, "Words", 0f, out var words);
        Line(words, isTo ? TransferTextureLocale.RoleTo : TransferTextureLocale.RoleFrom, 14f, isTo ? ToStripe : FromStripe, 24f);
        Line(words, avatar != null ? LocaleText.Plain(TextureTransferCopy.NameOf(avatar)) : TransferTextureLocale.Nothing, 26f,
            avatar != null ? InspectorUI.TextColor : InspectorUI.MutedColor, 40f);
        if (avatar != null && !hidden)
            Line(words, TransferTextureLocale.CardStats(renderers.Count, SlotCount(renderers), TextureCount(renderers)), 15f,
                InspectorUI.MutedColor, 26f);
        Line(words, isTo ? TransferTextureLocale.DropTo : TransferTextureLocale.DropFrom, 14f, DashTheme.TextMuted, 24f);
        if (avatar != null)
        {
            Spacer(words);
            ButtonLine(words, isTo ? "clear:to" : "clear:from", TransferTextureLocale.Clear, "close", 32f, 120f);
        }
    }

    private float SummaryRow(Slot top, TextureTransferPlan plan)
    {
        InspectorUI.FixedRow(top, "Summary", InspectorUI.RowHeight, out var ui, Slot);
        var summary = TransferTextureLocale.Summary(plan.Matched, plan.Rows.Count, plan.Unmatched, plan.LeftOver().Count);
        Cell(ui, summary, 0f, InspectorUI.TextColor, InspectorUI.FontSize - 1f);
        if (TextureTransferPlan.ReadPicks(Picks.Value).Count > 0)
            InspectorLook.Button(ui, this, "forget", TransferTextureLocale.ClearPicks, 220f, "undo", size: WindowLook.ButtonSize);
        InspectorLook.Button(ui, this, "rescan", TransferTextureLocale.LookAgain, 160f, "refresh", size: WindowLook.ButtonSize);
        return InspectorUI.RowHeight;
    }

    // their yes, asked for and waited on like the inspector's. the press asks for the presser whoever it shows for
    private float AskRow(Slot top, User person, User? viewer, Slot? avatar)
    {
        string name = SessionPermissionsPanel.DisplayName(person);
        var state = SessionEditConsent.StateOf(viewer, person);
        long left = SessionEditConsent.SecondsLeft(viewer, person);
        if (left > 0 && !_recheckArmed && World != null)
        {
            // a no or a wait runs out with nothing on either record moving, so look again then
            _recheckArmed = true;
            World.RunInSeconds(left + 1, () =>
            {
                _recheckArmed = false;
                if (IsDestroyed)
                    return;
                _dirty = true;
                MarkChangeDirty();
            });
        }
        if (state == EditAskState.None)
        {
            InspectorUI.FixedRow(top, "Ask", InspectorUI.RowHeight, out var ui, Slot);
            WindowLook.Inked(InspectorLook.Button(ui, this, "ask:" + person.ReferenceID.RawValue.ToString(CultureInfo.InvariantCulture),
                TransferTextureLocale.AskToChange(name, TextureTransferCopy.NameOf(avatar)), 0f, "shield", size: WindowLook.ButtonSize), DashTheme.Warning);
            return InspectorUI.RowHeight;
        }
        var line = state switch
        {
            EditAskState.Pending => EditConsentLocale.InspectorPending(name),
            EditAskState.Denied => EditConsentLocale.InspectorDenied(name, EditConsentLocale.Clock(left)),
            EditAskState.Waiting => EditConsentLocale.InspectorWaiting(name, EditConsentLocale.Clock(left)),
            EditAskState.Viewing => EditConsentLocale.LookTitle(name),
            _ => EditConsentLocale.InspectorGranted(name),
        };
        return NoteRow(top, line, state == EditAskState.Denied ? DashTheme.Warning : InspectorUI.MutedColor, "Consent");
    }

    // THE LIST: a row per slot on the new avatar, then what nothing takes from on the old one

    private void MainList(Slot list, TextureTransferPlan plan)
    {
        WindowLook.Section(list, TransferTextureLocale.SlotsSection(plan.Rows.Count), Slot);
        if (plan.Rows.Count == 0)
        {
            NoteRow(list, TransferTextureLocale.NoSlots, InspectorUI.MutedColor);
        }
        else
        {
            HeaderRow(list);
            foreach (var row in plan.Rows)
                SlotRow(list, row);
        }
        var left = plan.LeftOver();
        if (left.Count == 0)
            return;
        WindowLook.Section(list, TransferTextureLocale.LeftSection(left.Count), Slot);
        foreach (var old in left)
            LeftRow(list, old);
    }

    private void HeaderRow(Slot list)
    {
        InspectorUI.FixedRow(list, "Columns", 26f, out var ui, Slot);
        Cell(ui, TransferTextureLocale.ColumnNew, 296f, InspectorLook.Dim, InspectorUI.FontSize - 3f);
        Cell(ui, TransferTextureLocale.ColumnTakes, 0f, InspectorLook.Dim, InspectorUI.FontSize - 3f);
    }

    private void SlotRow(Slot list, TransferRow row)
    {
        var line = InspectorUI.FixedRow(list, "Row", RowHeight, out var ui, Slot);
        Pad(line, 6f);
        var tint = row.Skipped ? SkipRow : row.From == null ? MissRow : row.Picked ? PickedRow : DashTheme.GlassCard;
        var back = line.AttachComponent<Image>();
        back.Tint.Value = tint;
        back.CornerRadius.Value = DashTheme.RadiusControl;

        Column(ui, "New", 290f, out var fresh);
        Line(fresh, SlotLabel(row.To), 17f, InspectorUI.TextColor, 24f);
        Line(fresh, LocaleText.Plain(PathLabel(row.To.Owner)), 13f, DashTheme.TextMuted, 20f);
        Line(fresh, row.To.Material != null ? TransferTextureLocale.Now(MaterialLabel(row.To.Material)) : TransferTextureLocale.NowNothing,
            13f, InspectorUI.MutedColor, 20f);

        Cell(ui, LocaleText.Plain("→"), 26f, row.From != null ? InspectorUI.AccentColor : DashTheme.TextMuted, 24f, TextHorizontalAlignment.Center);

        if (row.From == null)
        {
            Cell(ui, row.Skipped ? TransferTextureLocale.Skipped : TransferTextureLocale.NoMatch, 0f,
                row.Skipped ? InspectorUI.MutedColor : DashTheme.Warning, InspectorUI.FontSize - 1f);
        }
        else
        {
            Look(ui, row.From.Material);
            Column(ui, "Old", 0f, out var old);
            if (row.From.Material == null)
            {
                Line(old, TransferTextureLocale.EmptySource, 15f, DashTheme.Warning, 24f);
            }
            else
            {
                Line(old, LocaleText.Plain(MaterialLabel(row.From.Material)), 17f, InspectorUI.TextColor, 24f);
                Line(old, LocaleText.Plain(TextureTransferPlan.KindName(row.From.Material)), 13f, InspectorUI.AccentColor, 20f);
            }
            Line(old, TransferTextureLocale.Joined(TransferTextureLocale.FromWhere(SlotLabel(row.From)), HowLabel(row)), 13f,
                InspectorUI.MutedColor, 20f);
        }

        WindowLook.Snug(InspectorLook.Button(ui, this, "pick:" + row.To.Key, TransferTextureLocale.Change, 92f, null, size: WindowLook.ButtonSize));
        // wide enough for the German on one line
        WindowLook.Inked(WindowLook.Snug(InspectorLook.Button(ui, this, (row.Skipped ? "restore:" : "skip:") + row.To.Key,
            row.Skipped ? TransferTextureLocale.Restore : TransferTextureLocale.Skip, 112f, null, InspectorLook.Tone.Sunk, WindowLook.ButtonSize)),
            InspectorLook.Soft);
    }

    private void LeftRow(Slot list, TransferRenderer old)
    {
        var line = InspectorUI.FixedRow(list, "Left", PickRowHeight, out var ui, Slot);
        Pad(line, 4f);
        var back = line.AttachComponent<Image>();
        back.Tint.Value = MissRow;
        back.CornerRadius.Value = DashTheme.RadiusControl;
        var first = old.Slots.Count > 0 ? old.Slots[0].Material : null;
        Look(ui, first);
        Column(ui, "Old", 0f, out var words);
        Line(words, LocaleText.Plain(old.Name.Length > 0 ? old.Name : TransferTextureLocale.Unnamed.Resolve()), 17f, InspectorUI.TextColor, 24f);
        Line(words, LocaleText.Plain(PathLabel(old)), 13f, DashTheme.TextMuted, 20f);
        Line(words, TransferTextureLocale.LeftSlots(old.Slots.Count), 13f, DashTheme.Warning, 20f);
    }

    // PICKING: every old slot for one new slot, or automatic, or skip

    private void PickerList(Slot list, TextureTransferPlan plan, TransferRow row)
    {
        WindowLook.Section(list, TransferTextureLocale.PickTitle(SlotLabel(row.To)), Slot);
        InspectorUI.FixedRow(list, "Choices", InspectorUI.RowHeight, out var ui, Slot);
        InspectorLook.Centred(ui, this, "auto", TransferTextureLocale.Automatic, "refresh", InspectorLook.Tone.Plain, WindowLook.ButtonSize, bold: false);
        WindowLook.Inked(InspectorLook.Centred(ui, this, "skipthis", TransferTextureLocale.SkipThis, "close", InspectorLook.Tone.Plain,
            WindowLook.ButtonSize, bold: false), InspectorLook.Soft);
        InspectorLook.Centred(ui, this, "back", TransferTextureLocale.Back, "back", InspectorLook.Tone.Plain, WindowLook.ButtonSize, bold: false);
        if (plan.From.Count == 0)
        {
            NoteRow(list, TransferTextureLocale.PickNone, InspectorUI.MutedColor);
            return;
        }
        foreach (var old in plan.From)
        {
            NoteRow(list, LocaleText.Plain(PathLabel(old)), InspectorLook.Dim, "Renderer");
            foreach (var slot in old.Slots)
                PickRow(list, slot, ReferenceEquals(row.From, slot));
        }
    }

    private void PickRow(Slot list, TransferSlot slot, bool current)
    {
        var line = InspectorUI.FixedRow(list, "Pick", PickRowHeight, out var ui, Slot);
        Pad(line, 4f);
        var back = line.AttachComponent<Image>();
        back.Tint.Value = current ? PickedRow : DashTheme.GlassCard;
        back.CornerRadius.Value = DashTheme.RadiusControl;
        Look(ui, slot.Material);
        Column(ui, "Old", 0f, out var words);
        Line(words, slot.Material != null ? LocaleText.Plain(MaterialLabel(slot.Material)) : TransferTextureLocale.EmptySource, 17f,
            slot.Material != null ? InspectorUI.TextColor : DashTheme.Warning, 24f);
        if (slot.Material != null)
            Line(words, LocaleText.Plain(TextureTransferPlan.KindName(slot.Material)), 13f, InspectorUI.AccentColor, 20f);
        Line(words, SlotLabel(slot), 13f, InspectorUI.MutedColor, 20f);
        if (current)
        {
            Cell(ui, TransferTextureLocale.InUse, 130f, InspectorUI.AccentColor, InspectorUI.FontSize - 1f, TextHorizontalAlignment.Center);
            return;
        }
        InspectorLook.Button(ui, this, "use:" + slot.Key, TransferTextureLocale.UseThis, 130f, "check", size: WindowLook.ButtonSize);
    }

    // THE FOOT: the one button and how the last press went

    private void RebuildFoot(TextureTransferPlan plan)
    {
        var foot = _foot.Target;
        if (foot == null || foot.IsDestroyed)
            return;
        foot.DestroyChildren();
        int ready = 0;
        foreach (var row in plan.Rows)
        {
            if (row.From?.Material != null)
                ready++;
        }
        bool live = plan.Ready && ready > 0;
        InspectorUI.FixedRow(foot, "Transfer", 64f, out var ui, Slot);
        var transfer = InspectorLook.Centred(ui, this, "transfer", TransferTextureLocale.TransferButton(plan.Ready ? ready : 0), "copy",
            live ? InspectorLook.Tone.Accent : InspectorLook.Tone.Plain, 23f, bold: live);
        if (!live)
            WindowLook.Inked(transfer, InspectorUI.MutedColor);
        // written in the presser's words on the presser's machine
        if (!string.IsNullOrEmpty(Result.Value))
            NoteRow(foot, LocaleText.Plain(Result.Value), InspectorLook.Soft, "Result");
    }

    // PRESSES

    public void HandleInspectorAction(string argument)
    {
        var world = World;
        if (string.IsNullOrEmpty(argument) || world == null || IsDestroyed)
            return;
        int colon = argument.IndexOf(':');
        string verb = colon < 0 ? argument : argument[..colon];
        string rest = colon < 0 ? string.Empty : argument[(colon + 1)..];
        switch (verb)
        {
            case "transfer":
                Transfer();
                return;
            case "clear":
                if (rest == "to")
                    To.Target = null!;
                else
                    From.Target = null!;
                ForgetPicks();
                return;
            case "swap":
                {
                    var from = From.Target;
                    From.Target = To.Target;
                    To.Target = from;
                    ForgetPicks();
                    return;
                }
            case "rescan":
                Dirty();
                return;
            case "forget":
                ForgetPicks();
                return;
            case "pick":
                Picking.Value = rest;
                return;
            case "back":
                Picking.Value = string.Empty;
                return;
            case "use":
                SetPick(Picking.Value, rest);
                Picking.Value = string.Empty;
                return;
            case "auto":
                SetPick(Picking.Value, null);
                Picking.Value = string.Empty;
                return;
            case "skipthis":
                SetPick(Picking.Value, TextureTransferPlan.SkipPick);
                Picking.Value = string.Empty;
                return;
            case "skip":
                SetPick(rest, TextureTransferPlan.SkipPick);
                return;
            case "restore":
                SetPick(rest, null);
                return;
            case "ask":
                WizardReach.Ask(world, rest);
                return;
        }
    }

    private void ForgetPicks()
    {
        Picks.Value = string.Empty;
        Picking.Value = string.Empty;
        Result.Value = string.Empty;
    }

    // null takes the slot back to automatic
    private void SetPick(string? key, string? pick)
    {
        if (string.IsNullOrEmpty(key))
            return;
        var picks = TextureTransferPlan.ReadPicks(Picks.Value);
        if (pick == null)
            picks.Remove(key);
        else
            picks[key] = pick;
        Picks.Value = TextureTransferPlan.WritePicks(picks);
    }

    // judged again here for the presser, the authority's rows were for whoever opened it
    private void Transfer()
    {
        var world = World;
        if (world == null)
            return;
        var plan = TextureTransferPlan.Build(From.Target, To.Target, Picks.Value);
        var step = TransferTextureLocale.UndoStep(TextureTransferCopy.NameOf(plan.FromRoot), TextureTransferCopy.NameOf(plan.ToRoot));
        var outcome = TextureTransferCopy.Run(plan, world.LocalUser, UndoManager.ForLocalUser(world), step);
        Result.Value = Describe(outcome);
        Picking.Value = string.Empty;
        Dirty();
    }

    public static string Describe(TextureTransferOutcome outcome)
    {
        if (!outcome.Done)
            return outcome.Refusal.Resolve();
        var parts = new List<string> { TransferTextureLocale.Done(outcome.Materials, outcome.Textures, outcome.Skipped).Resolve() };
        if (outcome.Blocks > 0)
            parts.Add(TransferTextureLocale.DoneBlocks(outcome.Blocks).Resolve());
        if (outcome.Others > 0)
            parts.Add(TransferTextureLocale.DoneOthers(outcome.Others).Resolve());
        if (outcome.Already > 0)
            parts.Add(TransferTextureLocale.DoneAlready(outcome.Already).Resolve());
        if (outcome.Links > 0)
            parts.Add(TransferTextureLocale.DoneLinks(outcome.Links).Resolve());
        if (outcome.Kept > 0)
            parts.Add(TransferTextureLocale.DoneKept(outcome.Kept).Resolve());
        var alone = new List<string>();
        if (outcome.Driven > 0)
            alone.Add(WizardReach.DrivenText(WizardReach.Number(outcome.Driven)).Resolve());
        if (outcome.Refused > 0)
            alone.Add(WizardReach.RefusedText(WizardReach.Number(outcome.Refused)).Resolve());
        if (alone.Count > 0)
            parts.Add(WizardReach.LeftAlone(string.Join(", ", alone)).Resolve());
        return string.Join(" ", parts);
    }

    // WORDS ON A ROW

    private static LocaleText SlotLabel(TransferSlot slot)
    {
        string renderer = slot.Owner.Name.Length > 0 ? slot.Owner.Name : TransferTextureLocale.Unnamed.Resolve();
        if (slot.Index >= 0)
            return TransferTextureLocale.SlotName(renderer, slot.Index + 1);
        return slot.Owner.Slots.Count > 1 ? TransferTextureLocale.RestName(renderer) : TransferTextureLocale.WholeName(renderer);
    }

    private static string PathLabel(TransferRenderer renderer)
    {
        var parts = new List<string>(4);
        bool cut = false;
        for (var at = renderer.Slot; at != null && !ReferenceEquals(at, renderer.Root); at = at.Parent)
        {
            if (parts.Count == 3)
            {
                cut = true;
                break;
            }
            parts.Add(at.Name.Value ?? string.Empty);
        }
        if (parts.Count == 0)
            return TextureTransferCopy.NameOf(renderer.Root);
        parts.Reverse();
        var path = string.Join("/", parts);
        return cut ? ".../" + path : path;
    }

    private static string MaterialLabel(IAssetProvider<MaterialAsset>? material)
        => TextureTransferPlan.MaterialName(material) is { Length: > 0 } name ? name : TransferTextureLocale.Unnamed.Resolve();

    private static LocaleText HowLabel(TransferRow row)
    {
        if (row.Picked)
            return TransferTextureLocale.ByPick;
        var renderer = row.RendererBy switch
        {
            TextureTransferMatch.Path => TransferTextureLocale.ByPath,
            TextureTransferMatch.Name => TransferTextureLocale.ByName,
            TextureTransferMatch.Mesh => TransferTextureLocale.ByMesh,
            _ => TransferTextureLocale.ByShape,
        };
        return TransferTextureLocale.Joined(renderer, row.SlotBy == TextureTransferMatch.Index ? TransferTextureLocale.ByIndex : TransferTextureLocale.ByMaterialName);
    }

    private static int SlotCount(List<TransferRenderer> renderers)
    {
        int count = 0;
        foreach (var renderer in renderers)
            count += renderer.Slots.Count;
        return count;
    }

    private static int TextureCount(List<TransferRenderer> renderers)
    {
        var seen = new HashSet<IAssetProvider<TextureAsset>>();
        var materials = new HashSet<IAssetProvider<MaterialAsset>>();
        foreach (var renderer in renderers)
        {
            foreach (var slot in renderer.Slots)
            {
                if (slot.Material == null || !materials.Add(slot.Material))
                    continue;
                foreach (var picture in TextureTransferPlan.TexturesOf(slot.Material))
                    seen.Add(picture);
            }
        }
        return seen.Count;
    }

    // the main picture most of its slots wear, it stands for the whole avatar on its card
    private static IAssetProvider<TextureAsset>? CoverOf(List<TransferRenderer> renderers)
    {
        var counts = new Dictionary<IAssetProvider<TextureAsset>, int>();
        IAssetProvider<TextureAsset>? best = null;
        int most = 0;
        foreach (var renderer in renderers)
        {
            foreach (var slot in renderer.Slots)
            {
                var textures = TextureTransferPlan.TexturesOf(slot.Material);
                if (textures.Count == 0)
                    continue;
                counts.TryGetValue(textures[0], out int seen);
                counts[textures[0]] = ++seen;
                if (seen > most)
                {
                    most = seen;
                    best = textures[0];
                }
            }
        }
        return best;
    }

    // BUILDING BITS

    // the colour bar, then the first few pictures and how many more there are
    private void Look(UIBuilder ui, IAssetProvider<MaterialAsset>? material)
    {
        ui.PushStyle();
        ui.MinWidth(12f);
        ui.PreferredWidth(12f);
        ui.FlexibleWidth(0f);
        var swatch = ui.Image(null, TextureTransferPlan.TryColor(material, out var tone) ? Shown(tone) : new color(0f, 0f, 0f, 0f));
        swatch.CornerRadius.Value = 4f;
        ui.PopStyle();
        var textures = TextureTransferPlan.TexturesOf(material);
        for (int i = 0; i < Thumbs; i++)
        {
            if (i < textures.Count)
            {
                ThumbCell(ui, textures[i], ThumbSize);
                continue;
            }
            ui.PushStyle();
            ui.MinWidth(ThumbSize);
            ui.PreferredWidth(ThumbSize);
            ui.FlexibleWidth(0f);
            ui.Empty("NoThumb");
            ui.PopStyle();
        }
        Cell(ui, textures.Count > Thumbs ? TransferTextureLocale.More(textures.Count - Thumbs) : LocaleText.Empty, 34f, InspectorUI.MutedColor,
            InspectorUI.FontSize - 3f, TextHorizontalAlignment.Center);
    }

    private static color Shown(colorHDR tone)
        => new(MathF.Min(MathF.Max(tone.r, 0f), 1f), MathF.Min(MathF.Max(tone.g, 0f), 1f), MathF.Min(MathF.Max(tone.b, 0f), 1f), 1f);

    private void ThumbCell(UIBuilder ui, IAssetProvider<TextureAsset>? texture, float size)
    {
        ui.PushStyle();
        ui.MinWidth(size);
        ui.PreferredWidth(size);
        ui.FlexibleWidth(0f);
        var frame = ui.Image(null, ThumbBack);
        frame.CornerRadius.Value = DashTheme.RadiusChip;
        ui.PopStyle();
        if (texture == null)
            return;
        var thumb = frame.Slot.AddSlot("Thumb");
        var rect = thumb.AttachComponent<RectTransform>();
        rect.AnchorMin.Value = float2.Zero;
        rect.AnchorMax.Value = float2.One;
        rect.OffsetMin.Value = new float2(3f, 3f);
        rect.OffsetMax.Value = new float2(-3f, -3f);
        var image = thumb.AttachComponent<RawImage>();
        image.Texture.Target = texture;
        image.PreserveAspect.Value = true;
    }

    // a column of lines inside a row, with a builder nested into it
    private Slot Column(UIBuilder ui, string name, float width, out UIBuilder inner)
    {
        ui.PushStyle();
        if (width > 0f)
        {
            ui.MinWidth(width);
            ui.PreferredWidth(width);
            ui.FlexibleWidth(0f);
        }
        else
        {
            ui.FlexibleWidth(1f);
        }
        var column = ui.Next(name);
        ui.PopStyle();
        var layout = column.AttachComponent<VerticalLayout>();
        layout.Spacing.Value = 0f;
        layout.StretchWidth.Value = true;
        layout.StretchHeight.Value = false;
        inner = new UIBuilder(column);
        InspectorUI.ApplyTheme(inner, Slot);
        return column;
    }

    private static void Line(UIBuilder ui, in LocaleText words, float size, color tint, float height,
        TextHorizontalAlignment align = TextHorizontalAlignment.Left)
    {
        ui.PushStyle();
        ui.MinHeight(height);
        ui.PreferredHeight(height);
        ui.FlexibleHeight(0f);
        ui.FlexibleWidth(1f);
        var text = ui.Text(in words, size, tint);
        ui.PopStyle();
        text.HorizontalAlignment.Value = align;
        text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        text.WordWrap.Value = false;
        text.ClipToRect.Value = true;
        text.Ellipsis.Value = true;
    }

    // a column stretches what it holds across, so a button of its own width sits in a row of its own
    private void ButtonLine(UIBuilder ui, string action, in LocaleText label, string? icon, float height, float width = 0f)
    {
        ui.PushStyle();
        ui.MinHeight(height);
        ui.PreferredHeight(height);
        ui.FlexibleHeight(0f);
        if (width <= 0f)
        {
            InspectorLook.Button(ui, this, action, label, 0f, icon, size: WindowLook.ButtonSize);
            ui.PopStyle();
            return;
        }
        var holder = ui.Next("Buttons");
        ui.PopStyle();
        var across = holder.AttachComponent<HorizontalLayout>();
        across.StretchWidth.Value = false;
        across.StretchHeight.Value = true;
        var row = new UIBuilder(holder);
        InspectorUI.ApplyTheme(row, Slot);
        InspectorLook.Button(row, this, action, label, width, icon, size: WindowLook.ButtonSize);
    }

    private static void Spacer(UIBuilder ui)
    {
        ui.PushStyle();
        ui.MinHeight(0f);
        ui.PreferredHeight(0f);
        ui.FlexibleHeight(1f);
        ui.Empty("Spacer");
        ui.PopStyle();
    }

    private static void Pad(Slot row, float vertical)
    {
        if (row.GetComponent<HorizontalLayout>() is not { } layout)
            return;
        layout.PaddingTop.Value = vertical;
        layout.PaddingBottom.Value = vertical;
        layout.PaddingLeft.Value = 8f;
        layout.PaddingRight.Value = 8f;
    }

    private static void Cell(UIBuilder ui, in LocaleText words, float width, color tint, float size,
        TextHorizontalAlignment align = TextHorizontalAlignment.Left)
    {
        ui.PushStyle();
        if (width > 0f)
        {
            ui.MinWidth(width);
            ui.PreferredWidth(width);
            ui.FlexibleWidth(0f);
        }
        else
        {
            ui.FlexibleWidth(1f);
        }
        var text = ui.Text(in words, size, tint);
        InspectorUI.FillParent(text.RectTransform!);
        text.HorizontalAlignment.Value = align;
        text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        text.ClipToRect.Value = true;
        text.Ellipsis.Value = true;
        ui.PopStyle();
    }

    // row height is synced so it goes by the English, with room for a translation running a third longer
    private float NoteRow(Slot container, in LocaleText words, color tint, string name = "Note")
    {
        int english = LocaleManager.ResolveEnglish(in words).Length;
        float lines = System.Math.Clamp((english * 4 / 3 + 99) / 100, 1, 4);
        float height = InspectorUI.RowHeight * lines;
        InspectorUI.FixedRow(container, name, height, out var ui, Slot);
        ui.PushStyle();
        ui.FlexibleWidth(1f);
        var text = ui.Text(in words, InspectorUI.FontSize - 1f, tint);
        InspectorUI.FillParent(text.RectTransform!);
        text.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        ui.PopStyle();
        return height;
    }
}
