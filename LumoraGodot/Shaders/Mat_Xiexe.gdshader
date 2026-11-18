shader_type spatial;
// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.
// Portions from Xiexe's Unity Shaders (XSToon), Copyright (c) 2019 Xiexe, MIT: see THIRD_PARTY_NOTICES.md.
// material hook swaps the variant shader on Culling change; uniform values live on the material and survive
render_mode blend_mix, depth_prepass_alpha, cull_back;

#include "res://Shaders/Xiexe_Core.gdshaderinc"
