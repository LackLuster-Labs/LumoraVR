// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using Helio.UI;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Components.UI;
using Lumora.Core.Localization;
using Lumora.Core.Networking.Session;
using Lumora.Core.Security;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components;

// exclude worn bodies, protected content and local UI
// held content requires the holders consent and every write still goes through the gate - xlinka
public static class WizardReach
{
    // open panels, parked deletes and local slots aren't world content, nor anything under them
    public static bool Hidden(Slot slot)
    {
        if (slot.IsLocalElement)
            return true;
        for (var at = slot; at != null && !at.IsRootSlot; at = at.Parent)
        {
            if ((at.IsPanel && !at.Persistent.Value) || UndoGraveyard.IsGraveyard(at))
                return true;
        }
        return false;
    }

    // what a slots ancestors put it under, its own components get added with With
    public static WizardUnder Above(Slot slot)
    {
        var under = WizardUnder.None;
        var parent = slot.Parent;
        if (parent == null)
            return under;
        if (ImmutableComponent.IsProtected(parent))
            under |= WizardUnder.Marked;
        if (parent.ActiveUserRoot != null)
        {
            under |= WizardUnder.Person;
            for (var at = slot; at.Parent is { } up && up.GetComponent<UserRoot>() == null; at = up)
            {
                if (IsHolder(up))
                {
                    under |= WizardUnder.Held;
                    break;
                }
            }
        }
        for (var at = parent; at != null; at = at.Parent)
        {
            if (at.GetComponent<Canvas>() != null)
            {
                under |= WizardUnder.Canvas;
                break;
            }
        }
        return under;
    }

    public static WizardUnder With(WizardUnder under, Component component) => component switch
    {
        { IsDestroyed: true } => under,
        Canvas => under | WizardUnder.Canvas,
        ImmutableComponent marker when marker.Enabled.Value => under | WizardUnder.Marked,
        UserRoot => (under | WizardUnder.Person) & ~WizardUnder.Held,
        _ => under,
    };

    // what a slots children are under, a hands holder makes them held
    public static WizardUnder Below(Slot slot, WizardUnder under)
        => (under & WizardUnder.Person) != 0 && IsHolder(slot) ? under | WizardUnder.Held : under;

    // one slot on its own, for a wizard with a handful of things to judge
    public static WizardUnder Of(Slot slot)
    {
        var under = Above(slot);
        var components = slot.Components;
        for (int i = 0; i < components.Count; i++)
            under = With(under, components[i]);
        return under;
    }

    // by name not through the grabber, its holder getter makes the bloody slot when there is none yet
    private static bool IsHolder(Slot slot) => slot.Name.Value == "Holder" && slot.Parent?.GetComponent<Grabber>() != null;

    // sealsHere and account once per pass, ItemSeals.CountIn(world) > 0 and ItemSeals.AccountOf(viewer)
    public static WizardSkip Judge(Slot slot, WizardUnder under, User? viewer, bool sealsHere, string? account, out User? person)
    {
        person = null;
        if ((under & WizardUnder.Marked) != 0)
            return WizardSkip.Marked;
        if ((under & WizardUnder.Person) != 0)
        {
            if ((under & WizardUnder.Held) == 0)
                return WizardSkip.Person;
            person = slot.ActiveUserRoot?.ActiveUser;
            if (person is { IsDestroyed: false } && !ReferenceEquals(person, viewer) && !SessionEditConsent.Allows(person, viewer))
                return WizardSkip.NoYes;
        }
        if (sealsHere && ItemSeals.JudgeInside(slot, account, SealRule.Inspect, out _, out _) == SealVerdict.Refused)
            return WizardSkip.Sealed;
        return WizardSkip.None;
    }

    // a drive that takes edits keeps whats written under its own output so that write counts as made
    // the gate turns a field write down without throwing, so a value that didnt land is how a refusal shows here
    public static WizardWrite Set<T>(Sync<T> field, T value, bool apply, UndoManager? undo, LocaleText step)
    {
        if (EqualityComparer<T>.Default.Equals(field.Value, value))
            return WizardWrite.Already;
        if (field.IsHeldAgainstEdits)
            return WizardWrite.Driven;
        if (field.IsConfigLocked)
            return WizardWrite.Refused;
        if (!apply)
            return WizardWrite.Changed;
        T before = field.Value;
        try
        {
            FieldEdits.Put(field, value);
        }
        catch (UnauthorizedAccessException ex)
        {
            LumoraLogger.Warn($"WizardReach: refused: {ex.Message}");
            return WizardWrite.Refused;
        }
        if (field.DriveTakingEdits == null && !EqualityComparer<T>.Default.Equals(field.Value, value))
            return field.IsDriven ? WizardWrite.Driven : WizardWrite.Refused;
        undo?.Record(new FieldEditUndoBatch(field, before, value, step, mergeable: false));
        return WizardWrite.Changed;
    }

