// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Threading.Tasks;
using Lumora.Core.Networking.ArtNet;
using Lumora.Core.Networking.Web;
using Lumora.Script;

namespace Lumora.Core.Scripting;

internal static class ArtNetDeviceChanging
{
    public static void Answer(AwaitTicket<ArtNetDeviceChanged> ticket, Task<ArtNetDeviceAnswer> change)
    {
        change.ContinueWith(done =>
        {
            if (ticket.Cancelled.IsCancellationRequested)
            {
                ticket.Abandon();
                return;
            }
            var result = done.IsCompletedSuccessfully ? done.Result : ArtNetDeviceAnswer.Failed("The change could not be sent");
            string exit = result.Outcome switch
            {
                WebOutcome.Response => "done",
                WebOutcome.Denied => "denied",
                _ => "failed",
            };
            ticket.Answer(exit, new ArtNetDeviceChanged(result.ShortName, result.LongName, result.Error));
        }, TaskScheduler.Default);
    }
}
