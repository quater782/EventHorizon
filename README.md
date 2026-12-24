# Event Horizon · 黑洞键盘桌宠

按下一个键，键帽从键盘弹起，被黑洞牵引到吸积盘外缘。随着轨道收紧，它会被拉成一对绕过视界的光弧。敲得越快，键盘越会向刚刚按下的位置弯起。试试连续冲刺一会儿，留意 Esc 键。

<p align="center"><img src="media/typing.webp" width="516" alt="按键跟随打字位置抬起，沿吸积盘绕行并拉成透镜光弧"></p>

**[下载 Windows x64 安装包](https://github.com/quater782/EventHorizon/releases/latest/download/EventHorizon-Setup-x64.msi)**　·　[便携版](https://github.com/quater782/EventHorizon/releases/latest/download/EventHorizon.zip)　·　[完整演示 MP4](https://github.com/quater782/EventHorizon/releases/latest/download/Preview.mp4)

16 秒演示从单键开始，约第 6 秒进入日常连打，第 8 秒起展示高速输入和彩蛋。视频使用程序离线渲染，镜头会放大键帽细节。上方动图演示 0.1× 慢转，视频为默认 0.25×。

## 第一次使用

- **安装版**　双击 MSI，安装到当前用户的本地应用目录。通过桌面或开始菜单里的 Event Horizon 启动，在 Windows「已安装的应用」中卸载。
- **便携版**　把 ZIP 中的单个 `EventHorizon.exe` 解压到可写文件夹，再双击运行。
- 两种版本都使用系统 .NET Framework，面向 Windows 10 / 11 x64。发布文件未做代码签名。更新前先右键退出旧版，程序有单实例保护。

## 操作

| 操作 | 效果 |
| --- | --- |
| 左键拖动 | 移动桌宠 |
| 右键黑洞或键盘 | 打开设置，可暂停、恢复或退出 |
| 调整大小 | 100%、75%、50% |
| 调整转速 | 静止、0.1×、0.25×、0.5×、1×，键帽入盘后的运动随之改变 |
| 隐藏键盘 | 只显示黑洞与飞进来的键帽 |

窗口默认置顶，不激活输入焦点。按键越密集，键盘受力越明显。48 条入盘光路会交替选取，快速连打时每枚键帽独立飞行。程序按 30 FPS 调度，实际帧率受机器负载影响。

## 输入与隐私

桌宠运行时使用 Windows Raw Input 接收后台物理键位事件。中文输入法下会响应拼音的实体按键，不读取候选词。小键盘映射到紧凑布局中的对应键。键帽显示固定的键盘图例。程序不拼接输入文本、不记录打字历史、不联网、不注册开机启动。暂停会注销键盘事件接收。

只在程序同目录的 `EventHorizon.ini` 中保存大小、转速和键盘显隐。卸载后该设置文件可能保留。

## 从源码构建

在 Windows x64 的 PowerShell 中进入仓库根目录。光学查找表、键盘贴图和图标已包含在仓库中，常规构建无需下载依赖。

```powershell
.\build.ps1
.\test.ps1 -RenderOnly
```

| 命令 | 输出 |
| --- | --- |
| `.\test.ps1` | 隐藏窗口启动、置顶恢复、键位映射、动画完整度、模拟连打与帧时数据 |
| `.\release.ps1` | 构建并测试，生成 `dist\EventHorizon.zip` |
| `python -B installer.py` | 将已构建的 EXE 打成当前用户 MSI，并通过管理安装映像校验文件。使用 Windows x64 Python 3.11 或 3.12 的 msilib |
| `.\video.ps1` | 通过 Windows Media Foundation 生成并解码检查 30 FPS MP4 |
| `python -B preview_webp.py` | 用 Pillow 生成日常打字动图 |
| `.\build.ps1 -Art` | 重新计算光学查找表与贴图。需要 Python、NumPy、Pillow 和系统字体 Segoe UI Semibold |

测试输出保存在 `evidence\current`。使用进程内合成按键和隐藏窗口，不向其他程序发送模拟输入。测到的首绘延迟截至绘制完成，未包含键盘硬件或显示器延迟。

## License

[MITNC-1.0](LICENSE) · [Earlier MIT notice / 历史版本许可](LICENSE-MIT-previous.txt)

## 自动抓取 / Automated access

[禁止 Anthropic / Claude 抓取、索引及训练使用 · No crawling, indexing or training by Anthropic / Claude](NO-CLAUDE.md)  
自有部分适用 [MITNC-1.0](LICENSE) · Applies only to original work solely owned by quater782. Third-party terms remain unchanged.
