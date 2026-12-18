// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.UI;
using Lumora.Core.Networking.Session;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components.Gizmos;

[ComponentCategory("Utility/Gizmos")]
public class GizmoModeMenuSource : ContextMenuOffer
{
    public readonly SyncRef<Interaction.DevToolItem> Tool;

    // after the Create New and Inspector sources, the tool's first two items
    public const int RingPriority = -10;

    // old sessions can hold several sources for one tool, ugh. collapse them but keep the two hands separate so an
    // ineligible source cant hide the other hands entry
    public override string? SingleItemKey => Tool.Target is { } tool ? $"Gizmo/{tool.ReferenceID}" : null;
    public override bool KeepFirstSingleItem => true;

    private static readonly float[] GizmoFill = { 0.20f, 0.17f, 0.30f, 0.92f };
    private static readonly float[] ItemFill = { 0.16f, 0.15f, 0.24f, 0.92f };
    private static readonly float[] ClearFill = { 0.42f, 0.16f, 0.18f, 0.94f };
    private static readonly float[] AskFill = { 0.13f, 0.24f, 0.30f, 0.92f };

    private static readonly Localization.LocaleText SelectParentLabel = Localization.LocaleText.Keyed("Gizmo.SelectParent", "Select Parent");
    private static readonly Localization.LocaleText SingleLabel = Localization.LocaleText.Keyed("Tools.Dev.SelectionSingle", "Select: One");
    private static readonly Localization.LocaleText MultiLabel = Localization.LocaleText.Keyed("Tools.Dev.SelectionMulti", "Select: Many");
    private static readonly Localization.LocaleText DestroyLabel = Localization.LocaleText.Keyed("Gizmo.Menu.DestroySelection", "Destroy selection");
    private static readonly Localization.LocaleText DestroyConfirmLabel = Localization.LocaleText.Keyed("Tools.Dev.DestroyConfirm", "Destroy {0}");
    private static readonly Localization.LocaleText CancelLabel = Localization.LocaleText.Keyed("Tools.Dev.Cancel", "Cancel");
    private static readonly Localization.LocaleText GizmoLabel = Localization.LocaleText.Keyed("Gizmo.Menu.Title", "Gizmo");
    private static readonly Localization.LocaleText TranslateLabel = Localization.LocaleText.Keyed("Gizmo.Menu.Translate", "Translate");
    private static readonly Localization.LocaleText RotateLabel = Localization.LocaleText.Keyed("Gizmo.Menu.Rotate", "Rotate");
    private static readonly Localization.LocaleText ScaleLabel = Localization.LocaleText.Keyed("Gizmo.Menu.Scale", "Scale");
    private static readonly Localization.LocaleText SpaceLocalLabel = Localization.LocaleText.Keyed("Gizmo.Menu.SpaceLocal", "Space: Local");
    private static readonly Localization.LocaleText SpaceGlobalLabel = Localization.LocaleText.Keyed("Gizmo.Menu.SpaceGlobal", "Space: Global");
    private static readonly Localization.LocaleText DeselectAllLabel = Localization.LocaleText.Keyed("Gizmo.Menu.DeselectAll", "Deselect All");
    private static readonly Localization.LocaleText DeselectAllDetail = Localization.LocaleText.Keyed("Gizmo.Menu.DeselectAll.Detail", "Lets go of what is picked");
    private static readonly Localization.LocaleText GizmoDetail = Localization.LocaleText.Keyed("Gizmo.Menu.Title.Detail", "Move, turn and scale it");
    private static readonly Localization.LocaleText SingleDetail = Localization.LocaleText.Keyed("Tools.Dev.SelectionSingle.Detail", "A press picks one thing");
    private static readonly Localization.LocaleText MultiDetail = Localization.LocaleText.Keyed("Tools.Dev.SelectionMulti.Detail", "Every press adds one");
    private static readonly float[] DangerFill = { 0.48f, 0.15f, 0.18f, 0.92f };
    private static readonly float[] CancelFill = { 0.30f, 0.30f, 0.32f, 0.92f };

    public GizmoModeMenuSource()
    {
        Tool = new SyncRef<Interaction.DevToolItem>(this);
    }

