# MagicScreen 魔屏 — Linux 实验版 0.3.0

远程控制时隐藏本地屏幕的隐私工具，**仅支持 X11 会话**。

## 0.3.0 变更（与 Windows 1.3.0 对齐）

- **双防护方案**（设置窗“本地屏幕”卡片切换）：
  - *断开物理屏*：虚拟屏独占，物理输出全部关闭（无信号待机），只保留虚拟屏；
    看门狗检测到物理输出被重新点亮会自动再次断开
  - *遮罩层*：虚拟屏主屏 + 物理屏扩展，再整屏覆盖（远控操作虚拟屏）
    - 纯色覆盖：可选任意颜色（默认 `#000000`）
    - 自定义图片覆盖：图片复制到配置目录（`overlay.ext`），等比铺满，透明区域垫底色
    - 注：X11 无捕获排除机制，遮罩层无法对远控隐身，因此仍由虚拟屏承载远程画面；
      Windows 1.4.0 的遮罩方案改为不改拓扑、远程直接透视真实桌面
- 遮罩层样式支持“预览 5 秒”
- 物理屏连接但未点亮时会尝试自动点亮（对齐 Windows 的扩展行为）
- 开启防护前要求存在虚拟输出（VKMS/dummy），否则直接报错并给出启用提示
- 配置新增 `TopologyMode` / `OverlayColor` 键（与 Windows 键名一致）；
  旧版 `DdcOff*` / `Sustain*` / `OverlayEnabled` 等键读取时被忽略，保存时重写为新格式
- 看门狗在显示器布局变化时自动重建遮罩层

## 功能

- **虚拟屏 + 双防护方案**：VKMS/dummy 虚拟输出作为远程画面主屏；
  物理屏可完全断开（无信号），或扩展后由纯色/图片遮罩完整盖住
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
- 本版本由 CI 构建与静态验证；实机显示行为请先运行
  `magicscreen --selftest`，再用界面里的“测试 15 秒”验证
