# MagicScreen 魔屏 — Linux 实验版 0.3.0

远程控制时隐藏本地屏幕的隐私工具，**仅支持 X11 会话**。

## 0.3.0 变更（与 Windows 1.3.0 对齐）

- **产品模型简化：不再有“独占 / DDC 熄屏 / 纯色”选项。**
  开启防护后固定为：虚拟屏作为主屏（远程画面），物理屏保持点亮并被遮罩盖住。
- **本地屏幕效果二选一**：全黑屏（默认）或遮罩图片
  - 图片自动复制到配置目录（`overlay.ext`），等比铺满，透明区域垫黑
  - 设置窗“本地屏幕”卡片可切换效果，并支持“预览 5 秒”
- 物理屏连接但未点亮时会尝试自动点亮（对齐 Windows 的扩展行为）
- 开启防护前要求存在虚拟输出（VKMS/dummy），否则直接报错并给出启用提示；
  不再静默降级
- 配置中的旧键（TopologyMode / DdcOff* / Sustain* / OverlayEnabled / OverlayColor）
  在读取时被忽略，保存时重写为新格式
- 看门狗在显示器布局变化时自动重建遮罩层

## 功能

- **虚拟屏 + 本地遮罩**：VKMS/dummy 虚拟输出作为远程画面主屏，
  物理屏依次排到右侧并被遮罩完整盖住
- **解锁**：连按解锁键 N 次（默认 `Z` × 5）或备用热键（默认 `Ctrl+Alt+Shift+F12`）立即解除；
  防护期间解锁键被全局拦截，不会输入到远控画面
- GTK 设置窗 + 托盘、开机自启、崩溃后布局自动恢复
- 配置文件与 Windows 版 `MagicScreen.ini` 键名兼容（`~/.config/magicscreen/`）

## 安装

依赖（Debian/Ubuntu 系）：

```bash
sudo apt install python3-gi gir1.2-gtk-3.0 python3-xlib x11-xserver-utils
sudo apt install gir1.2-ayatanaappindicator3-0.1   # 可选：托盘
```

deb 安装：

```bash
sudo dpkg -i magicscreen_0.3.0_all.deb
sudo apt -f install
```

tar.gz：解压到 `/` 即安装（`sudo tar -xzf magicscreen-0.3.0-linux-all.tar.gz -C /`），
或使用仓库内 `linux/setup/install.sh` 脚本。

## 已知限制

- 仅 X11；Wayland（含 XWayland）会话会拒绝运行
- 遮罩层需要图形界面会话；命令行开启时无法显示遮罩（状态栏会提示）
- 虚拟输出（VKMS/dummy）为必需项，部分发行版/显卡不可用
- 本版本由 CI 构建与静态验证（38 个单元测试）；实机显示行为请先运行
  `magicscreen --selftest`，再用界面里的“测试 15 秒”验证
