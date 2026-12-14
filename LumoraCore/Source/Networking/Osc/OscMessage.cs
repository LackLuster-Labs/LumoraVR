// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text;

namespace Lumora.Core.Networking.Osc;

// immutable, one decoded message goes to many readers on the world thread
public sealed class OscMessage : OscPacket
{
    public const int MaxArguments = 256;

    // past what any readout shows, a message can carry 256 args and a string of nearly 64 KB
    private const int MaxTextLength = 512;

    private readonly OscArgument[] _arguments;

    public string Address { get; }

    public IReadOnlyList<OscArgument> Arguments => _arguments;

    public int Count => _arguments.Length;

    public OscMessage(string address, params OscArgument[] arguments)
    {
        if (!OscAddress.IsValid(address))
            throw new ArgumentException("not a usable OSC address", nameof(address));
        if (arguments.Length > MaxArguments)
            throw new ArgumentException($"more than {MaxArguments} arguments", nameof(arguments));
        Address = address;
        _arguments = arguments;
    }

    public override byte[] ToBytes()
    {
        var writer = new OscWriter();
        writer.Write(this);
        return writer.ToArray();
    }

    public override void CollectMessages(List<OscMessage> into) => into.Add(this);

    // the path then each argument, /RightEyeY 0.25
    public override string ToString()
    {
        var text = new StringBuilder(Address);
        foreach (var argument in _arguments)
        {
            if (text.Length >= MaxTextLength)
                return text.Append(" ...").ToString();
            text.Append(' ').Append(argument.ToString());
        }
        return text.ToString();
    }
}
