// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Scripting;

// Strength = dB the onset cleared the threshold by. Bpm = the analysers tempo at the time, 0 when it has none yet
// Confidence is the detectors 0..1 confidence in its tempo, not an onset probability -xlinka
public readonly record struct AudioBeat(float Strength, float Bpm, float Confidence = 0f);
