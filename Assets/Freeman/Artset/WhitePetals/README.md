# White Petals

将 `WhitePetals_Baked.prefab` 拖入场景或演出 Prefab 的 Effects 节点即可播放。原点位于盒子底面中心，可放在水面或地面高度。默认 320 片，12 秒循环，20 Hz 采样，缓存约 1.18 MiB。原版 `WhitePetals.prefab` 仍使用实时模拟。两者共用双面黑边材质和一个动态网格。

## 烘焙与预览

1. 在场景或 Prefab 编辑模式选中 White Petals。取消 **Use Baked** 可实时调试。**Volume** 为局部空间范围，**Wind** 为局部风速，**Gust** 控制阵风，**Spin** 控制翻转。正面和侧面阻力 **Face Drag**、**Edge Drag** 的差异越大，翻转时速度变化越明显。
2. 在 **轨迹烘焙** 设置时长和采样率，点击 **烘焙并绑定…**，在 Assets 下保存 .bytes 文件。缓存可供多个实例共用，覆盖同一路径会影响全部引用。**解除绑定** 会保留文件。
3. 拖动 **预览（秒）** 查看姿态。**Loop** 开启时，各片错开起点并在接缝处独立缩放淡出和淡入。关闭后按原始模拟的顺序播放，到末帧停止。手动时间与自动播放共用此设置。
4. 烘焙以 60 Hz 积分，记录每片的位置与旋转，每片每帧 16 字节。播放时插值并更新网格，跳过受力计算。烘焙读取当前参数，不采集 Animation 里的风场变化。修改风力、阻力、重力、旋转或范围后请重新烘焙。缓存缺失、Count 或 Seed 不符时自动回到实时模拟，实时模式无法按绝对时间定位。
5. **Lengths**、**Density**、LOD、材质和发射器 Transform 可在烘焙后调整。**Speed** 控制自动播放，设为 0 可暂停。材质 `M_WhitePetals` 的 **Black Outline (pixels)** 默认 1.4，设为 0 关闭。两档轮廓均有黑边，无碰撞或实时阴影。

## 谱面时间

要在 Animation 窗口对齐，勾选 **Manual Time**，给 **Playback Time** 打线性关键帧，例如第 0 秒填 0、第 120 秒填 120。使用脚本驱动时，在初始化阶段获取一次接口，随后每帧传入谱面秒数。手动时间不乘 Speed，允许倒拖和跳转。此 Prefab 不自动绑定谱面时钟。

```csharp
// 初始化
Freeman.IWhitePetals petals = effectObject.GetComponent<Freeman.IWhitePetals>();
petals.SetLOD(true, headCamera.transform);

// 每次更新谱面时间
if (petals.BakedDuration > 0) petals.SetTime(songSeconds);

// 需要切回自动播放时调用一次
petals.ResumePlayback();
```

编辑器脚本可用 `Freeman.Editor.WhitePetalsEditor.BakeAndBind(fx, "Assets/Petals.bytes")`，其中 fx 为 WhitePetals 组件。单独调用 `fx.Bake()` 返回二进制数据。单个缓存上限 128 MiB。

## 距离 LOD

**LOD Target** 建议指定 XR 头部中心相机，左右眼共享同一份网格。留空时使用 Camera.main，找不到相机时全部使用近景。每片按世界空间距离选择轮廓。

| 默认距离 | 网格 | 数量 |
| --- | --- | --- |
| 0–5 m | 每片 14 个三角形 | 由 Density 控制 |
| 5–18 m | 每片 6 个三角形 | 逐渐缩减至 Far Density，默认约 45% |
| ≥18 m | 不提交三角形 | 整盒超出范围时跳过烘焙采样 |

**Near Distance** 与 **Cull Distance** 可改，建议剔除距离大于近景距离。远景保留的花瓣由固定序号决定，移近时恢复。可用 NearCount 和 FarCount 读取实际提交的花瓣数量。实时模式在远处仍会积分，以便回到可见范围时保持运动连续。

## 原生粒子发射器

将 `WhitePetals_Emitter.prefab` 放在树冠或目标区域上方约 4–5 米。原点是发射盒中心。默认使用世界空间，移动发射器时已飞出的花瓣继续沿原轨迹飘落。粒子出生时逐渐展开，生命末段缩小消失。

- **Emission → Rate over Time** 默认每秒 55 片，**Max Particles** 上限 400。要做单次爆发，把持续发射率设为 0，在 **Bursts** 添加时间和数量，或在谱面事件里调用 `particleSystem.Emit(48)`。只播一次可关闭 **Looping**。
- **Shape → Scale** 控制发射范围。默认 Box 绕 X 轴旋转 90°，本地 X、Y 对应水平宽度和深度，Z 对应厚度。默认覆盖 6 × 5 米。
- **Rotation over Lifetime** 控制三轴旋转。**Petal Air Drag** 使用 Burst 粒子作业，依据花瓣实际朝向计算风阻。**Wind**、**Gust** 可打关键帧。保持 **Simulation Space** 和 **Renderer → Render Alignment** 为 World，以便姿态和受力一致。
- 与前两版共用 `M_WhitePetals`。描边使用网格顶点 Alpha，建议保持粒子颜色 Alpha 为 1，用 **Size over Lifetime** 控制出现和消失。
- 默认在视野外暂停。需要持续模拟时可将 **Culling Mode** 设为 Always Simulate。发射器使用实时粒子，不读取烘焙缓存，也没有逐片距离 LOD 或按绝对时间倒拖的功能。

