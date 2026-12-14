// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.
// compile out on mobile: no Steamworks on Android, a type merely mentioning a Steamworks type can't load -xlinka
#if GODOT_PC

namespace Lumora.Godot.Networking.Transports.Steam;

// reliable over one message = 4-byte length then message-sized pieces. exactly 4 bytes goes the same way or the
// receiver reads it as a length, piss easy to break
// unreliable over MaxUnreliableSize goes reliable -xlinka
internal static class SteamFraming
{
    // max SendMessageToConnection takes in one message
    public const int MaxMessageSize = 524288;

    // max the library sends unreliably. anything bigger it quietly sends reliable behind our fucking back, cheers for
    // that
    // so it turns up flagged reliable and on a channel whose frame is still waiting for room it lands between that
    // frames pieces
    // receiver takes it for a piece and the connection drops or the frame comes out wrong -xlinka
    public const int MaxUnreliableSize = 16500;

    public const int PrefixLength = 4;

    public const int MaxReassembledBytes = 64 * 1024 * 1024;

    public enum Arrival
    {
        // a frame on its own, pass it through
        Whole,
        // length of a frame whose pieces follow
        Prefix,
        // one piece of the frame being collected
        Piece,
    }

    public static bool NeedsPrefix(long count, bool reliable)
        => reliable && (count == PrefixLength || count > MaxMessageSize);

    public static int PieceCount(long count)
        => count <= 0 ? 0 : (int)((count + MaxMessageSize - 1) / MaxMessageSize);

    // reliable messages after a length are that frames pieces till full, each whole and the last whatever is lacking
    // a reliable message of another size in between came from an older build, see MaxUnreliableSize, handed on as is
    public static Arrival Classify(in ReassemblyState state, bool reliable, int payloadSize)
    {
        if (!reliable)
            return Arrival.Whole;
        if (state.buffer != null)
            return payloadSize == MaxMessageSize || payloadSize == state.expectingBytes - state.receivedBytes ? Arrival.Piece : Arrival.Whole;
        return payloadSize == PrefixLength ? Arrival.Prefix : Arrival.Whole;
    }

    // false for any length our senders never announce. valid = exactly four bytes, or more than one message holds up
    // to the ceiling
    // either way the sending connection is fucked
    public static bool Begin(ref ReassemblyState state, int announced)
    {
        bool valid = announced == PrefixLength || (announced > MaxMessageSize && announced <= MaxReassembledBytes);
        if (!valid)
        {
            Reset(ref state);
            return false;
        }
        state.buffer = new byte[announced];
        state.expectingBytes = announced;
        state.receivedBytes = 0;
        return true;
    }

    // offset in the frame for a piece this size, -1 if it would run past the announced length
    public static int Place(ref ReassemblyState state, int payloadSize)
    {
        if (state.buffer == null || state.receivedBytes < 0 || state.expectingBytes < 0 || payloadSize <= 0
            || payloadSize > state.expectingBytes - state.receivedBytes)
            return -1;
        int at = state.receivedBytes;
        state.receivedBytes += payloadSize;
        return at;
    }

    public static bool IsComplete(in ReassemblyState state)
        => state.buffer != null && state.receivedBytes == state.expectingBytes;

    public static byte[] Take(ref ReassemblyState state, out int length)
    {
        var frame = state.buffer;
        length = state.receivedBytes;
        Reset(ref state);
        return frame;
    }

    public static void Reset(ref ReassemblyState state)
    {
        state.buffer = null!;
        state.expectingBytes = -1;
        state.receivedBytes = -1;
    }
}
#endif
