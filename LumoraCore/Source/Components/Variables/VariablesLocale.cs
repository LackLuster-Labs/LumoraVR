// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Localization;

namespace Lumora.Core.Components.Variables;

public static class VariablesLocale
{
    public static readonly LocaleText Target = "Inspector.Variable.Target".AsLocale("Target");
    public static readonly LocaleText None = "Inspector.Variable.None".AsLocale("none");
    public static readonly LocaleText NotGranted = "Inspector.Variable.NotGranted".AsLocale("linked, not granted");
    public static readonly LocaleText Source = "Inspector.Variable.Source".AsLocale("Source");
    public static readonly LocaleText FromVariable = "Inspector.Variable.FromVariable".AsLocale("variable");
    public static readonly LocaleText DefaultValue = "Inspector.Variable.DefaultValue".AsLocale("default value");
    public static readonly LocaleText DefaultTarget = "Inspector.Variable.DefaultTarget".AsLocale("default target");
    public static readonly LocaleText BackingField = "Inspector.Variable.BackingField".AsLocale("Backing field");
    public static readonly LocaleText BackingReference = "Inspector.Variable.BackingReference".AsLocale("Backing reference");
    public static readonly LocaleText Writes = "Inspector.Variable.Writes".AsLocale("Writes");
    public static readonly LocaleText FieldDriven = "Inspector.Variable.FieldDriven".AsLocale("refused (field is driven)");
    public static readonly LocaleText ReferenceDriven = "Inspector.Variable.ReferenceDriven".AsLocale("refused (reference is driven)");
    public static readonly LocaleText ReadOnly = "Inspector.Variable.ReadOnly".AsLocale("refused (read only)");
    public static readonly LocaleText Type = "Inspector.Variable.Type".AsLocale("Type");
    public static readonly LocaleText NoType = "Inspector.Variable.NoType".AsLocale("<none>");
    public static LocaleText Unresolved(string name) => "Inspector.Variable.Unresolved".AsLocale("UNRESOLVED ({0})", name);
    public static readonly LocaleText Path = "Inspector.Variable.Path".AsLocale("Path");
    public static readonly LocaleText Unbound = "Inspector.Variable.Unbound".AsLocale("<unbound>");
    public static readonly LocaleText Rejected = "Inspector.Variable.Rejected".AsLocale("REJECTED (illegal characters)");
    public static readonly LocaleText ScopeName = "Inspector.Variable.ScopeName".AsLocale("Scope name");
    public static readonly LocaleText Scope = "Inspector.Variable.Scope".AsLocale("Scope");
    public static readonly LocaleText NoneFound = "Inspector.Variable.NoneFound".AsLocale("none found");
    public static readonly LocaleText Unnamed = "Inspector.Variable.Unnamed".AsLocale("<unnamed>");
    public static readonly LocaleText Identity = "Inspector.Variable.Identity".AsLocale("Identity");
    public static readonly LocaleText Role = "Inspector.Variable.Role".AsLocale("Role");
    public static readonly LocaleText WriteOnly = "Inspector.Variable.WriteOnly".AsLocale("driver (write only)");
    public static readonly LocaleText Provides = "Inspector.Variable.Provides".AsLocale("provides value");
    public static readonly LocaleText Participants = "Inspector.Variable.Participants".AsLocale("Participants");
    public static readonly LocaleText NotRegistered = "Inspector.Variable.NotRegistered".AsLocale("not registered");
    public static LocaleText ReadableOf(int readable, int total)
        => "Inspector.Variable.ReadableOf".AsLocale("{0} readable / {1} total", readable, total);
    public static readonly LocaleText CurrentValue = "Inspector.Variable.CurrentValue".AsLocale("Current value");
    public static readonly LocaleText Triggers = "Inspector.Variable.Triggers".AsLocale("Triggers");
    public static LocaleText TriggersValue(bool onLoad, bool onDuplicate)
        => "Inspector.Variable.TriggersValue".AsLocale(
            "load {0, select, on {on} other {off}}, duplicate {1, select, on {on} other {off}}", onLoad ? "on" : "off", onDuplicate ? "on" : "off");
    public static readonly LocaleText LastReset = "Inspector.Variable.LastReset".AsLocale("Last reset");
    public static readonly LocaleText NotRun = "Inspector.Variable.NotRun".AsLocale("has not run");
    public static readonly LocaleText Name = "Inspector.Variable.Name".AsLocale("Name");
    public static readonly LocaleText Binding = "Inspector.Variable.Binding".AsLocale("Binding");
    public static readonly LocaleText DirectOnly = "Inspector.Variable.DirectOnly".AsLocale("direct only");
    public static readonly LocaleText DefaultAndDirect = "Inspector.Variable.DefaultAndDirect".AsLocale("default + direct");
    public static readonly LocaleText LiveVariables = "Inspector.Variable.LiveVariables".AsLocale("Live variables");
    public static LocaleText More(int count) => "Inspector.Variable.More".AsLocale("+{0} more", count);
    public static LocaleText ManagerValue(string value, int readable, int total)
        => "Inspector.Variable.ManagerValue".AsLocale("{0}  ({1}/{2} readable)", value, readable, total);
}
