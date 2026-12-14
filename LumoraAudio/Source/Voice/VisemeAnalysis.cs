// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Audio;

// windows stamped with the centre sample index so the mouth follows playback not weight arrival
// fed by Write on the audio thread or shown by Accept/Advance on the world thread, never both, they share the target array -xlinka
public sealed class VisemeAnalysis
{
    // 10.7 ms windows every 5.3 ms at 48 kHz
    // long enough to place the first two formants, short enough that the window centre the mouth is timed from stays
    // close to the newest sample
    public const int WindowSize = 512;
    public const int HopSize = WindowSize / 2;
    public const int Count = 15;

    // index order matches the Viseme enum: Silence, PP, FF, TH, DD, KK, CH, SS, NN, RR, AA, E, IH, OH, OU
    public const int Silence = 0;
    public const int PP = 1;
    public const int FF = 2;
    public const int TH = 3;
    public const int DD = 4;
    public const int KK = 5;
    public const int CH = 6;
    public const int SS = 7;
    public const int NN = 8;
    public const int RR = 9;
    public const int AA = 10;
    public const int E = 11;
    public const int IH = 12;
    public const int OH = 13;
    public const int OU = 14;

    // mean abs level of a voiced window after the capture level control hits its target of -18.5 dBFS voiced RMS,
    // decoded voice arrives at this
    // the local users own tap is before that control so TracksLevel brings it here with its own gain
    public const float VoicedLevel = 0.095f;

    // leave room above normal speech for stressed syllables
    private const float LoudnessReference = 0.140f;

    // the gate opens around -50 dBFS after the level control, ~0.0025 mean abs
    // below that the voice stream wouldnt send it so the mouth doesnt move either
    private const float SilenceFloor = 0.0025f;

    // seconds. snapping to a new vowel every frame looks like a chattering puppet
    // exact one-pole time constants so it feels the same at any frame rate
    private const float AttackSeconds = 0.015f;
    private const float ReleaseSeconds = 0.08f;

    // own voice level = power average of voiced windows within 20 dB of the running estimate, same gain range as the
    // capture level control
    private const float LevelSeconds = 1.5f;
    private const float MinTrackedLevel = 0.0001f;
    private const float MinLevelGain = 0.25f;
    private const float MaxLevelGain = 16f;
    private const int LevelWarmupWindows = 1024;

    private const float NoiseVetoSeconds = 0.25f;

    private readonly FourierTransform _fft = new(WindowSize);
    private readonly float[] _real = new float[WindowSize];
    private readonly float[] _imag = new float[WindowSize];
    private readonly float[] _ring = new float[WindowSize];
    private readonly float[] _weights = new float[Count];
    private readonly float[] _target = new float[Count];
    private int _filled;
    private int _sampleRate = 48000;
    private long _nextIndex;

    private float _levelPower;
    private int _levelWindows;
    private float _noiseSeconds;

    public VisemeAnalysis()
    {
        _weights[Silence] = 1f;
        _target[Silence] = 1f;
    }

    public VisemeFrames? Output { get; set; }

    // own voice, tapped before the suppressor and level control
    // measure against its own running level, not the fixed target, and let VoiceProbability close the mouth on steady noise
    public bool TracksLevel { get; set; }

    public float VoiceProbability { get; set; } = 1f;

    public float this[int viseme] => viseme >= 0 && viseme < Count ? _weights[viseme] : 0f;

    public void CopyTo(Span<float> destination)
    {
        int n = System.Math.Min(destination.Length, Count);
        for (int i = 0; i < n; i++)
            destination[i] = _weights[i];
    }

    public void Reset()
    {
        Restart();
        _nextIndex = 0;
        _levelPower = 0f;
        _levelWindows = 0;
        _noiseSeconds = 0f;
        for (int i = 0; i < Count; i++)
            _weights[i] = _target[i] = i == Silence ? 1f : 0f;
    }

    // drops the part-filled window only. call when audio doesn't continue the last write
    // a new talkspurt's first window must not carry the previous one's tail
    public void Restart()
    {
        Array.Clear(_ring);
        _filled = 0;
    }

    // mono or stereo, stereo gets mixed down
    public void Write(ReadOnlySpan<StereoSample> samples, int sampleRate) => Write(samples, sampleRate, _nextIndex);

