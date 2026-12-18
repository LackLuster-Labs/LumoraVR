// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Nexus.Transport;

// VOICE GOES FIRST
// voice, poses and the rest of the live streams leave ahead of files, avatar copies and join data on every transport,
// and files are paced to a small standing queue so a frame never sits behind a backed up link. on a TCP link through a
// node a file used to hold a few hundred KB to seconds of data in front of every voice frame
// LUMORA_VOICE_LANE=0 puts every transport back as it was - xlinka
public static class VoiceLane
{
    public static readonly bool On = Environment.GetEnvironmentVariable("LUMORA_VOICE_LANE") != "0";
}
