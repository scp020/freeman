# freeman

freeman 是一款 PICO 空间音游。完成场地标定后，玩家可以随音乐移动、转身，用双手击打音符，也可以在创意工坊中制作谱面。《月光》7 级和 13+ 共用街景、花瓣和水面演出。

本仓库的 `vibelab` 分支用于 PICO Vibe Lab 的 Unity 应用提交，根目录是独立的 Android Gradle 工程。游戏数据、预编译原生库和演出资源都随应用安装，运行时无需连接电脑。Unity 开发工程及素材见 [freeman-code 对应提交](https://github.com/scp020/freeman-code/tree/551efa54c447ba181d4ccc8bff24771b19dfabab)。

| 项目 | 内容 |
| --- | --- |
| 应用名 | freeman |
| 应用包名 | `com.freeman.rhythmgame` |
| 版本 | `V1.0.0`（versionCode 2） |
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

## 版本更新

从对应 Unity 源码重新导出完整 Android 工程，同步更新原生库、资源及清单，保留 Fr 双层图标和距离场。按照 [PICO 提交要求](https://developer.picoxr.com/document/distribute/pico-vibelab-requirements/) 复核后，在创作者平台选择 Unity，填写 `https://github.com/scp020/freeman` 和本分支 `git rev-parse HEAD` 输出的完整提交号。

第三方音乐、封面、谱面、音效、场景和 SDK 的使用遵循相应权利人的授权条款。
