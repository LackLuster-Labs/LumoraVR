// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core;

// what an account holds of a listing. Unknown = the service hasn't said yet or can't be reached, nobody gets
// refused or taken out on an Unknown
public enum MarketHold
{
    Unknown,
    None,
    Own,
    // a live trial, a run out one reads None
    Trial,
}
