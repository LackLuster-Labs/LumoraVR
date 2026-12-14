// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Networking.ArtNet;

// per machine, across every world
public static class ArtNetLimits
{
    public const int PollAnswersPerSecond = 64;
    public const int MaxAnswerDelayMilliseconds = 1000;

    public const double SearchSeconds = 3;
    public const int MaxFoundNodes = 256;

    // every 2.5 to 3 s as the spec requires of a controller, nothing polls sooner than the floor
    public const double PollSeconds = 2.75;
    public const double PollFloorSeconds = 2.5;

    // two polls unanswered plus a second for the last reply, one lost datagram isn't a device gone
    public const double NodeLostSeconds = 2 * PollSeconds + 1;

    public const int NodeEventsPerSecond = 20;
    public const int WaitingNodeEvents = 32;

    // per second, per target and machine-wide
    public const float TimeCodesPerSecond = 30f;
    public const int TimeCodesPerSecondOverall = 120;
    public const float TriggersPerSecond = 10f;
    public const int TriggersPerSecondOverall = 40;
    public const float CommandsPerSecond = 4f;
    public const int CommandsPerSecondOverall = 16;
    public const float AlternatesPerSecond = 20f;
    public const int AlternatesPerSecondOverall = 160;

    // devices keep these in flash, a loop could wear it out. one per device every 2 s, few machine-wide
    public const float AddressesPerSecond = 0.5f;
    public const int AddressesPerMinuteOverall = 30;
    public const double AddressAnswerSeconds = 3;

    // fixture reads go over the DMX line, shared with levels
    public const float RdmRequestsPerSecond = 4f;
    public const int RdmRequestsPerSecondOverall = 16;
    public const double TodAnswerSeconds = 3;
    public const double RdmAnswerSeconds = 1.5;
    public const int MaxFixtures = 512;

    // per second a receiver accepts from other senders, and how many queue
    public const int HeardTriggersPerSecond = 20;
    public const int HeardCommandsPerSecond = 10;
    public const int HeardDiagnosticsPerSecond = 10;
    public const int WaitingHeard = 16;
}