    // firstIndex = index of samples[0] on the callers sample clock, so a streams ring index, each window gets stamped
    // with its centre index
    public void Write(ReadOnlySpan<StereoSample> samples, int sampleRate, long firstIndex)
    {
        if (sampleRate > 0)
            _sampleRate = sampleRate;

        for (int i = 0; i < samples.Length; i++)
        {
            _ring[_filled++] = (samples[i].left + samples[i].right) * 0.5f;
            if (_filled < WindowSize)
                continue;

            AnalyzeWindow();
            Output?.Push(firstIndex + i + 1 - WindowSize / 2, _target);

            // half-window hop, often enough not to miss a short consonant and cheap enough that the FFT is noise next
            // to the codec on the same thread
            Array.Copy(_ring, HopSize, _ring, 0, WindowSize - HopSize);
            _filled = WindowSize - HopSize;
        }
        _nextIndex = firstIndex + samples.Length;
    }

    // eases live weights toward the last analysis
    // owner calls it once a frame with that frame's delta so smoothing is in seconds, not frames
    public void Advance(float deltaSeconds)
    {
        if (!(deltaSeconds > 0f))
            return;
        float attack = 1f - MathF.Exp(-deltaSeconds / AttackSeconds);
        float release = 1f - MathF.Exp(-deltaSeconds / ReleaseSeconds);
        float level = 1f - _weights[Silence];
        float wanted = 1f - _target[Silence];
        level += (wanted - level) * (wanted > level ? attack : release);

        // the next sound comes in faster than the old one fades. both share the same mouth opening
        float sum = 0f;
        for (int i = 1; i < Count; i++)
        {
            float target = _target[i];
            float blend = target > _weights[i] ? attack : release;
            _weights[i] += (target - _weights[i]) * blend;
            sum += _weights[i];
        }
        if (sum > level)
        {
            float scale = level / sum;
            for (int i = 1; i < Count; i++)
                _weights[i] *= scale;
        }
        _weights[Silence] = 1f - MathF.Min(level, sum);
    }

    public void Accept(ReadOnlySpan<float> incoming)
    {
        if (incoming.IsEmpty || !float.IsFinite(incoming[Silence]))
        {
            AcceptSilence();
            return;
        }
        for (int i = 0; i < Count; i++)
            _target[i] = i < incoming.Length && float.IsFinite(incoming[i]) ? System.Math.Clamp(incoming[i], 0f, 1f) : 0f;
    }

    public void AcceptSilence()
    {
        for (int i = 0; i < Count; i++)
            _target[i] = i == Silence ? 1f : 0f;
    }

