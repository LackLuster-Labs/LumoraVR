// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.
#if GODOT_PC

using System;
using System.Threading;
using System.Threading.Tasks;
using Steamworks;

namespace Lumora.Source.Godot.Bootstrap;

// a web API auth ticket per sign-in, the account service asks the store whose account it is. the answer lands on a
// callback the main loop pumps, so the sign-in thread waits on it, DeviceTraits gives up after a few seconds.
// the identity string must match the server's Steam:Identity or the store refuses every ticket - xlinka
internal static class SteamAccountTicket
{
    private const string Identity = "lumora";

    private static readonly object Gate = new();
    private static Callback<GetTicketForWebApiResponse_t>? _callback;
    private static TaskCompletionSource<string?>? _pending;
    private static HAuthTicket _last = HAuthTicket.Invalid;

    public static void Attach()
    {
        if (!SteamManager.Initialized || _callback != null)
            return;
        _callback = Callback<GetTicketForWebApiResponse_t>.Create(OnTicket);
        Lumora.Core.Security.DeviceTraits.UseTicket(RequestAsync);
    }

    private static Task<string?> RequestAsync(CancellationToken cancellation)
    {
        TaskCompletionSource<string?> waiting;
        lock (Gate)
        {
            if (_pending != null)
                return _pending.Task;
            waiting = _pending = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            // the last ticket was checked by the service already, no use keeping it valid
            if (_last != HAuthTicket.Invalid)
                SteamUser.CancelAuthTicket(_last);
            _last = SteamUser.GetAuthTicketForWebApi(Identity);
            if (_last == HAuthTicket.Invalid)
            {
                _pending = null;
                return Task.FromResult<string?>(null);
            }
        }
        cancellation.Register(() => Finish(null));
        return waiting.Task;
    }

    private static void OnTicket(GetTicketForWebApiResponse_t answer)
    {
        bool usable = answer.m_eResult == EResult.k_EResultOK && answer.m_cubTicket > 0 && answer.m_rgubTicket != null
            && answer.m_cubTicket <= answer.m_rgubTicket.Length;
        Finish(usable ? Convert.ToHexString(answer.m_rgubTicket!, 0, answer.m_cubTicket) : null);
    }

    private static void Finish(string? ticket)
    {
        TaskCompletionSource<string?>? done;
        lock (Gate)
        {
            done = _pending;
            _pending = null;
        }
        done?.TrySetResult(ticket);
    }
}
#endif
