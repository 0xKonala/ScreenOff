# 息屏小助手 (ScreenOff)

> A lightweight Windows 11 laptop screen-off tray utility that switches to a dynamic virtual display to power off the physical panel without triggering S0 Modern Standby.

![Platform](https://img.shields.io/badge/Platform-Windows%2011%20x64-0078D6?logo=windows11)
![Runtime](https://img.shields.io/badge/.NET%20Framework-4.x%20(Built--in)-512BD4)
![Size](https://img.shields.io/badge/Binary-~85%20KB-success)
![License](https://img.shields.io/badge/License-MIT-blue.svg)
[![Release](https://img.shields.io/github/v/release/ProjetNice/ScreenOff)](https://github.com/ProjetNice/ScreenOff/releases/latest)

专为 **Windows 11 现代待机（S0）笔记本** 打造的轻量级系统托盘息屏工具。适合长时间运行 **AI 训练、模型推理、编译或自动化脚本** 时彻底关闭物理屏幕，同时保持系统 100% 在线不休眠，并且**晃动鼠标/触控板不会误亮屏，仅按下键盘任意键才会恢复显示**。

---

## 为什么需要 ScreenOff？

在启用了 **S0 低电量待机（Modern Standby）** 的 Windows 11 笔记本上，常规的“关闭显示器”工具通常直接发送 `SC_MONITORPOWER` 消息。一旦所有显示器都被关闭，Windows 内核会强制切入现代待机（可以在系统事件日志中看到 `Microsoft-Windows-Kernel-Power` 的 **Event 506: `Reason: SC_MONITORPOWER`**），从而导致后台 AI 任务被限频甚至挂起。

`ScreenOff` 通过 **动态虚拟副屏切换** 从根源解决这一痛点：

- **关屏绝不休眠**：触发熄屏时动态挂载一块虚拟显示器，并将系统输出切换到**仅虚拟屏**；笔记本原生物理屏立即断电熄灭，同时系统始终保留活跃输出并持有电源保活请求，彻底避开 S0 现代待机。
- **平时零干扰**：虚拟屏仅在熄屏期间动态挂载，恢复亮屏时立即拔出，平时使用电脑鼠标绝不会跑偏到“空气副屏”。
- **动鼠标不影响、仅键盘亮屏**：熄屏期间原生屏已从显示拓扑中停用，晃动或误碰鼠标/触控板**不会点亮原生屏幕**，底层鼠标钩子还会屏蔽误点击；只有按下键盘**任意键**才会瞬间恢复显示，并默认吞掉唤醒首键，避免把空格或字符误输入到终端。
- **自带防黑屏死锁保险**：Parsec VDD 内置约 1 秒心跳看门狗；即使程序异常崩溃或被强行结束，虚拟显示器也会自动拔出并立即还原原生屏幕。
- **单文件、零外部依赖**：使用 Windows 自带 `.NET Framework 4.x` 编译器（`csc.exe`）编译，最终产物为单个约 85 KB 的原生 x64 GUI 程序。

---

## 核心特性

- 常驻系统托盘：**左键单击托盘图标**或按下**自定义全局快捷键**（默认 `Ctrl + Alt + O`）即可熄屏
- **虚拟副屏防休眠模式**（默认推荐）：动态热插拔微软 WHQL 签名的 Parsec 虚拟显示器 + Windows CCD `SetDisplayConfig` 切换
- **传统黑幕防误触模式**（可选）：未安装驱动或需要时，可在右键菜单切换回 `SC_MONITORPOWER` + 全屏纯黑无焦点遮罩 + 自动复熄模式
- **S0 电源保活守卫**：熄屏期间自动申请 `PowerRequestDisplayRequired` / `PowerRequestSystemRequired` / `PowerRequestExecutionRequired` 与 `SetThreadExecutionState`
- **智能按键处理**：支持松手防误唤醒（等待鼠标/快捷键松开 + 可调延迟）、仅物理键盘任意键唤醒、默认吞掉唤醒首键（保留 `Ctrl + Alt + Del` 系统安全键）
- **便捷配置**：GUI 录制自定义快捷键（含冲突检测）、开关开机自启动（`HKCU\...\Run`）、配置持久化至 `%AppData%\ScreenOff\config.json`

---

## 工作原理

```mermaid
flowchart LR
    A[Idle 待机托盘] -->|单击图标 / Ctrl+Alt+O| B[Arming 等待松手与稳定延迟]
    B --> C[捕获当前显示拓扑快照]
    C --> D[动态挂载 Parsec 虚拟显示器]
    D --> E[CCD SetDisplayConfig 仅虚拟屏输出]
    E --> F[原生屏断电熄灭 + PowerGuard 保活\n鼠标钩子拦截误触 / 心跳保活 80ms]
    F -->|按下键盘任意键| G[恢复原始显示拓扑并拔出虚拟屏]
    F -->|锁屏 / 会话切换 / 进程退出| G
    G --> A
```

---

## 快速开始

### 方式一：下载预编译版本（推荐）

1. 前往 [Releases](https://github.com/ProjetNice/ScreenOff/releases/latest) 下载 `ScreenOff-v1.0.0-win-x64.zip` 并解压到任意目录。
2. 双击运行 `ScreenOff.exe`，右下角系统托盘会出现深色显示器新月图标。
3. **首次使用虚拟副屏模式**：单击托盘图标或按 `Ctrl + Alt + O`，若尚未安装驱动，会弹窗提示是否一键安装微软 WHQL 认证的官方 Parsec 虚拟显示器驱动（`parsec-vdd-0.45.0.0.exe`，约 500 KB，自动校验数字签名），点击“是”并在 UAC 弹窗中确认即可。
   - 也可以随时右键托盘图标选择 **“一键安装虚拟显示器驱动...”**，或在终端执行：
     ```powershell
     powershell -ExecutionPolicy Bypass -File .\install-vdd.ps1
     ```

### 方式二：从源码编译（零外部依赖）

只需要 Windows 10/11 系统自带的 PowerShell 与 `.NET Framework 4.x`（`csc.exe`）：

```powershell
git clone https://github.com/ProjetNice/ScreenOff.git
cd ScreenOff
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

编译完成后会在项目根目录生成单文件 `ScreenOff.exe`（同时自动生成多尺寸 `assets\app.ico`）。

---

## 使用说明

### 快捷操作

| 操作 | 效果 |
| :--- | :--- |
| 左键单击托盘图标 | 立即触发熄屏 |
| `Ctrl + Alt + O`（可自定义） | 全局快捷键触发熄屏 |
| 熄屏时移动/点击鼠标或触控板 | 不亮屏、不误触桌面窗口 |
| 熄屏时按下键盘任意键 | 瞬间恢复原生屏幕（默认吞掉唤醒首键） |

### 托盘右键菜单

| 菜单项 | 说明 |
| :--- | :--- |
| **立即熄屏 (`Ctrl + Alt + O`)** | 触发熄屏 |
| 虚拟副屏模式（不休眠、推荐） | 开启/关闭动态虚拟副屏切换模式 |
| 防休眠保活（保护 AI 运行） | 熄屏期间持有系统防休眠电源请求 |
| 仅键盘唤醒（屏蔽鼠标误触） | 安装低级鼠标钩子拦截误点击/移动 |
| 虚拟显示器驱动状态 / 一键安装 | 实时检查或安装 Parsec VDD 驱动 |
| 快捷键与设置... | 录制自定义快捷键、吞首键开关、触发延迟（200–3000 ms）、开机自启 |
| 开机自启动 | 同步当前用户注册表 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` |
| 退出 | 安全还原显示拓扑、卸载钩子并释放所有电源请求 |

> **配置文件路径**：`%AppData%\ScreenOff\config.json`

---

## 安全性与常见问题（FAQ）

<details>
<summary><b>1. 会不会卡死在黑屏恢复不了？</b></summary>

有多重兜底保护：
- **看门狗自动卸载**：`ScreenOff` 通过独立后台线程每 80ms 向 Parsec VDD 发送心跳；一旦程序崩溃或被任务管理器结束，驱动会在约 1 秒内自动拔出虚拟显示器并瞬间恢复原生屏幕。
- **系统事件还原**：监听 `SessionSwitch`（锁屏/切换用户）与 `PowerModes.Suspend`，自动恢复原始显示拓扑。
- **安全键直通**：`Ctrl + Alt + Del` 会直接放行并触发清理还原。
</details>

<details>
<summary><b>2. 为什么平时使用鼠标不会跑偏到虚拟屏？</b></summary>

虚拟显示器采用动态热插拔机制，只有在进入熄屏状态时才会被挂载；一旦唤醒亮屏，虚拟显示器立即被卸载。
</details>

<details>
<summary><b>3. 需要安装 Python、Node.js 或 .NET Desktop Runtime 吗？</b></summary>

不需要。项目使用 Windows 内置的 `.NET Framework 4.x` 编译为原生独立 `ScreenOff.exe`，解压即用，也不需要长期管理员权限（仅首次安装 Parsec WHQL 签名驱动时会弹一次 UAC 确认）。
</details>

<details>
<summary><b>4. 如何彻底卸载？</b></summary>

1. 右键托盘图标取消勾选“开机自启动”，然后点击“退出”。
2. 删除 `ScreenOff` 文件夹及 `%AppData%\ScreenOff` 配置目录。
3. 如不再需要虚拟显示器驱动，可在 Windows“已安装的应用”或“设备管理器 → 显示适配器”中卸载 **Parsec Virtual Display Adapter**。
</details>

---

## 项目结构

```text
ScreenOff/
├── assets/
│   └── app.ico                   # 程序化生成的多尺寸托盘图标
├── src/
│   ├── NativeMethods.cs          # Win32 P/Invoke（CCD / SetupAPI / 电源请求 / 钩子 / DPI）
│   ├── VirtualDisplayManager.cs  # Parsec VDD IOCTL 热插拔与 80ms 心跳看门狗
│   ├── DisplayTopologyManager.cs # QueryDisplayConfig / SetDisplayConfig 拓扑快照与恢复
│   ├── PowerGuard.cs             # S0 现代待机防休眠与 DisplayRequired 保活守卫
│   ├── BlackCurtainForm.cs       # 传统模式下全屏纯黑无焦点防眩光遮罩
│   ├── ScreenOffController.cs    # 核心状态机、低级键鼠钩子与安全兜底
│   ├── AppConfig.cs              # JSON 配置持久化与开机自启注册表同步
│   ├── HotkeySettingsForm.cs     # 中文快捷键录制与设置窗口
│   ├── TrayApplicationContext.cs # 单实例托盘交互与驱动安装引导
│   └── Program.cs                # 程序入口、DPI 感知与 --self-test 自检
├── build.ps1                     # 零依赖图标生成 + csc.exe 一键编译脚本
├── install-vdd.ps1               # Parsec WHQL 驱动下载、签名校验与静默安装脚本
├── LICENSE                       # MIT License
└── README.md
```

---

## 自动化自检

`ScreenOff.exe` 内置 10 项底层能力自检（涵盖结构体对齐、配置读写、`PowerGuard` 保活、全局热键、低级键鼠钩子、电源通知、遮罩初始化、CCD 拓扑快照与虚拟屏驱动探测）：

```powershell
.\ScreenOff.exe --self-test "$env:TEMP\screenoff_selftest.txt"
Get-Content "$env:TEMP\screenoff_selftest.txt"
```

---

## 致谢与协议

- 感谢 [Parsec](https://parsec.app/) 提供官方 WHQL 签名的 Virtual Display Driver（VDD）。
- 感谢 [nomi-san/parsec-vdd](https://github.com/nomi-san/parsec-vdd) 开源整理的 Parsec VDD IOCTL 接口规范文档。
- 本项目源代码基于 [MIT License](LICENSE) 开源发布。
