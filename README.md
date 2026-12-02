# MagicScreen 魔屏

远程控制时隐藏本地屏幕的隐私工具：开启"远程模式"后，物理显示器被 DDC/CI 关闭、断开输出，
或用**遮罩层**（纯色/自定义图片）遮盖，Windows 切换到一块 **Parsec 虚拟显示器**（自定义分辨率/刷新率），
远控软件（ToDesk、向日葵、RDP、游戏串流等）看到的就是这块虚拟屏，本地画面则始终不可见。

```
┌─────────────┐     远程模式开启后      ┌──────────────────┐
│  物理显示器  │  ← 熄屏 / 遮罩 / 断开    │  Parsec 虚拟屏    │  ← 远控软件看到这块
│  (本地)      │                        │  (1920x1080@60…) │
└─────────────┘                        └──────────────────┘
```

> **平台支持**：Windows 10/11 为主版本（本文档）；Linux（X11）实验版位于
> [`linux/`](linux/README.md)，提供 deb/tar.gz 安装包与 GitHub Actions 自动构建。

## 功能

- **虚拟屏**：基于 Parsec VDD（WHQL IddCx 驱动，设置中可一键下载安装），支持 5 组自定义分辨率预设（如 2560x1440@165）
- **两种解除方式**
  - *独占（推荐）*：物理输出直接从 Windows 拓扑中移除，显示器无信号自动待机；看不到任何本地画面
  - *扩展 + 遮蔽*：保留物理屏为扩展，再选遮蔽方式；兼容个别"新显示不点亮"的机器
- **物理屏遮蔽方式（二选一）**
  - *熄屏（DDC）*：DDC/CI 关背光（软关闭/硬关闭可选）、扩展模式周期性重申熄屏
  - *遮罩层*：物理屏原样点亮，但只显示纯色（默认纯黑，可自选颜色）或自定义图片；
    远控画面不受影响，适合 DDC 不可用或想要"看起来像在用的屏幕"的场景
- **安全机制（必读）**
  - 键盘连按**解锁键**（默认 Z 键，可自定义为任意字母/数字/F 键等）**5 次**立即退出远程模式
  - 自定义备用热键（默认 Ctrl+Alt+Shift+F12）
  - 崩溃兜底：进程异常退出后，下次启动自动还原显示拓扑并唤醒屏幕
- **托盘常驻**：开机自启、启动时最小化到托盘

## 环境要求（Windows）

- Windows 10 1903+ / Windows 11（需要 IddCx 1.4+）
- 已安装 [Parsec 虚拟显示器驱动](https://github.com/nomi-san/parsec-vdd)（设置界面可一键下载安装，需管理员授权）
- 显示器支持 DDC/CI（仅"DDC 关背光"功能需要；独占模式不依赖）

## 安装（Windows）

- **安装包**：双击 `MagicScreen-Setup-x.x.x.exe`，按用户安装到 `%LOCALAPPDATA%\Programs\MagicScreen`，
  无需管理员权限；开始菜单会出现"MagicScreen 魔屏"快捷方式，可通过"卸载 MagicScreen 魔屏"完整卸载。
- **绿色版**：直接运行 `MagicScreen.exe` 即可，配置和日志保存在程序所在目录。

## 使用

1. 运行 `MagicScreen.exe`，在设置窗口确认：
   - 分辨率 / 刷新率（远控端看到的分辨率）
   - 屏幕布局：独占 或 扩展
   - 物理屏遮蔽：熄屏（DDC）或遮罩层（纯色/图片）
   - 解除方式：解锁键、连按次数与备用热键
2. 点击 **保存并开启远程模式**，物理屏随即熄灭，远控端连上后即可看到虚拟屏。
3. 结束后在托盘图标菜单退出，或按**解锁键×N**（默认 Z×5）/ 备用热键。

> 连按判定：相邻两次按键间隔 < 2 秒（默认），累计次数达到设置值（默认 5 次）即解除；
> 解锁键与次数均可在设置中调整。解锁键在远程模式期间会被拦截，不会输入到远控画面。

## 常见问题

| 现象 | 处理 |
|---|---|
| 提示"未安装驱动 / 需要重启" | 设置里点"下载并安装驱动"，装完重启电脑 |
| 物理屏没熄但远控正常 | 显示器不支持 DDC/CI，改用**独占**布局，或改选**遮罩层** |
| 独占失败自动变扩展 | 显卡驱动不接受独占拓扑，属预期降级，不影响远控 |
| 遮罩层不显示 | 遮罩层仅在检测到虚拟屏时生效，否则自动回退 DDC 熄屏；可先用设置里的"预览遮罩"确认效果 |
| 屏幕黑屏无法恢复 | 按**解锁键×N**（默认 Z×5）或备用热键；若键盘也失灵，强制断电重启即可——下次启动会自动还原拓扑快照 |
| 远控端画面黑屏 | 检查远控软件是否选中了 ParsecVDA 显示器 |

日志：程序目录下 `MagicScreen.log`。

## 自检 / 命令行

```bat
MagicScreen.exe --selftest             :: 检测驱动、拓扑快照、DDC 支持，输出 MagicScreen.selftest.txt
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

Linux 版（Python 3 + GTK3 + xrandr/ddcutil）：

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
  DisplayTopo.cs   显示拓扑引擎（DisplayConfig API、拓扑快照）
  ParsecVdd.cs     Parsec VDD 驱动控制（SetupAPI + DeviceIoControl）
  Ddc.cs           DDC/CI 电源控制与系统唤醒
  Log.cs           日志
  app.manifest / app.ico  应用清单与图标
linux/               Linux 实验版（仅 X11）
  magicscreen/       核心包：会话状态机 / xrandr / ddcutil / 遮罩层 / 按键 / GTK 界面 / 托盘
  packaging/         deb 与 tar.gz 打包
  setup/install.sh   安装脚本（系统级 / --user / --vkms）
  tests/             单元测试（配置、xrandr、ddc 解析等）
  README.md          Linux 版说明
.github/workflows/   Linux CI（编译 + 测试 + 打包）
```

## 许可证

[MIT](LICENSE)