    private void AnalyzeWindow()
    {
        float energy = 0f;
        for (int i = 0; i < WindowSize; i++)
        {
            float w = _fft.WindowAt(i);
            float v = _ring[i] * w * w;   // squared, this path only windows once, see FourierTransform
            _real[i] = v;
            _imag[i] = 0f;
            energy += MathF.Abs(_ring[i]);
        }
        energy /= WindowSize;

        bool quiet;
        if (TracksLevel)
        {
            energy *= TrackLevel(energy);
            quiet = energy < SilenceFloor;
            if (!quiet && VoiceProbability < 0.5f)
                _noiseSeconds += HopSize / (float)_sampleRate;
            else
                _noiseSeconds = 0f;
        }
        else
        {
            quiet = energy < SilenceFloor;
        }

        if (quiet || _noiseSeconds >= NoiseVetoSeconds)
        {
            AcceptSilence();
            return;
        }

        _fft.Forward(_real, _imag);

        // band edges sit where speech divides, first formant under ~900 Hz, second from there to 2.5 kHz, fricatives
        // above 4 kHz
        float low = Band(180f, 500f);         // first formant, closed vowels
        float lowMid = Band(500f, 900f);      // first formant, open vowels
        float mid = Band(900f, 1600f);        // second formant, back vowels
        float highMid = Band(1600f, 2200f);   // second formant, mid-front vowels ih and eh
        // "ee" ~2300 Hz and "ih" ~1990 Hz second formants sit close, one 1600-2600 band reads every bloody ee as ih -xlinka
        float frontHigh = Band(2200f, 3200f); // second formant, closed front vowels ee
        float presence = Band(3200f, 4000f);  // consonant body
        float hiss = Band(4000f, 8000f);      // sibilants
        float total = low + lowMid + mid + highMid + frontHigh + presence + hiss;
        if (total < 1e-6f)
        {
            for (int i = 0; i < Count; i++)
                _target[i] = i == Silence ? 1f : 0f;
            return;
        }

        float inverse = 1f / total;
        low *= inverse; lowMid *= inverse; mid *= inverse;
        highMid *= inverse; frontHigh *= inverse; presence *= inverse; hiss *= inverse;

        Array.Clear(_target);

        // SIBILANTS AND FRICATIVES
        // nothing else in a voice puts this much energy that high, so a strong hiss band wins before any vowel check
        if (hiss > 0.34f)
        {
            // sharp narrow hiss = s, broader with body under it = sh or ch
            if (presence > hiss * 0.55f)
                _target[CH] = 1f;
            else
                _target[SS] = 1f;
        }
        else if (hiss > 0.18f)
        {
            // softer breathier ones like f, v, th
            _target[presence > 0.22f ? TH : FF] = 1f;
        }
        else
        {
            // VOWELS, by where the two formants sit relative to each other.
            //
            //   "ee" front and closed: second formant high, first low
            //   "ih" front, more open
            //   "eh" middle
            //   "ah" open: first formant high, the two close together
            //   "oh" back and rounded: both lower
            //   "oo" back and closed: everything low
            float front = highMid + frontHigh + presence * 0.5f;
            float back = low + lowMid * 0.5f;
            float openness = lowMid + mid * 0.5f;

            // second formants half of the front decides ee vs ih. band comparison not a level so a quiet ee stays ee
            if (frontHigh > 0.16f && frontHigh >= highMid * 0.9f)
                _target[E] = 1f;
            else if (front > 0.24f)
                _target[IH] = 1f;                      // ih / eh
            else if (openness > 0.33f)
                _target[AA] = 1f;
            else if (back > 0.55f)
                _target[OU] = 1f;
            else
                _target[OH] = 1f;                      // oh

            // voiced consonants share the vowel's weight
            // closed mouth, energy only at the bottom = m/b/p, a bit higher = n, mid-band hump with no hiss = r colouring
            if (back > 0.72f && hiss < 0.06f)
                _target[PP] = MathF.Min(1f, (back - 0.72f) * 3.5f);
            else if (mid > 0.30f && hiss < 0.10f)
                _target[NN] = MathF.Min(1f, (mid - 0.30f) * 2.5f);

            if (mid > 0.24f && highMid > 0.20f && hiss < 0.08f)
                _target[RR] = MathF.Min(0.6f, (mid + highMid - 0.44f) * 2f);

            // plosive burst, presence spikes and the bottom stays thin
            if (presence > 0.30f && back < 0.28f)
                _target[KK] = MathF.Min(1f, (presence - 0.30f) * 3f);
            if (lowMid > 0.34f && presence > 0.16f)
                _target[DD] = MathF.Min(0.8f, (lowMid - 0.34f) * 3f);
        }

        // adding a consonant changes the shape of a syllable, not its volume
        float loudness = MathF.Min(1f, energy / LoudnessReference);
        float sum = 0f;
        for (int i = 1; i < Count; i++)
            sum += _target[i];
        float scale = loudness / MathF.Max(1f, sum);
        for (int i = 1; i < Count; i++)
            _target[i] *= scale;
        _target[Silence] = 1f - loudness;
    }

    // gain to bring this voice to VoicedLevel, learnt only from windows the suppressor flags as voice
    // running mean while that moves faster than the 1.5 s average, then the average, so a new mic doesn't start from
    // a bad guess
    private float TrackLevel(float energy)
    {
        if (VoiceProbability >= 0.5f && energy > MinTrackedLevel)
        {
            float level = MathF.Sqrt(_levelPower);
            if (_levelWindows == 0 || (energy > level * 0.1f && energy < level * 10f))
            {
                if (_levelWindows < LevelWarmupWindows)
                    _levelWindows++;
                float blend = MathF.Max(1f / _levelWindows, 1f - MathF.Exp(-HopSize / (_sampleRate * LevelSeconds)));
                _levelPower += (energy * energy - _levelPower) * blend;
            }
        }

        if (_levelWindows == 0)
            return 1f;
        return System.Math.Clamp(VoicedLevel / MathF.Sqrt(_levelPower), MinLevelGain, MaxLevelGain);
    }

    private float Band(float fromHz, float toHz)
    {
        int first = _fft.FrequencyBin(fromHz, _sampleRate);
        int last = _fft.FrequencyBin(toHz, _sampleRate);
        if (last <= first)
            return 0f;

        float sum = 0f;
        for (int b = first; b < last; b++)
            sum += MathF.Sqrt(_real[b] * _real[b] + _imag[b] * _imag[b]);
        return sum;
    }
}
