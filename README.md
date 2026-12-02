# MagicScreen 魔屏

远程控制时隐藏本地屏幕的隐私工具：开启"远程模式"后，Windows 切换到
**Parsec 虚拟显示器**布局，远控软件（ToDesk、向日葵、RDP、游戏串流等）看到的
是虚拟屏；本地物理屏按所选方案处理——**完全断开**（无信号待机）或加
**遮罩层**（纯色 / 自定义图片覆盖），本地正在显示的内容始终不可见。

```
方案一：断开物理屏                     方案二：遮罩层
┌─────────────┐                      ┌─────────────┐
│  物理显示器  │ ← 断开（无信号）      │  物理显示器  │ ← 纯色 / 自定义图片覆盖
│  (本地)      │                      │  (本地)      │
└─────────────┘                      └─────────────┘
        ┌──────────────────┐        ┌──────────────────┐
        │  Parsec 虚拟屏    │ ← 远控  │  Parsec 虚拟屏    │ ← 远控软件看到这块
        │  (1920x1080@60…) │  软件   │  (1920x1080@60…) │
        └──────────────────┘        └──────────────────┘
```

> **平台支持**：Windows 10/11 为主版本（本文档）；Linux（X11）实验版位于
> [`linux/`](linux/README.md)，提供 deb/tar.gz 安装包与 GitHub Actions 自动构建。

## 功能

- **虚拟屏**：基于 Parsec VDD（WHQL IddCx 驱动，设置中可一键下载安装），支持 5 组自定义分辨率预设（如 2560x1440@165）
- **本地屏幕方案（二选一）**
  - *断开物理屏*：独占拓扑，物理输出全部断开（显示器无信号待机），
    只保留虚拟屏——最彻底，本地看不到任何画面
  - *遮罩层*：虚拟屏主屏 + 物理屏扩展，再整屏覆盖（物理屏保持点亮）
    - 纯色覆盖：任意颜色（默认纯黑，最像"关机"状态）
    - 自定义图片覆盖：等比铺满、透明区域垫底色，适合想让它"看起来像普通桌面"的场景
- **安全机制（必读）**
  - 键盘连按**解锁键**（默认 Z 键，可自定义为任意字母/数字/F 键等）**5 次**立即退出远程模式
  - 自定义备用热键（默认 Ctrl+Alt+Shift+F12）
  - 崩溃兜底：进程异常退出后，下次启动自动还原显示拓扑并唤醒屏幕
- **托盘常驻**：开机自启、启动时最小化到托盘

## 环境要求（Windows）

