// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Lumora.Core.Components.Scripting;

namespace Lumora.Core.Scripting;

// run only host-enabled JoinCheck groups after identity, bans and access checks
// checks may only restrict entry and choose a role allowed by the world mode
// refusal, flow completion or idle ends the check; any refusal or activity beyond AnswerSeconds rejects entry - xlinka
public static class ScriptJoinChecks
{
    public const double AnswerSeconds = 15.0;

    public readonly record struct Verdict(bool Refused, string? Reason, string? Role);

    private sealed class Asking
    {
        public required JoinRequest Request;
        public required List<ScriptGroupRuntime> Checks;
        public required bool[] Heard;
        public required long Deadline;
        public required TaskCompletionSource<Verdict> Answer;
    }

    // any thread, checks run on the worlds thread and the result comes back on a worker
    public static Task<Verdict> AskAsync(World world, string accountId, string name, string machineId, bool friend, bool silenced)
    {
        var answer = new TaskCompletionSource<Verdict>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (world == null || world.IsDisposed)
        {
            answer.TrySetResult(default);
            return answer.Task;
        }
        world.RunSynchronously(() =>
        {
            try
            {
                Begin(world, accountId ?? string.Empty, name ?? string.Empty, machineId ?? string.Empty, friend, silenced, answer);
            }
            catch (Exception ex)
            {
                Logging.Logger.Warn($"Join checks: could not ask the world's checks: {ex.Message}");
                answer.TrySetResult(new Verdict(true, "This world's join check could not run", null));
            }
        });
        return answer.Task;
    }

    private static void Begin(World world, string accountId, string name, string machineId, bool friend, bool silenced,
        TaskCompletionSource<Verdict> answer)
    {
        if (world.IsDisposed || !world.IsAuthority)
        {
            answer.TrySetResult(default);
            return;
        }
        var checks = new List<ScriptGroupRuntime>();
        foreach (var group in world.Scripts.Groups.All)
        {
            if (group.JoinCheck is { } runtime)
                checks.Add(runtime);
        }
        if (checks.Count == 0)
        {
            answer.TrySetResult(default);
            return;
        }

        string key = UserMachineId.KeyFor(world, machineId);
        var request = new JoinRequest(world, accountId, name, key, accountId.Length == 0, friend, silenced);
        var payload = new JoinRequested(request, accountId, name, key, request.Guest, friend, silenced);
        var asking = new Asking
        {
            Request = request,
            Checks = checks,
            Heard = new bool[checks.Count],
            Deadline = Environment.TickCount64 + (long)(AnswerSeconds * 1000),
            Answer = answer,
        };
        for (int i = 0; i < checks.Count; i++)
        {
            int at = i;
            checks[i].Enqueue(runner =>
            {
                var result = runner.Raise(payload);
                asking.Heard[at] = true;
                return result;
            });
        }
        world.RunInUpdates(1, () => Poll(world, asking));
    }

    private static void Poll(World world, Asking asking)
    {
        var request = asking.Request;
        if (world.IsDisposed)
        {
            Settle(asking, new Verdict(true, "The world closed", null));
            return;
        }
        bool busy = false;
        for (int i = 0; i < asking.Checks.Count && !busy; i++)
        {
            var check = asking.Checks[i];
            if (!check.CanRun)
                continue;
            var instance = check.Runner.Instance;
            busy = !asking.Heard[i] || check.QueuedEvents > 0 || instance.PendingAwaits > 0 || instance.PendingTimers > 0;
        }
        if (request.Answer != JoinAnswer.None || !busy)
        {
            Settle(asking, request.Answer == JoinAnswer.Refused
                ? new Verdict(true, request.Reason ?? "This world's join check turned you away", null)
                : new Verdict(false, null, request.Role));
            return;
        }
        if (Environment.TickCount64 >= asking.Deadline)
        {
            Logging.Logger.Warn($"Join checks: no answer for '{request.Name}' after {AnswerSeconds:0} s; turned away");
            Settle(asking, new Verdict(true, "This world's join check did not answer in time", null));
            return;
        }
        world.RunInUpdates(1, () => Poll(world, asking));
    }

    private static void Settle(Asking asking, in Verdict verdict)
    {
        asking.Request.Settled = true;
        asking.Answer.TrySetResult(verdict);
    }

    internal static bool Answerable(ScriptContext ctx, JoinRequest? request)
    {
        if (request == null)
        {
            ctx.Fail("no join request");
            return false;
        }
        if (!ReferenceEquals(request.World, ctx.World) || !ctx.World.IsAuthority)
        {
            ctx.Fail("only a script on the host answers join requests");
            return false;
        }
        return true;
    }

    // role name if the world's mode offers it, never Host
    public static string? AssignableRole(World world, string? role, out string why)
    {
        why = string.Empty;
        var permissions = world.DataModelPermissions;
        var found = permissions?.FindRole(role?.Trim());
        if (permissions == null || found == null)
        {
            why = $"no role is named '{role}'";
            return null;
        }
        if (ReferenceEquals(found, permissions.HostRole))
        {
            why = "nobody is made host";
            return null;
        }
        foreach (var offered in permissions.AssignableRolesFor(world.Mode))
        {
            if (ReferenceEquals(offered, found))
                return found.Name;
        }
        why = $"this world's mode offers no {found.Name} role";
        return null;
    }

    internal static void GiveRole(World world, User user, string? role)
    {
        if (string.IsNullOrEmpty(role) || !world.IsAuthority || AssignableRole(world, role, out _) is not { } name
            || world.DataModelPermissions?.FindRole(name) is not { } found)
            return;
        world.PermissionConfig?.SetRole(user, name);
        world.DataModelPermissions.SetUserRole(user, found);
    }
}
