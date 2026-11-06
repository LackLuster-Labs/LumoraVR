// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core.Networking.Dmx;
using Lumora.Core.Networking.Web;

namespace Lumora.Core.Networking.ArtNet;

// read fixture tables and labels with per-device consent, without discovery or fixture writes
// pace requests because they share the DMX line with live levels - xlinka
internal static class ArtNetFixtures
{
    private const int LabelReads = 3;

    private static readonly DmxWindow Overall = new(ArtNetLimits.RdmRequestsPerSecondOverall, 1);
    private static readonly long ControllerUid = ArtRdmCodec.NewControllerUid();
    private static int _transaction;

    private static Task<WebAccessAnswer> Ask(string address, string asker, AccessWorld world, string? stated, CancellationToken cancel)
    {
        var target = AccessTarget.ToHost(AccessScope.ArtNetRdm, address, ArtNetProtocol.Port).In(world);
        return ScriptWebClient.Shared.Access.AskAsync(target, asker, world.Name, stated, cancel);
    }

    private static string DeniedText(string address, WebAccessAnswer answer)
        => answer == WebAccessAnswer.Denied ? $"Reading fixtures on {address} was denied" : $"Reading fixtures on {address} was not answered";

    public static async Task<ArtNetFixtureList> ListAsync(IPAddress device, uint paceKey, int universe, string asker, AccessWorld world, string? stated, CancellationToken cancel)
    {
        if (ArtNetExchange.Refusal(device) is { } why)
            return ArtNetFixtureList.Failed(why);
        string address = device.ToString();
        var answer = await Ask(address, asker, world, stated, cancel).ConfigureAwait(false);
        if (answer != WebAccessAnswer.Allowed)
            return ArtNetFixtureList.Denied(DeniedText(address, answer));
        if (!DmxPace.TryTake(paceKey, DmxPace.RdmLane, ArtNetLimits.RdmRequestsPerSecond) || !Overall.TryTake())
            return ArtNetFixtureList.Failed("Too many requests for fixtures, a moment ago");
        if (!ArtNetExchange.TryEnter())
            return ArtNetFixtureList.Failed("Another request to a device is under way");
        try
        {
            var found = new SortedSet<long>();
            var blocks = new HashSet<int>();
            int total = 0;
            bool heard = false, refused = false;
            var outcome = await ArtNetExchange.RunAsync(device, ArtRdmCodec.WriteTodRequest(universe), datagram =>
            {
                if (!ArtRdmCodec.TryReadTod(datagram, out var block) || block.Universe != universe)
                    return false;
                heard = true;
                if (block.Refused)
                {
                    refused = true;
                    return true;
                }
                total = block.Total;
                if (blocks.Add(block.Block))
                {
                    int count = block.Uids.Length / ArtRdmCodec.UidLength;
                    for (int i = 0; i < count && found.Count < ArtNetLimits.MaxFixtures; i++)
                        found.Add(ArtRdmCodec.UidAt(block.Uids, i));
                }
                return found.Count >= System.Math.Min(total, ArtNetLimits.MaxFixtures);
            }, ArtNetLimits.TodAnswerSeconds, cancel).ConfigureAwait(false);
            if (refused)
                return ArtNetFixtureList.Failed($"{address} has no list of fixtures yet");
            if (!string.IsNullOrEmpty(outcome))
                return ArtNetFixtureList.Failed(outcome);
            if (!heard)
                return ArtNetFixtureList.Failed($"{address} did not answer");
            return new ArtNetFixtureList(WebOutcome.Response, found.Select(ArtRdmCodec.UidText).ToList(), total, string.Empty);
        }
        finally
        {
            ArtNetExchange.Leave();
        }
    }

    public static async Task<ArtNetFixtureLabels> ReadAsync(IPAddress device, uint paceKey, int universe, long uid, string asker, AccessWorld world, string? stated, CancellationToken cancel)
    {
        if (ArtNetExchange.Refusal(device) is { } why)
            return ArtNetFixtureLabels.Failed(why);
        string address = device.ToString();
        var answer = await Ask(address, asker, world, stated, cancel).ConfigureAwait(false);
        if (answer != WebAccessAnswer.Allowed)
            return ArtNetFixtureLabels.Denied(DeniedText(address, answer));
        if (!ArtNetExchange.TryEnter())
            return ArtNetFixtureLabels.Failed("Another request to a device is under way");
        try
        {
            var labels = new string[LabelReads];
            int[] parameters = { ArtRdmCodec.ParameterDeviceLabel, ArtRdmCodec.ParameterDeviceModel, ArtRdmCodec.ParameterManufacturer };
            bool anyAnswer = false;
            for (int i = 0; i < LabelReads; i++)
            {
                // waits for a slot, don't fail halfway through a fixture
                while (!DmxPace.TryTake(paceKey, DmxPace.RdmLane, ArtNetLimits.RdmRequestsPerSecond) || !Overall.TryTake())
                    await Task.Delay(50, cancel).ConfigureAwait(false);
                byte transaction = (byte)Interlocked.Increment(ref _transaction);
                int parameter = parameters[i];
                string label = string.Empty;
                var packet = ArtRdmCodec.WriteRdmGet(universe, uid, ControllerUid, transaction, parameter);
                var outcome = await ArtNetExchange.RunAsync(device, packet, datagram =>
                {
                    if (!ArtRdmCodec.TryReadRdmResponse(datagram, out var response) || response.Transaction != transaction
                        || response.Source != uid || response.Destination != ControllerUid || response.Parameter != parameter)
                        return false;
                    // a fixture that refuses or asks to wait still answered, just with no label
                    if (response.ResponseType == ArtRdmCodec.ResponseAck)
                        label = ArtRdmCodec.ReadLabel(response.Data);
                    return true;
                }, ArtNetLimits.RdmAnswerSeconds, cancel).ConfigureAwait(false);
                if (!string.IsNullOrEmpty(outcome))
                    return ArtNetFixtureLabels.Failed(outcome);
                anyAnswer |= outcome == null;
                labels[i] = label;
            }
            if (!anyAnswer)
                return ArtNetFixtureLabels.Failed($"The fixture {ArtRdmCodec.UidText(uid)} did not answer");
            return new ArtNetFixtureLabels(WebOutcome.Response, labels[0], labels[1], labels[2], string.Empty);
        }
        finally
        {
            ArtNetExchange.Leave();
        }
    }
}
