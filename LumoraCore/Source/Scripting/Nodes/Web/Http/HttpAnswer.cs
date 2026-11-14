// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Scripting;

// Status 0 when nothing came back. ResponseHeaders one "Name: value" per line, FinalUrl is after redirects
public readonly record struct HttpAnswer(int Status, string Content, string ResponseHeaders, string FinalUrl, string Error);
