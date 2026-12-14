// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Audio;

// where every sample of one track lies and its size, over the movies own tables and every fragment after
// offsets kept per run not per sample, a runs samples, a chunk, a fragment run or RunStride of either, are back to
// back so a samples offset = run offset + sizes before it
// 4 bytes a sample plus a few a run, an hour of 44.1 kHz AAC is about 0.7 MB -xlinka
internal sealed class Mp4SampleTable
{
    public const int RunStride = 64;

    private readonly int[] _sizes;
    private readonly int[] _runSamples;
    private readonly long[] _runOffsets;

    public Mp4SampleTable(int[] sizes, int count, int[] runSamples, long[] runOffsets, int runs, int maxSize)
    {
        _sizes = sizes.Length == count ? sizes : sizes[..count];
        _runSamples = runSamples.Length == runs ? runSamples : runSamples[..runs];
        _runOffsets = runOffsets.Length == runs ? runOffsets : runOffsets[..runs];
        MaxSize = maxSize;
    }

    public int Count => _sizes.Length;

    public int MaxSize { get; }

    public int Size(long sample) => _sizes[sample];

    public long Offset(long sample)
    {
        int low = 0, high = _runSamples.Length - 1;
        while (low < high)
        {
            int mid = (low + high + 1) >> 1;
            if (_runSamples[mid] <= sample)
                low = mid;
            else
                high = mid - 1;
        }
        long offset = _runOffsets[low];
        for (int s = _runSamples[low]; s < sample; s++)
            offset += _sizes[s];
        return offset;
    }
}
