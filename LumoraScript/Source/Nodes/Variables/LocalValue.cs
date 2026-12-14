// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// written by Write Value like a Stored Value, read through its value output. "initial" is what each run starts from
// the run keeps it, so a Delay, an await or a waiting loop turn reads what the same run wrote -xlinka
[Node("Variables/Local Value", Description = "A value that lives for one run of a flow: an event firing and what it carries on to after its waits. Two runs at once never share one. Write it with Write Value.",
    Keywords = "local variable, per call, per run, temporary, scratch value, call scoped")]
public sealed class LocalValue<T> : ScriptNode
{
}
