# Event Horizon · Apple Silicon

适用于 M 系列芯片、macOS 14 或更高版本。

1. 解压 ZIP，把 Event Horizon.app 拖到「应用程序」，再双击打开。
2. 在「系统设置 → 隐私与安全性 → 输入监控」允许 Event Horizon。不开权限仍可看黑洞。授权后若按键尚未响应，通过菜单栏 ◉ 退出再打开。
3. 拖动黑洞移动，右键或点菜单栏 ◉ 调整大小、转速、显示键盘，暂停或退出。

程序只使用按键位置驱动动画，不保存文字和按键历史，不联网，不自动开机启动。
这是本地临时签名的版本，未经 Apple 公证，系统可能阻止首次启动。请先核实来源。

## Build

Run `bash mac/build.sh` on an Apple Silicon Mac with Xcode command line tools and .NET 10 SDK. The resulting application includes the native renderer. No .NET installation is needed on the destination Mac.