    // WORDS

    public static string Number(long value) => value.ToString("N0", CultureInfo.CurrentCulture);

    public static LocaleText SkipText(WizardSkip skip, string count) => skip switch
    {
        WizardSkip.Person => "Wizard.Skip.Person".AsLocale("{0} on people", count),
        WizardSkip.NoYes => "Wizard.Skip.NoYes".AsLocale("{0} held by someone who hasn't said yes", count),
        WizardSkip.Sealed => "Wizard.Skip.Sealed".AsLocale("{0} protected by their owner", count),
        WizardSkip.Marked => "Wizard.Skip.Marked".AsLocale("{0} marked untouchable", count),
        _ => LocaleText.Plain(count),
    };

    public static LocaleText DrivenText(string count) => "Wizard.Skip.Driven".AsLocale("{0} driven by something else", count);

    public static LocaleText RefusedText(string count) => "Wizard.Skip.Refused".AsLocale("{0} refused by the session", count);

    public static LocaleText LeftAlone(string list) => "Wizard.LeftAlone".AsLocale("Left alone: {0}.", list);

    public static LocaleText Done(string action, string count) => "Wizard.Result".AsLocale("{0}: {1} changed", action, count);

    public static LocaleText AlreadyWere(string count) => "Wizard.Already".AsLocale("{0} already were", count);

    public static LocaleText AskFor(string name, string count)
        => "Wizard.Ask".AsLocale("Ask {0} to let you edit what they hold ({1})", name, count);

    // ASKING: a row per user whose held things were skipped for lack of consent, pressed as "ask:<user id>"
    // returns the longest remaining refusal or wait in seconds so the caller can recheck then
    public static long AskRows(Slot container, Component handler, IReadOnlyDictionary<User, int> waiting, User? viewer, Slot themeContext)
    {
        long longest = 0;
        foreach (var (person, count) in waiting)
        {
            if (person.IsDestroyed)
                continue;
            string name = SessionPermissionsPanel.DisplayName(person);
            var state = SessionEditConsent.StateOf(viewer, person);
            long left = SessionEditConsent.SecondsLeft(viewer, person);
            longest = System.Math.Max(longest, left);
            if (state == EditAskState.None)
            {
                InspectorUI.FixedRow(container, "Ask", InspectorUI.RowHeight, out var ui, themeContext);
                InspectorUI.RelayButton(ui, handler, "ask:" + person.ReferenceID.RawValue.ToString(CultureInfo.InvariantCulture),
                    AskFor(name, Number(count)), 0f);
                continue;
            }
            var line = state switch
            {
                EditAskState.Pending => EditConsentLocale.InspectorPending(name),
                EditAskState.Denied => EditConsentLocale.InspectorDenied(name, EditConsentLocale.Clock(left)),
                EditAskState.Waiting => EditConsentLocale.InspectorWaiting(name, EditConsentLocale.Clock(left)),
                EditAskState.Viewing => EditConsentLocale.LookTitle(name),
                _ => EditConsentLocale.InspectorGranted(name),
            };
            InspectorUI.FixedRow(container, "Consent", InspectorUI.RowHeight, out var noteUi, themeContext);
            noteUi.PushStyle();
            noteUi.FlexibleWidth(1f);
            var text = noteUi.Text(in line, InspectorUI.FontSize - 1f, state == EditAskState.Denied ? DashTheme.Warning : InspectorUI.MutedColor);
            InspectorUI.FillParent(text.RectTransform!);
            text.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
            text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
            noteUi.PopStyle();
        }
        return longest;
    }

    // the presser asks for themselves, whoever the row was built for. call on the world's own update
    public static bool Ask(World? world, string id)
    {
        if (world == null || !ulong.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out ulong raw)
            || world.ReferenceController?.GetObjectOrNull(new RefID(raw)) is not User { IsDestroyed: false } person)
            return false;
        return SessionEditConsent.Ask(world, person);
    }

    // after an undo or a redo, whether the step touched anything at or under the scope so a list of it has gone stale
    public static bool Touches(IUndoBatch batch, Slot? scope)
    {
        if (scope == null || scope.IsDestroyed || batch is not IUndoTargetQuery query)
            return false;
        try
        {
            return query.ReferencesElement(scope);
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"WizardReach: undo target query threw: {ex.Message}");
            return false;
        }
    }
}
