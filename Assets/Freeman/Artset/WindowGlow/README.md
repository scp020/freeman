# Part2 Window Glow

`WindowGlowHDR.shader` provides a URP lit white surface with HDR emission. `M_WindowGlow_HDR.mat` currently emits white at intensity 8 and uses smoothness 0.25.

Four copied, reusable window prefabs live in `Prefabs/`. The original Rome prefabs remain unchanged. In Gekkou `Part2`, only the 88 recessed `05_07_Window` inserts emit light. The 45 hinged `04_13_Window` shutters and their copied prefab LODs use the original Rome `mi_Elevation_04_12` material.

To tune the effect, select `M_WindowGlow_HDR.mat` and adjust its HDR Emission value. Bloom needs to be active on the rendering camera through a Volume. The material remains visibly white without Bloom.

The Unity menu command `Freeman > Window Glow > Apply HDR Material To Part2` reapplies the material to the two `05_07_Window` prefab copies and matching inserts in the open Gekkou scene.
