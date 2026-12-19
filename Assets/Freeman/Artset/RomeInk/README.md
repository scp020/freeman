# Rome Ink

- 在 Project 选中原版 Rome Prefab，右键 **Freeman → Create Rome Ink Variant**。新变体放在本目录的 `Prefabs`，保留原 Prefab 的层级和 LOD。
- 在 Hierarchy 选中场景实例，执行 **Freeman → Rome Ink → Apply to Selection**。支持多选，可撤销。请先使用原始材质，以便工具读取各部件的法线。
- `M_RomeInk` 控制公共外观。工具将每组法线、UV 平铺、偏移和法线强度保存为 `Normals` 里的材质变体。直接拖主材质只能使用默认平面法线。
- **Light Threshold** 越高，暗部越大。**Clamp Width** 为 0 时使用硬分界。**Shadow Level** 和 **Light Level** 控制两档亮度，设为 0 和 1 可得到纯黑白。环境光很亮时可调高阈值。后处理可能给最终图像染色。
- **Outline Width** 控制描边像素宽度，**Max Extrusion** 限制世界空间沿顶点法线外扩的距离。两个 URP Renderer 使用 Render Objects 的 `FreemanRomeOutline` Pass，仅匹配此 Shader。开放边和硬法线接缝处的轮廓可能不连续。
- 材质为不透明白底。工具只保留主法线纹理，玻璃、镂空贴图也会转成实体，并在变体或所选实例上关闭 Decal Projector。灯光、阴影及环境反射参与 URP Lit 计算，金属度和光滑度由主材质统一控制。

## 只给建筑描边

月光场景的 `Part2/building` 使用 `RomeOutline` 层（24）。PC 和 Mobile 的 **Part2 Building Outline** 在不透明物体绘制后，用 `M_Part2Outline` 单独绘制背面外扩轮廓。原始纹理、材质和烘焙光照仍由各建筑自己的 Renderer 提供。新物体只需将带 Mesh Renderer 的节点设到这一层，使用自定义相机时请确保 Culling Mask 包含该层。

在 `M_Part2Outline` 中点击 **Outline Color** 打开 HDR 取色器。默认纯黑，先选颜色再调 **Intensity**。描边保持不透明，Alpha 不参与混合。启用 Bloom 时，超过阈值的亮色可以产生光晕。

**Outline Width** 默认 2 像素，**Max Extrusion** 默认 0.055 米。宽度设为 0 可隐藏描边。要完全省去绘制开销，可在对应的 Renderer 上关闭 **Part2 Building Outline**。此材质仅供额外绘制使用，请保留建筑原来的材质槽。
