# freeman

freeman 是一款 PICO 空间音游。完成场地标定后，玩家可以随音乐移动、转身，用双手击打音符，也可以在创意工坊中制作谱面。《月光》7 级和 13+ 共用街景、花瓣和水面演出。

本仓库的 `vibelab` 分支用于 PICO Vibe Lab 的 Unity 应用提交，根目录是独立的 Android Gradle 工程。游戏数据、预编译原生库和演出资源都随应用安装，运行时无需连接电脑。对应的 [Unity 源码](https://github.com/scp020/freeman/tree/faab56037bcb2ddee79ea513fe166b438eed0390) 位于 main 分支。发布副本将版本名称设为 V1.0.1，保留正式包名与版本号 6。

| 项目 | 内容 |
| --- | --- |
| 应用名 | freeman |
| 应用包名 | `com.freeman.rhythmgame` |
| 版本 | `V1.0.1`（versionCode 6） |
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

## 本次更新

选曲和演出准备分散到多帧处理。内置歌曲使用流式音频，快速取消和重选时按顺序卸载、加载布景。手柄输入按音乐时间处理。《月光》在 XR 下保持同一双目渲染器，固定建筑裁剪距离，保留水面倒影和白树演出。

本发布工程延续上一版的手柄与透视功能、Fr 双层图标和权限范围。导出后将图标资源放到 launcher，移除 SDK 自动写入且游戏未使用的面部追踪声明。开发构建和发布构建的权限可能不同。

## 复核与提交

按照 [PICO 的 Unity 提交要求](https://developer.picoxr.com/document/distribute/pico-vibelab-requirements/) 复核。版本更新使用新的完整 40 位 Git 提交号。此分支与源码分支共用 GitHub 仓库，未满足官方关于单独建仓的字面要求。发布前需确认平台接受这种组织方式或将同一提交放入独立仓库。

第三方音乐、封面、谱面、音效、场景和 SDK 的使用遵循相应权利人的授权条款。
