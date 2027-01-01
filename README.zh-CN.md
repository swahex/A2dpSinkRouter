# A2DP Sink Router

[English](README.md) | 简体中文

将手机的蓝牙音频串流到 Windows，并通过任意耳机、音箱或 USB DAC 播放。

应用绕过 Windows 内置的 **侦听此设备**，改用独立的 WASAPI 路由，以降低本地转发延迟，无需虚拟声卡或其他额外工具。

**[Microsoft Store](https://apps.microsoft.com/detail/9nh7kcmvkcv3)** · **[绿色版 ZIP（GitHub Releases）](https://github.com/swahex/A2dpSinkRouter/releases/latest)**

> 绿色版使用 `0.x` 版本号，Microsoft Store 版本使用 `1.x`。两者基于同一份代码构建，仅在打包与更新方式上有所不同。

![A2DP Sink Router](images/main-window.png)

## 功能特性

- **一键连接与路由**：自动连接已配对的手机（遇到瞬态蓝牙错误或超时最多重试 4 次）、匹配对应的 A2DP 输入并开始路由。需要手动处理蓝牙连接时，仍可使用手动连接/重连、断开及设备选择控件。
- **直接选择输出设备**：将音频直接路由到指定的耳机、音箱或 DAC，不改动 Windows 默认播放设备，并按手机分别记住路由配置。
- **可调低延迟缓冲**：支持 5–100 ms 预缓冲调节（默认 25 ms）、时钟漂移补偿及可选的 WASAPI 独占模式。
- **规范的暂停处理**：自动检测手机暂停播放并重置缓冲，避免将正常暂停误计为音频欠载。
- **日常功能**：独立路由音量与静音、活动日志、亮/暗主题、中英文界面、系统托盘支持及可选的更新检查。

## 为什么不直接用“侦听此设备”？

Windows 内置的 **侦听此设备** 由系统自动管理缓冲，不提供延迟或缓冲调节选项，实际使用中常有明显延迟。A2DP Sink Router 直接通过 WASAPI 采集 A2DP 输入并输出到指定播放设备，在一个窗口内即可调节缓冲、补偿时钟漂移并按手机记住路由。

## 系统要求

- Windows 10 2004（build 19041）或更高版本，x64
- 具备可用的电脑蓝牙功能，且手机已在 Windows 设置中完成配对
- [.NET 10 Desktop Runtime x64](https://dotnet.microsoft.com/download/dotnet/10.0) —— 仅依赖框架版 ZIP 需要安装（商店版与自包含 ZIP 已内置）

## 快速开始

1. 从 Microsoft Store 安装，或将绿色版 ZIP 解压到任意文件夹。
2. 选择手机和目标输出设备。
3. 点击 **连接并开始路由**（若已连接则显示为 **开始路由**），然后在手机上播放音频。
4. 再次点击同一按钮可取消或停止。停止路由会保留蓝牙连接；从托盘退出会释放全部连接。

### 使用提示

- **声音断续或卡顿？** 停止路由，适当提高预缓冲（可先尝试 `40 ms`）后重新开始。较低的数值可减少本地缓冲等待，但对蓝牙抖动的容忍度更低。
- **出现回声或双声？** 关闭手机录音输入上的 Windows **侦听此设备** 选项（应用检测到该项开启时也会提醒）。
- **设置与日志**：可通过 **偏好 → 打开数据目录** 查看（绿色版位于 `%LOCALAPPDATA%\A2dpSinkRouter`，商店版位于应用包的 `LocalCache` 目录）。两个版本共用单实例锁，启动另一个版本前请先从托盘退出当前版本。
- **更新与隐私**：可在 **偏好 → 启动时检查更新** 中开关自动更新检查，详情见 [PRIVACY.md](PRIVACY.md)。

## 从源码构建

需要 Windows 与 .NET 10 SDK：

```powershell
.\tools\Build.ps1                  # 依赖框架构建 -> artifacts/win-x64/
.\tools\Build.ps1 -SelfContained   # 自包含构建
.\tools\Build.ps1 -CheckAudioCore  # 运行离线音频、蓝牙与策略检查
.\tools\Package.ps1                # 构建、检查并打包两种绿色版 ZIP
```


## 反馈与许可

缺陷报告与使用问题请提交至 [GitHub Issues](https://github.com/swahex/A2dpSinkRouter/issues)（公开发布日志前请先删除其中的设备名称和 ID）。安全问题请参见 [SECURITY.md](SECURITY.md)。

本项目基于 [MIT 许可](LICENSE) 发布。另见 [CHANGELOG.md](CHANGELOG.md)、[PRIVACY.md](PRIVACY.md) 与 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。
