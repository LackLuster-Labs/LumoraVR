// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Linq;
using Lumora.Core.Components;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Logging;

namespace Lumora.Core.Assets.Interop.Unity;

public static partial class UnityAvatarBuilder
{
    private sealed partial class FeatureBuilder
    {
        // skip flight stations and require a user choice before seating anyone - xlinka
        public void Seats(UnityVrcPlan? plan)
        {
            if (_candidate.Stations.Count == 0)
                return;
            var platforms = plan?.Program is { } program && UnityFlightStates.Of(program.Graph) is { } flight
                ? flight.Platforms.ToHashSet(StringComparer.Ordinal) : null;
            int made = 0, flying = 0;
            foreach (var part in _candidate.Stations)
            {
                try
                {
                    if (platforms != null && UnityFullController.PathOf(part.Node) is { } path
                        && platforms.Any(p => p == path || p.StartsWith(path + "/", StringComparison.Ordinal)))
                    {
                        flying++;
                        continue;
                    }
                    if (Seat(part))
                        made++;
                }
                catch (Exception ex)
                {
                    Skip("broken seats");
                    Logger.Warn($"UnityPackage: a seat on '{part.Node.Name}' could not be built: {ex.Message}");
                }
            }
            if (made > 0)
                _result.Notes.Add(made == 1 ? "1 seat others can sit in." : $"{made} seats others can sit in.");
            if (flying > 0)
                _result.Notes.Add("The seat its flight stands on is left out: flying uses the wearer's own fly.");
            if (_seatsDiffer.Count > 0)
                _result.Notes.Add("Seats: " + string.Join(", ", _seatsDiffer) + ".");
        }

        private readonly System.Collections.Generic.SortedSet<string> _seatsDiffer = new(StringComparer.Ordinal);

        private bool Seat(UnityComponentRef part)
        {
            var slot = _nodes.Resolve(part.Node);
            if (slot == null)
            {
                Skip("seats on objects that do not come across");
                return false;
            }
            var d = part.Doc;
            Slot? Point(string field)
                => d[field]?.Ref.FileId is long id and not 0 && _candidate.ResolveTransform(id) is { } node ? _nodes.Resolve(node) : null;
            var enter = Point("stationEnterPlayerLocation") ?? slot;
            var exit = Point("stationExitPlayerLocation") ?? slot;

            var seat = slot.AttachComponent<Seat>();
            seat.PositionNode.Value = UserRoot.UserNode.Root;
            seat.PositionReference.Target = enter;
            seat.RotationNode.Value = UserRoot.UserNode.Root;
            seat.RotationReference.Target = enter;
            seat.RestoreMode.Value = SeatRestoreMode.Reference;
            seat.RestoreNode.Value = UserRoot.UserNode.Root;
            seat.RestoreReference.Target = exit;
            // a sitter keeps their own size
            seat.MinScale.Value = 0f;
            seat.MaxScale.Value = 0f;
            seat.PreserveUpOnExit.Value = true;
            seat.ReleaseOnJump.Value = (d["disableStationExit"]?.Int() ?? 0) == 0;
            seat.Enabled.Value = part.Enabled;

            var guard = slot.AttachComponent<AvatarSeatGuard>();
            guard.FromSeat.Value = (d["canUseStationFromStation"]?.Int(1) ?? 1) != 0;

            var trigger = slot.AttachComponent<SeatLaserTrigger>();
            trigger.TargetSeat.Target = seat;
            trigger.AllowSit.Value = true;
            trigger.AllowRelease.Value = true;
            if ((d["PlayerMobility"]?.Int() ?? 1) == 0)
                _seatsDiffer.Add("one that lets its sitter walk holds them still");
            if ((d["seated"]?.Int(1) ?? 1) == 0)
                _seatsDiffer.Add("one meant for standing counts as sitting");
            if (d["animatorController"]?.Ref.Guid is { Length: > 0 })
                _seatsDiffer.Add("a sitting animation a seat brings is not played");
            _carried++;
            return true;
        }
    }
}
