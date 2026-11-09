// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.
// compile out on mobile: no Steamworks on Android, a type merely mentioning a Steamworks type can't load -xlinka
#if GODOT_PC

namespace Lumora.Godot.Networking.Transports.Steam;

// Steam transport caps SendMessageToConnection at 512KB, bigger payloads go as a 4-byte length prefix then 512KB
// chunks
// UseCurrentThread on every fragment keeps them in order on the channel -xlinka
internal struct ReassemblyState
{
    public byte[] buffer;
    public int expectingBytes;
    public int receivedBytes;
}

internal delegate void SteamMessageHandler(ulong steamId, uint connectionHandle, byte[] data, int length);

internal delegate void SteamConnectionFailureHandler(uint connectionHandle);

internal delegate ref ReassemblyState ReassemblyStateFetcher(uint connectionHandle);
#endif