- Windows 10 1903+ / Windows 11（需要 IddCx 1.4+）
- 已安装 [Parsec 虚拟显示器驱动](https://github.com/nomi-san/parsec-vdd)（设置界面可一键下载安装，需管理员授权）

## 安装（Windows）

- **安装包**：双击 `MagicScreen-Setup-x.x.x.exe`，按用户安装到 `%LOCALAPPDATA%\Programs\MagicScreen`，
  无需管理员权限；开始菜单会出现"MagicScreen 魔屏"快捷方式，可通过"卸载 MagicScreen 魔屏"完整卸载。
- **绿色版**：直接运行 `MagicScreen.exe` 即可，配置和日志保存在程序所在目录。

## 使用

1. 运行 `MagicScreen.exe`，在设置窗口确认：
   - 分辨率 / 刷新率（远控端看到的分辨率）
   - 本地屏幕方案：断开物理屏 或 遮罩层（纯色可调色 / 自定义图片可选图、可预览）
   - 解除方式：解锁键、连按次数与备用热键
2. 点击 **保存并开启远程模式**，物理屏随即断开或被遮罩盖住，远控端连上后即可看到虚拟屏。
3. 结束后在托盘图标菜单退出，或按**解锁键×N**（默认 Z×5）/ 备用热键。

> 连按判定：相邻两次按键间隔 < 2 秒（默认），累计次数达到设置值（默认 5 次）即解除；
> 解锁键与次数均可在设置中调整。解锁键在远程模式期间会被拦截，不会输入到远控画面。

## 常见问题

| 现象 | 处理 |
|---|---|
| 提示"未安装驱动 / 需要重启" | 设置里点"下载并安装驱动"，装完重启电脑 |
| 选遮罩层但物理屏未点亮、没有遮罩 | 显示器断电/休眠或信号线未连接；状态栏会提示"物理屏未点亮"，检查后可重新开启 |
| 遮罩图片不显示 | 图片文件不存在时会回退为纯色；可先用设置里的"预览"确认效果 |
| （断开方案）物理屏又亮起 | 看门狗会自动再次断开；若连续失败会停止防护并恢复布局 |
| 屏幕无信号/全黑无法恢复 | 按**解锁键×N**（默认 Z×5）或备用热键；若键盘也失灵，强制断电重启即可——下次启动会自动还原拓扑快照 |
| 远控端画面黑屏 | 检查远控软件是否选中了 ParsecVDA 显示器 |

日志：程序目录下 `MagicScreen.log`。

## 自检 / 命令行

```bat
MagicScreen.exe --selftest             :: 检测驱动、显示拓扑与遮罩素材，输出 MagicScreen.selftest.txt
MagicScreen.exe --test=15 --exit       :: 开启远程模式 15 秒后自动停止退出（压测用）
MagicScreen.exe --overlay-preview=5    :: 本地预览遮罩层 5 秒（不改变显示拓扑，1-60 秒）
MagicScreen.exe --minimized            :: 启动并最小化到托盘
```

## 编译

无需 Visual Studio / .NET SDK，仅用 Windows 自带 .NET Framework 4.x 编译器：

```bat
build.bat
```

产出 `MagicScreen.exe`（WinForms + P/Invoke，无第三方依赖）。

Linux 版（Python 3 + GTK3 + xrandr；ddcutil 可选）：

```bash
cd linux
python3 -m unittest discover -s tests -v
bash packaging/build-deb.sh     # 产出 packaging/out/*.deb 与 tar.gz
```

CI：`.github/workflows/linux-build.yml`（ubuntu-22.04：编译检查 + 单测 + 打包并上传构件）。

## 目录结构

```
build.bat           一键编译（Windows 自带 csc.exe）
installer/          Inno Setup 安装包脚本（MagicScreen.iss + 简体中文语言文件）
dist/               安装包输出目录（不纳入 git，见 Releases）
src/
  Program.cs       入口、命令行、自检、驱动安装引导
  MainForm.cs      设置窗口
  UiKit.cs         深色主题控件
  Config.cs        配置读写（ini 风格、当前目录）
  RemoteSession.cs 远程模式状态机：启动/停止/看门狗/崩溃兜底
  ShieldOverlay.cs 物理屏遮罩层（纯色/图片，多屏全屏置顶窗口）
  DisplayTopo.cs   显示拓扑引擎（断开物理屏 / 扩展+遮罩，DisplayConfig API、拓扑快照）
  ParsecVdd.cs     Parsec VDD 驱动控制（SetupAPI + DeviceIoControl）
  Ddc.cs           DDC/CI 辅助（停止时唤醒显示器，兼容旧配置）
  Log.cs           日志
  app.manifest / app.ico  应用清单与图标
linux/               Linux 实验版（仅 X11）
  magicscreen/       核心包：会话状态机 / xrandr / 遮罩层 / 按键 / GTK 界面 / 托盘
  packaging/         deb 与 tar.gz 打包
  setup/install.sh   安装脚本（系统级 / --user / --vkms）
  tests/             单元测试（配置、xrandr、虚拟输出等）
  README.md          Linux 版说明
.github/workflows/   Linux CI（编译 + 测试 + 打包）
```

## 许可证

[MIT](LICENSE)
