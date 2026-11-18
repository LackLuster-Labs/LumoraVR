shader_type spatial;
// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.
// Portions from Unity's built-in Standard shader, Copyright (c) 2016 Unity Technologies, MIT: see THIRD_PARTY_NOTICES.md.
// writes no ALPHA: stays in the opaque pass with a real depth write
// material hook swaps the variant shader on Culling change; uniform values live on the material and survive
render_mode blend_mix, cull_back;

#include "res://Shaders/PBS_Specular_Core.gdshaderinc"
