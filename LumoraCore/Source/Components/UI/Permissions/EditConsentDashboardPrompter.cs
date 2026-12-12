// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Runtime.CompilerServices;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Networking.Session;

namespace Lumora.Core.Components.UI;

public sealed class EditConsentAsk
{
    public World World { get; }
    public User Asker { get; }
    public string Name { get; }
    public string WorldName { get; }

    public EditConsentAsk(World world, User asker, string name, string worldName)
    {
        World = world;
        Asker = asker;
        Name = name;
        WorldName = worldName;
    }

    public bool Is(World world, User asker) => ReferenceEquals(World, world) && ReferenceEquals(Asker, asker);
}

// runs on the session worlds thread so dash work gets posted to the userspace worlds update and rechecked there -xlinka
public sealed class EditConsentDashboardPrompter : IEditConsentPrompter
{
    public void Show(World world, User asker)
    {
        var dash = UserspaceDashboard.LocalInstance;
        var home = dash?.World;
        if (dash == null || dash.IsDestroyed || home == null || home.IsDisposed || asker == null)
            return;
        var ask = new EditConsentAsk(world, asker, SessionPermissionsPanel.DisplayName(asker), WorldName(world));
        home.RunSynchronously(() =>
        {
            if (dash.IsDestroyed || dash.Dashboard is not { IsDestroyed: false } board)
                return;
            EditConsentPrompt.For(board)?.Enqueue(ask);
        });
    }

    public void Withdraw(World world, User asker)
    {
        var dash = UserspaceDashboard.LocalInstance;
        var home = dash?.World;
        if (dash == null || home == null || home.IsDisposed)
            return;
        home.RunSynchronously(() =>
        {
            if (dash.IsDestroyed || dash.Dashboard is not { IsDestroyed: false } board)
                return;
            board.Slot.GetComponent<EditConsentPrompt>()?.Withdraw(world, asker);
        });
    }

    public void Answered(World world, User owner, EditAskState was, EditAskState state) => EditConsentNotices.Answered(world, owner, was, state);

    internal static string WorldName(World? world)
        => world == null ? string.Empty : string.IsNullOrEmpty(world.WorldName?.Value) ? world.Name : world.WorldName!.Value;
}

// must run on the world's thread
public static class EditConsentNotices
{
    private const double RefusedGapSeconds = 20.0;

    private sealed class Seen
    {
        public double At = double.NegativeInfinity;
    }

    private static readonly ConditionalWeakTable<User, Seen> Refusals = new();

    public static void Answered(World? world, User? owner, EditAskState was, EditAskState state)
    {
        if (world == null || owner == null || world.IsDestroyed)
            return;
        string name = SessionPermissionsPanel.DisplayName(owner);
        // a yes nobody asked for comes from their row, Let them edit me - xlinka
        if (state == EditAskState.Granted)
            ToolNotice.Say(world, (was == EditAskState.Pending ? EditConsentLocale.YesTitle(name) : EditConsentLocale.LetTitle(name)).Resolve(),
                EditConsentLocale.YesText(name).Resolve(), DashTheme.Positive);
        else if (state == EditAskState.Viewing)
            ToolNotice.Say(world, EditConsentLocale.LookTitle(name).Resolve(), EditConsentLocale.LookText(name).Resolve(), DashTheme.Accent);
        else if (state == EditAskState.Denied)
            ToolNotice.Say(world, EditConsentLocale.NoTitle(name).Resolve(), EditConsentLocale.NoText.Resolve());
        else if (was == EditAskState.Granted)
            ToolNotice.Say(world, EditConsentLocale.TakenBackTitle(name).Resolve(), EditConsentLocale.TakenBackText(name).Resolve());
        else if (was == EditAskState.Viewing)
            ToolNotice.Say(world, EditConsentLocale.TakenBackTitle(name).Resolve(), EditConsentLocale.LookTakenBackText(name).Resolve());
        else if (was == EditAskState.Pending)
            ToolNotice.Say(world, EditConsentLocale.NoAnswerTitle(name).Resolve(), EditConsentLocale.NoAnswerText.Resolve());
    }

    public static void Refused(World? world, User? person)
    {
        if (world == null || person == null || world.IsDestroyed || person.IsDestroyed)
            return;
        var seen = Refusals.GetOrCreateValue(person);
        double now = world.Time.TotalTime;
        if (now - seen.At < RefusedGapSeconds)
            return;
        seen.At = now;
        string name = SessionPermissionsPanel.DisplayName(person);
        ToolNotice.Say(world, EditConsentLocale.RefusedTitle(name).Resolve(),
            EditConsentLocale.RefusedText(name).Resolve());
    }
}
