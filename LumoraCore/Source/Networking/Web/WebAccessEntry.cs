// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Networking.Web;

// ForSession marks consent without durable world identity and Reason is untrusted world text - xlinka
public readonly record struct WebAccessEntry(string Host, bool Allowed, AccessScope Scope, string Shown, string Reason, string World = "", bool ForSession = false);
