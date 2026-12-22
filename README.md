# freeman

freeman 是一款在 PICO 上使用双手柄的沉浸式音游。完成场地标定后，玩家可以随音乐移动、转身，用双手击打音符，也可以在创意工坊中制作谱面。《月光》7 级和 13+ 共用街景、花瓣和水面演出。

本仓库的 `vibelab` 分支用于 PICO Vibe Lab 的 Unity 应用提交，根目录是独立的 Android Gradle 工程。游戏数据、预编译原生库和演出资源都随应用安装，运行时无需连接电脑。对应的 [Unity 源码](https://github.com/scp020/freeman/tree/96fa0fcd7e53486ca872cf889982bf91935f9edf) 位于 main 分支。发布副本将版本名称设为 V1.0.2，版本号递增为 7，保留正式包名。

| 项目 | 内容 |
| --- | --- |
| 应用名 | freeman |
| 应用包名 | `com.freeman.rhythmgame` |
| 版本 | `V1.0.2`（versionCode 7） |
| 引擎 | Unity 6000.3.25f1，IL2CPP，ARM64 |
| Android | minSdk 29，targetSdk 36 |
| 应用模块 | `launcher` |

## 构建

在 macOS 上使用相同版本的 Unity Android Build Support，设置 `ANDROID_PLAYER` 为配套的 `PlaybackEngines/AndroidPlayer` 目录。在仓库根目录运行以下命令。

```sh
export JAVA_HOME="$ANDROID_PLAYER/OpenJDK"
export ANDROID_HOME="$ANDROID_PLAYER/SDK"
export ANDROID_SDK_ROOT="$ANDROID_HOME"
"$JAVA_HOME/bin/java" -cp "$ANDROID_PLAYER/Tools/gradle/lib/gradle-launcher-9.3.1.jar" \
  org.gradle.launcher.GradleMain --no-daemon --console=plain :launcher:assembleRelease
```

构建会直接使用 [预编译清单](.vibelab-prebuilt.json) 对应的 ARM64 动态库，日志应显示 `:unityLibrary:buildIl2Cpp SKIPPED` 和 `BUILD SUCCESSFUL`。单个 APK 输出到 `launcher/build/outputs/apk/release/`。分发签名由平台处理。

## 体验说明

使用 PICO Space Pro、PICO OS 6 和双手柄。内置曲目无需游戏账号。创意工坊导入需要自备本地音频。首次标定依赖环境透视和有效追踪。请先设置系统安全边界，预留至少 4 米 × 4 米的空地和四周安全余量。游戏网格无法检测现实障碍，追踪或透视异常时请停下。

1. 选择「开始游戏」，按引导用 A 标记三个角。相邻点和第三点到基线的距离均至少 2 米。确认场地后按 A 体验教程，或按 B 跳过。
2. 走到「正式谱」地标中心看向海报，按 A 进入。走到《月光》地标看向海报，默认 13+，向上拨摇杆可切到 7 级。按 A 开始。
3. 挥动手柄击打，按箭头方向滑击，沿轨迹保持长按。演奏时用 X 暂停或恢复，暂停页和结算页按 B 返回。选曲和章节大厅通过走入绿色出口逐级返回。

更多操作及素材来源见[对应版本的说明](https://github.com/scp020/freeman/blob/96fa0fcd7e53486ca872cf889982bf91935f9edf/README.md)。

## 本次更新

调整《月光》的道路、远景建筑和窗板显示，恢复水面细浪、岸边泡沫及水下透射，修正低头观察石阶时的双眼采样位置。移动端先初始化舞台，再加载演出。倒计时前分帧准备水面材质和白树花瓣，降低首次切换时的集中开销。Android 天空贴图改用 ASTC 6×6。与上一发布分支相比，判定和计分规则保持不变。

本发布工程延续上一版的手柄与透视功能、Fr 双层图标和权限范围。导出后将图标资源放到 launcher，移除 SDK 自动写入且游戏未使用的面部追踪声明。开发构建和发布构建的权限可能不同。

## 复核与提交

按照 [PICO 的 Unity 提交要求](https://developer.picoxr.com/document/distribute/pico-vibelab-requirements/) 复核。版本更新使用新的完整 40 位 Git 提交号。此分支与源码分支共用 GitHub 仓库，未满足官方关于单独建仓的字面要求。发布前需确认平台接受这种组织方式或将同一提交放入独立仓库。

第三方音乐、封面、谱面、音效、场景和 SDK 的使用遵循相应权利人的授权条款。