## 纯原生发射器

`WhitePetals_EmitterNative.prefab` 仅使用 Particle System 和 Renderer。把根节点放在地面高度，发射盒中心默认抬高 5.65 米，使用局部坐标，移动时已发射的花瓣一起移动。默认预热、循环，每秒发射 46 片，上限 320 片。通过 Shape 调整范围，Velocity over Lifetime 控制风向与下落速度，Noise 调扰动，Rotation over Lifetime 调翻转。与其他版本共享花瓣网格和黑边材质。需要姿态相关的阻力时选用带 Petal Air Drag 的 WhitePetals_Emitter，按谱面绝对时间播放时选用 WhitePetals_Baked。

## 带风阻的预热快照与 Animation Event

`WhitePetals_Emitter.prefab` 上的 **Petal Prewarm** 已绑定 `WhitePetals_Prewarm.asset`，默认预热 6 秒。保持原生 **Prewarm** 关闭。点击 **烘焙预热并绑定…** 可另存或更新快照。烘焙在独立场景按 60 Hz 模拟发射和 Petal Air Drag，使用当前参数。修改发射率、Shape、重力、风阻或生命周期后请重新烘焙。覆盖同一个快照会影响所有引用它的实例。

选择场景里的发射器，点击 **Load Prewarm · 载入预热** 可以立即检查分布。需要启用时自动载入可勾选 **Load On Enable**。由脚本直接调用时使用 `emitter.GetComponent<Freeman.PetalPrewarm>().LoadPrewarm();`。再次载入会替换全部在场粒子，随后恢复实时模拟。

### 单次喷发的起始秒数

月光场景的五个 `WhitePetals_Burst` 实例共用 `Gekkou_Burst_2s.asset`。运行时启用和调用 `Replay()` 都会从第 2 秒接着播放。原始 Prefab 单独绑定 `WhitePetals_Burst_2s.asset`，默认关闭 **Load On Enable**，从头喷发。

在场景实例的 **Petal Prewarm** 中改 **Bake Seconds**，点击 **烘焙预热并绑定…**，再用 **Load Prewarm · 载入预热** 检查。覆盖共享快照会同步改变五棵树的起始状态。需要单独调整时另存快照。修改发射器朝向、初速、重力或风阻后请重新烘焙。保持 **Custom Data** 关闭，脚本使用 Custom1 保存每片花瓣的初速权重。

动画事件沿用 `LoadPrewarm`，组名为 `Burst`。如需仅由事件启动，同时关闭 **Play On Awake** 和 **Load On Enable**。

### 在月光演出中打点

1. 打开 `GekkouPerformance.prefab`，将发射器放在 `Effects` 下。若希望第一次事件前没有花瓣，关闭该实例的 **Play On Awake** 和 **Load On Enable**，保持 GameObject 启用。
2. 在 **Petal Prewarm → Group** 填入可选组名，例如 `Left`。组名区分大小写。根节点已有 **Petal Events**。
3. 在 Animation 窗口打开 `GekkouTimeline`，移动播放头，点 **Add Event**，Function 选择 `LoadPrewarm`，String 填 `Left`。String 留空会触发所有子发射器。普通 Animator 和游戏谱面时钟均支持。
4. 在 Play 模式检查触发效果。游戏从一个时间跳到另一个时间时，每组只恢复最近一个有效事件。退回首个事件之前会清空该组。重复采样同一时间不会重新载入。Animation 窗口拖动播放头不保证派发事件。

快照保留载入瞬间的位置、速度、旋转、大小、颜色、寿命和粒子种子。它不记录整段运动历史。需要任意时间精确重现请使用 `WhitePetals_Baked`。纯原生 `WhitePetals_EmitterNative` 保持独立。

## 转场背景花瓣

把对应材质拖到花瓣的 Renderer → Material。两款均关闭深度写入，保留白色和黑色描边，用 **Transition Opacity**（`_Opacity`）调节整层淡入淡出。花瓣在远平面深度参与测试，已有不透明物件会挡住它们。Note 的透明区域仍可透出背景。

- **M_WhitePetals_Transition** 使用 Background 队列 1000，适合纯色清屏的相机。URP 后画的天空盒会覆盖它。
- **M_WhitePetals_Transition_Skybox** 使用队列 2501，适用于月光场景的天空盒相机。在天空盒后、Note 前绘制。
