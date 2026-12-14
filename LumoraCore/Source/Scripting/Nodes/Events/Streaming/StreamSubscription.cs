// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Scripting;

// Name and Login identify the subscriber, or recipient of a gift; Months is the total
// Plan uses Prime, 1000, 2000 or 3000; GiftedBy is empty for anonymous gifts - xlinka
public readonly record struct StreamSubscription(string Name, string Login, string Message, int Months, string Plan,
    bool Resub, bool Gifted, string GiftedBy, bool Anonymous);
