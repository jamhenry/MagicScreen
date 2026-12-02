# MagicScreen 魔屏 — Linux 实验版 0.2.0

远程控制时隐藏本地屏幕的隐私工具，**仅支持 X11 会话**。

## 0.2.0 新增

- **物理屏遮蔽二选一（与 Windows 1.2.0 对齐）**：
  - *熄屏（DDC）*：原有方式，物理屏通过 DDC/CI 关闭（VCP `0xD6`，软关/硬关可选）
  - *遮罩层*：物理屏保持点亮，显示纯色（默认纯黑，可自选颜色）或自定义图片；
    图片自动复制到配置目录（`overlay.ext`），等比铺满并保持不透明
  - 设置窗“屏显”卡片可切换两种方式，并支持“预览遮罩 5 秒”
- 遮罩层仅在虚拟屏启用时生效（只遮盖物理屏，不遮盖远控看到的虚拟屏）；
  命令行模式（无图形会话）或遮罩创建失败时自动回退 DDC 熄屏，并显示原因
- 备注：遮罩层需要窗口管理器允许置顶全屏窗口；个别 WM 下可能被其他窗口遮挡

## 功能

- **扩展 + 物理屏遮蔽（推荐）**：虚拟输出（VKMS/dummy）作为远程画面主屏，
  物理屏用 DDC 熄屏或遮罩层遮蔽；未检测到虚拟输出时退化为仅 DDC 熄屏
- **独占虚拟屏（实验）**：关闭所有物理输出，仅虚拟屏工作
- **解锁**：连按解锁键 N 次（默认 `Z` × 5）或备用热键（默认 `Ctrl+Alt+Shift+F12`）立即解除；
  防护期间解锁键被全局拦截，不会输入到远控画面
- GTK 设置窗 + 托盘、开机自启、崩溃后布局自动恢复
- 配置文件与 Windows 版 `MagicScreen.ini` 键名兼容（`~/.config/magicscreen/`）

## 安装

依赖（Debian/Ubuntu 系）：

```bash
sudo apt install python3-gi gir1.2-gtk-3.0 python3-xlib x11-xserver-utils ddcutil
sudo apt install gir1.2-ayatanaappindicator3-0.1   # 可选：托盘
```

deb 安装：

```bash
sudo dpkg -i magicscreen_0.2.0_all.deb
sudo apt -f install
sudo usermod -aG i2c $USER   # DDC 权限，重新登录生效
```

tar.gz：解压到 `/` 即安装（`sudo tar -xzf magicscreen-0.2.0-linux-all.tar.gz -C /`），
或使用仓库内 `linux/setup/install.sh` 脚本。

## 已知限制

- 仅 X11；Wayland（含 XWayland）会话会拒绝运行
- 遮罩层需要图形界面会话；命令行开启时自动回退 DDC 熄屏
- 独占模式依赖 vkms/dummy 虚拟输出，部分发行版/显卡不可用（默认关闭）
- 本版本由 CI 构建与静态验证（39 个单元测试）；实机显示行为请先运行
  `magicscreen --selftest`，再用界面里的“测试 15 秒”验证
