// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Audio;

// program_config_element per ISO/IEC 14496-3 4.4.1.1, which elements carry which speakers when channel configuration
// is 0
// front elements run centre outwards, side front to back, back outside in. mixdown hints, coupling and data elements
// are read past
internal sealed class AacProgram
{
    private AacProgram(AacProgramElement[] front, AacProgramElement[] side, AacProgramElement[] back, int[] lfe)
    {
        Front = front;
        Side = side;
        Back = back;
        Lfe = lfe;
    }

    public AacProgramElement[] Front { get; }
    public AacProgramElement[] Side { get; }
    public AacProgramElement[] Back { get; }

    // instance tags of the low frequency elements
    public int[] Lfe { get; }

    // null when the element runs past the end. bytes align against the start of what bits reads, the
    // AudioSpecificConfig or the raw data block
    public static AacProgram? Read(ref ClipBits bits) => Parse(ref bits, true);

    public static bool Skip(ref ClipBits bits)
    {
        Parse(ref bits, false);
        return !bits.Overrun;
    }

    private static AacProgram? Parse(ref ClipBits bits, bool keep)
    {
        // instance tag, object type and sampling frequency index, the streams own config already holds them
        bits.Skip(4 + 2 + 4);
        int front = (int)bits.Read(4);
        int side = (int)bits.Read(4);
        int back = (int)bits.Read(4);
        int lfe = (int)bits.Read(2);
        int data = (int)bits.Read(3);
        int coupling = (int)bits.Read(4);
        if (bits.ReadBit())
            bits.Skip(4);
        if (bits.ReadBit())
            bits.Skip(4);
        if (bits.ReadBit())
            bits.Skip(3);
        var frontElements = Elements(ref bits, front, keep);
        var sideElements = Elements(ref bits, side, keep);
        var backElements = Elements(ref bits, back, keep);
        int[] lfeTags = keep ? new int[lfe] : System.Array.Empty<int>();
        for (int i = 0; i < lfe; i++)
        {
            int tag = (int)bits.Read(4);
            if (keep)
                lfeTags[i] = tag;
        }
        bits.Skip(4 * data);
        bits.Skip(5 * coupling);
        bits.Align();
        int comment = (int)bits.Read(8);
        bits.Skip(8 * comment);
        if (bits.Overrun || !keep)
            return null;
        return new AacProgram(frontElements!, sideElements!, backElements!, lfeTags);
    }

    private static AacProgramElement[]? Elements(ref ClipBits bits, int count, bool keep)
    {
        var elements = keep ? new AacProgramElement[count] : null;
        for (int i = 0; i < count; i++)
        {
            bool pair = bits.ReadBit();
            int tag = (int)bits.Read(4);
            if (elements != null)
                elements[i] = new AacProgramElement(pair, tag);
        }
        return elements;
    }
}