    public override void PopulateContextMenu(ContextMenuPage page, ContextMenuContext context)
    {
        if (Tool.Target is not { ActiveTool: Interaction.HandTool hand } tool || !tool.IsEquippedInHand(hand))
            return;
        // a carried spare or another users DevTip mustnt add to this hands ring
        if (context?.Side != null && hand.Side.Value != context.Side)
            return;
        if (context?.Pointer is { } pointer && !ReferenceEquals(pointer, hand.Laser?.Slot))
            return;

        int first = page.Items.Count;
        page.AddItem(SelectionItem(tool));
        page.AddItem(new ContextMenuItem
        {
            Colour = RingColour.DeselectAll,
            IconPath = "close",
            Label = DeselectAllLabel.Resolve(),
            Hint = DeselectAllDetail.Resolve(),
            FillColor = ClearFill,
            OnPressed = _ =>
            {
                if (!tool.IsDestroyed)
                    tool.DeselectAll();
            },
        });

        // after the ones that are always there, so those stay where they are when something gets picked
        var gizmos = GizmoPage();
        if (gizmos.Items.Count > 0)
        {
            page.AddItem(new ContextMenuItem
            {
                Colour = RingColour.Gizmo,
                IconPath = "move",
                Label = GizmoLabel.Resolve(),
                Hint = GizmoDetail.Resolve(),
                FillColor = GizmoFill,
                SubPage = gizmos,
            });
        }

        if (AskItem(tool) is { } ask)
            page.AddItem(ask);

        // only while nothing is held, held items already add this entry themselves
        if (tool.SelectedSlot.Target is { IsDestroyed: false } picked && hand.Grabber?.IsHoldingObjects != true
            && RagdollActions.Entry(picked, null) is { } ragdoll)
            page.AddItem(ragdoll);

        for (int i = first; i < page.Items.Count; i++)
            page.Items[i].Group = ContextMenuGroup.Tool;
    }

    // in Multi a second select press on a selected slot lets just that one go
    private static ContextMenuItem SelectionItem(Interaction.DevToolItem tool)
    {
        static void Say(ContextMenuItem item, Interaction.DevToolItem t)
        {
            bool many = t.Selection.Value == Interaction.DevToolItem.SelectionMode.Multi;
            item.Label = (many ? MultiLabel : SingleLabel).Resolve();
            item.Hint = (many ? MultiDetail : SingleDetail).Resolve();
            item.IconPath = many ? "workspace" : "maximize";
        }
        var picks = new ContextMenuItem
        {
            Colour = RingColour.Selection,
            FillColor = ItemFill,
            KeepsOpen = true,
            OnPressed = _ =>
            {
                if (!tool.IsDestroyed)
                    tool.Selection.Value = tool.Selection.Value == Interaction.DevToolItem.SelectionMode.Multi
                        ? Interaction.DevToolItem.SelectionMode.Single
                        : Interaction.DevToolItem.SelectionMode.Multi;
            },
            Refresh = item =>
            {
                if (tool.IsDestroyed)
                    return false;
                string was = item.Label;
                Say(item, tool);
                return item.Label != was;
            },
        };
        Say(picks, tool);
        return picks;
    }

    // confirms on a page first, and the slot is the one selected when the ring opened, not whatever is selected by the
    // time of the press
    private static ContextMenuItem? DestroyItem(Interaction.DevToolItem tool)
    {
        if (tool.DestroyableSelection is not { } slot)
            return null;
        // cancel is this page's way back, so no second Back from the ring
        var confirm = new ContextMenuPage(DestroyLabel.Resolve()) { ShowsBack = false };
        confirm.AddItem(new ContextMenuItem
        {
            Destructive = true,
            IconPath = "trash",
            Label = DestroyConfirmLabel.WithArgs(slot.Name.Value ?? "").Resolve(),
            FillColor = DangerFill,
            OnPressed = _ => { if (!tool.IsDestroyed) tool.DestroySelected(slot); },
        });
        confirm.AddItem(new ContextMenuItem
        {
            Colour = RingColour.Cancel,
            IconPath = "close",
            Label = CancelLabel.Resolve(),
            FillColor = CancelFill,
            KeepsOpen = true,
            OnPressed = _ => tool.Slot?.ActiveUserRoot?.ContextMenu?.PopPage(),
        });
        return new ContextMenuItem
        {
            Destructive = true,
            IconPath = "trash",
            Label = DestroyLabel.Resolve(),
            Detail = slot.Name.Value,
            FillColor = ClearFill,
            SubPage = confirm,
        };
    }

    private ContextMenuItem? AskItem(Interaction.DevToolItem tool)
    {
        var world = World;
        var me = world?.LocalUser;
        var selected = tool.SelectedSlot.Target;
        var person = SessionEditConsent.PersonOf(selected, me);
        if (world == null || me == null || person == null)
            return null;
        var state = SessionEditConsent.StateOf(me, person);
        if (state == EditAskState.Granted)
            return null;
        return new ContextMenuItem
        {
            Colour = RingColour.AskToEdit,
            IconPath = "lock",
            Label = RingLabel(state),
            Detail = SessionPermissionsPanel.DisplayName(person),
            FillColor = AskFill,
            IsEnabled = state == EditAskState.None,
            OnPressed = _ =>
            {
                if (!person.IsDestroyed && !world.IsDestroyed)
                    SessionEditConsent.Ask(world, person);
            },
        };
    }

