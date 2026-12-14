// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Networking.Web;

namespace Lumora.Core.Scripting;

// Reason = closed by the script, by the server with its code and text, message too big, or connection lost
public readonly record struct SocketClosed(ScriptWebSocket? Socket, string Reason);
