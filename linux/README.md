# MagicScreen 魔屏 — Linux 版（实验）

远程控制时熄屏防窥工具的 Linux 实现，仅支持 **X11** 会话。

> 状态：0.1.0 初版。当前仓库中没有 Linux 实机环境，构建与静态检查由
> GitHub Actions 完成（编译、单元测试、deb/tar.gz 打包）；
> 显示与按键的实际行为请在你的机器上用 `magicscreen --selftest` 与“测试 15 秒”验证。

## 功能

- **扩展 + DDC 熄屏（推荐）**：启用 VKMS/dummy 虚拟输出作为远程画面主屏，
  物理屏通过 DDC/CI 关闭（VCP `0xD6`）；未检测到虚拟输出时退化为仅 DDC 熄屏。
- **独占虚拟屏（实验）**：关闭所有物理输出，仅虚拟屏工作。
- **解锁**：连按解锁键 N 次（默认 `Z` × 5，间隔上限 2 秒），或按备用热键
  （默认 `Ctrl+Alt+Shift+F12`）立即解除。防护期间解锁键被全局拦截，不输入到远控画面。
- 托盘 + GTK 设置窗，开机自启，崩溃恢复（布局快照 `topology.snapshot`）。
- 配置文件与 Windows 版 `MagicScreen.ini` 键名兼容
  （位于 `~/.config/magicscreen/magicscreen.ini`）。

## 安装

依赖（Debian/Ubuntu 系）：

```bash
sudo apt install python3-gi gir1.2-gtk-3.0 python3-xlib x11-xserver-utils ddcutil
sudo apt install gir1.2-ayatanaappindicator3-0.1   # 可选：托盘（否则回退 Gtk.StatusIcon）
```

安装 deb：

```bash
sudo dpkg -i magicscreen_0.1.0_all.deb
sudo apt -f install          # 补齐依赖（如有缺失）
```

或用脚本安装：

```bash
sudo ./setup/install.sh              # 系统级：/opt/magicscreen + /usr/local/bin/magicscreen
./setup/install.sh --user            # 用户级：~/.local
sudo ./setup/install.sh --vkms       # 额外配置 vkms 内核模块（虚拟屏实验功能）
sudo ./setup/install.sh --uninstall  # 卸载程序文件（配置保留）
```

DDC 权限（一次性）：

```bash
sudo usermod -aG i2c $USER   # 重新登录生效
ddcutil detect               # 能列出显示器即配置成功
```

## 使用

```bash
magicscreen              # 打开设置窗口
magicscreen --minimized  # 驻留托盘
magicscreen on|off|status  # 命令行开启/解除/查看（命令行开启没有按键监听，建议用托盘）
magicscreen --test 15    # 测试模式：开启 N 秒后自动解除（--exit 结束后退出程序）
magicscreen --selftest   # 环境自检，写入 ~/.config/magicscreen/magicscreen-selftest.txt
```

界面操作：选择显示方案 → 点“开启防护”；结束前点“停止防护”
（直接退出程序会先自动解除；异常退出后下次启动会从快照自动恢复布局）。

## 虚拟输出（实验）

即使没有虚拟输出，扩展 + DDC 模式也能工作（仅熄屏，远程看到的就是当前桌面）。
想要 Windows 版那种“虚拟主屏 + 远程独享画面”，需要内核 vkms 或 Xorg dummy 驱动：

```bash
echo vkms | sudo tee /etc/modules-load.d/magicscreen-vkms.conf
sudo modprobe vkms     # 重启后 xrandr 中应出现 Virtual-1
xrandr --listmonitors  # 确认
```

- 部分显卡（如 NVIDIA 专有驱动 + 混合显卡组合）不可用；Wayland 不支持。
- VKMS 多输出扩展在部分内核版本上存在光标/画面刷新问题，属上游限制。

## 已知限制

- 仅 X11；检测到 Wayland（含 XWayland）会拒绝开启。
- 独占虚拟屏默认关闭，属实验功能；稳定路径是“扩展 + DDC”。
- 连按进度为简化浮层（无 Windows 版的全屏覆盖层）。
- 显示布局恢复覆盖模式/位置/旋转/主屏；HiDPI 缩放（scale 变换）不包含在快照内。

## 构建与 CI

- 单元测试：`cd linux && python3 -m unittest discover -s tests -v`
- 打包：`bash packaging/build-deb.sh` → `packaging/out/*.deb`、`*.tar.gz`
- 推送改动后 GitHub Actions（`.github/workflows/linux-build.yml`）自动编译、跑测试、
  上传构件；可从 Actions 页面下载最新 deb。

## 卸载

```bash
sudo apt remove magicscreen        # deb 安装
sudo ./setup/install.sh --uninstall  # 脚本安装
```

用户配置与日志保留在 `~/.config/magicscreen/`，可手动删除。
