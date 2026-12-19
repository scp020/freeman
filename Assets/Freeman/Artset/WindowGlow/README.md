# Part2 Window Glow

`WindowGlowHDR.shader` provides a URP lit white surface with HDR emission. `M_WindowGlow_HDR.mat` currently emits white at intensity 8 and uses smoothness 0.25.

Four copied, reusable window prefabs live in `Prefabs/`. The original Rome prefabs remain unchanged. The Gekkou `Part2` scene assigns the glow material to 133 window LOD renderers.

To tune the effect, select `M_WindowGlow_HDR.mat` and adjust its HDR Emission value. Bloom needs to be active on the rendering camera through a Volume. The material remains visibly white without Bloom.

The Unity menu command `Freeman > Window Glow > Apply HDR Material To Part2` reapplies the material to the copied prefabs and matching window renderers in the open Gekkou scene.