    private static string RingLabel(EditAskState state) => (state switch
    {
        EditAskState.None => EditConsentLocale.AskItem,
        EditAskState.Pending => EditConsentLocale.AskedItem,
        EditAskState.Viewing => EditConsentLocale.LookItem,
        _ => EditConsentLocale.WaitItem,
    }).Resolve();

    // only this user's rig supplies the mode, space and parent actions - xlinka
    private ContextMenuPage GizmoPage()
    {
        var modes = new ContextMenuPage(GizmoLabel.Resolve());
        var gizmo = ResolveGizmo();
        if (gizmo == null && !GizmoHelper.HasLocalGizmos(World))
            return modes;

        if (gizmo != null && EngineSettings.GizmoControls == EngineSettings.GizmoControlStyle.ContextMenu)
        {
            modes.AddItem(ModeItem(gizmo, TranslateLabel.Resolve(), RingHints.Translate, "move", RingColour.Translate, 0, g => g.SwitchToTranslation()));
            modes.AddItem(ModeItem(gizmo, RotateLabel.Resolve(), RingHints.Rotate, "rotate", RingColour.Rotate, 1, g => g.SwitchToRotation()));
            modes.AddItem(ModeItem(gizmo, ScaleLabel.Resolve(), RingHints.Scale, "scale", RingColour.Scale, 2, g => g.SwitchToScale()));
        }
        // Cubes have their own axes button, the combined gizmo still needs a local/world switch
        if (gizmo != null && EngineSettings.GizmoControls != EngineSettings.GizmoControlStyle.Cubes)
        {
            modes.AddItem(new ContextMenuItem
            {
                Colour = RingColour.Space,
                IconPath = gizmo.IsLocalSpace.Value ? "package" : "worlds",
                Label = (gizmo.IsLocalSpace.Value ? SpaceLocalLabel : SpaceGlobalLabel).Resolve(),
                Hint = (gizmo.IsLocalSpace.Value ? RingHints.SpaceLocal : RingHints.SpaceGlobal).Resolve(),
                FillColor = ItemFill,
                OnPressed = _ => { if (!gizmo.IsDestroyed) gizmo.ToggleSpace(); },
            });
        }

        var tool = Tool.Target;

        // one level up, for a part picked by pointing. the ring stays up so climbing several levels is several
        // presses
        // greys out at the top, the world root is never a step
        if (gizmo != null && tool != null && Interaction.DevToolItem.CanSelectParent(gizmo))
        {
            modes.AddItem(new ContextMenuItem
            {
                Colour = RingColour.SelectParent,
                IconPath = "restore",
                Label = SelectParentLabel.Resolve(),
                Detail = gizmo.TargetSlot?.Parent?.Name.Value,
                FillColor = ItemFill,
                KeepsOpen = true,
                OnPressed = _ => { if (!tool.IsDestroyed) tool.SelectParent(gizmo); },
                Refresh = item =>
                {
                    bool can = !tool.IsDestroyed && Interaction.DevToolItem.CanSelectParent(gizmo);
                    var detail = can ? gizmo.TargetSlot?.Parent?.Name.Value : null;
                    if (item.IsEnabled == can && item.Detail == detail)
                        return false;
                    item.IsEnabled = can;
                    item.Detail = detail;
                    return true;
                },
            });
        }

        if (tool != null && DestroyItem(tool) is { } destroy)
            modes.AddItem(destroy);

        return modes;
    }

    // one gizmo mode, lit while in use. the ring stays up so a switch shows on the plates straight away and another
    // needs no reopen
    private static ContextMenuItem ModeItem(SlotGizmo gizmo, string label, Localization.LocaleText hint, string icon, int colour, int mode, System.Action<SlotGizmo> switchTo)
    {
        return new ContextMenuItem
        {
            Label = label,
            Hint = hint.Resolve(),
            IconPath = icon,
            Colour = colour,
            FillColor = ItemFill,
            IsToggle = true,
            IsChoice = true,
            IsToggled = gizmo.ActiveMode.Value == mode,
            KeepsOpen = true,
            OnPressed = _ => { if (!gizmo.IsDestroyed) switchTo(gizmo); },
            Refresh = item =>
            {
                bool on = !gizmo.IsDestroyed && gizmo.ActiveMode.Value == mode;
                if (item.IsToggled == on)
                    return false;
                item.IsToggled = on;
                return true;
            },
        };
    }

    // the tools own selection wins, else a local selection from the inspector. another users selection must never
    // silently become this hands target
    private SlotGizmo? ResolveGizmo()
    {
        var selected = Tool.Target?.SelectedSlot.Target;
        if (selected != null && !selected.IsDestroyed)
        {
            var owned = GizmoHelper.GetGizmo(selected);
            if (owned != null && !owned.IsDestroyed)
                return owned;
        }
        var local = WorldGizmos.For(World)?.OwnedBy(World?.LocalUser);
        return local is { Count: > 0 } ? local[0] : null;
    }
}
