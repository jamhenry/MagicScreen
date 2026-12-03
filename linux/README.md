# MagicScreen 魔屏 — Linux 版（实验）

远程控制时的本地防窥工具，仅支持 **X11** 会话。

> 状态：0.4.0。当前仓库中没有 Linux 实机环境，构建与静态检查由
> GitHub Actions 完成（编译、单元测试、deb/tar.gz 打包）；
> 显示与按键的实际行为请在你的机器上用 `magicscreen --selftest` 与“测试 15 秒”验证。

## 功能

- **虚拟屏 + 双防护方案**：启用 VKMS/dummy 虚拟输出作为远程画面主屏（位于 0,0、设为主屏），
  远控软件连接的是虚拟屏；物理屏按所选方案处理：
  - *断开物理屏*（默认之外的另一选择）：物理输出全部关闭（无信号待机），
    只保留虚拟屏——最彻底；看门狗检测到物理输出被重新点亮会自动再次断开
  - *遮罩层*：物理屏保持点亮、依次排到虚拟屏右侧，再被遮罩层完整盖住；
    远控软件看到并操作的是虚拟屏（主屏）
    > 与 Windows 版不同：X11 没有"捕获排除"机制，Linux 遮罩层无法对远控隐身，
    > 因此遮罩方案仍通过虚拟屏承载远程画面（Windows 版遮罩方案不改拓扑，
    > 远程直接透视到真实桌面）
- **遮罩层样式（三选一）**：
  - *纯色覆盖*：可选任意颜色（默认纯黑，最像“关机”状态）
  - *场景预设*：内置 4 套“实时文字 + 底图”场景，文字与时钟由程序每秒重绘：
    - **暂时离开**：“预计 HH:MM 回来 · 还有 N 分 N 秒”倒计时（按秒跳动），时长从托盘
      “遮罩场景 → 暂时离开”选择（15 / 30 / 60 分钟或自定义）
    - **远程协作中**：蓝色指示灯 + 提示文字
    - **本地任务运行中，请勿关机或断电**：动态“已运行 N 分 N 秒”（按秒跳动）
    - **待机中**：夜色城市底图 + 大号实时时钟 + 日期
  - *自定义图片覆盖*：物理屏显示自定义图片（等比铺满、透明区域垫底色）
- **解锁**：连按解锁键 N 次（默认 `Z` × 5，间隔上限 2 秒），或按备用热键
  （默认 `Ctrl+Alt+Shift+F12`）立即解除。防护期间解锁键被全局拦截，不输入到远控画面。
- **界面主题**：白天 / 夜间 / 跟随系统三档切换（GNOME `color-scheme`），
  选择存于配置 `ThemeMode`；设置窗含遮罩内嵌预览、底部工作模式状态行与作者卡片。
- 防护期间看门狗会盯住虚拟屏分辨率，被远控软件改动时自动恢复为配置值。
- 托盘 + GTK 设置窗，开机自启，崩溃恢复（布局快照 `topology.snapshot`）；
  托盘“遮罩场景”菜单可随时切换场景（防护中即时生效）。
- 配置文件与 Windows 版 `MagicScreen.ini` 键名兼容
  （位于 `~/.config/magicscreen/magicscreen.ini`）。

## 安装

依赖（Debian/Ubuntu 系）：

```bash
sudo apt install python3-gi gir1.2-gtk-3.0 python3-xlib x11-xserver-utils
sudo apt install gir1.2-ayatanaappindicator3-0.1   # 可选：托盘（否则回退 Gtk.StatusIcon）
```

安装 deb：

```bash
sudo dpkg -i magicscreen_0.4.0_all.deb
sudo apt -f install          # 补齐依赖（如有缺失）
```

或用脚本安装：

```bash
sudo ./setup/install.sh              # 系统级：/opt/magicscreen + /usr/local/bin/magicscreen
./setup/install.sh --user            # 用户级：~/.local
sudo ./setup/install.sh --vkms       # 额外配置 vkms 内核模块（虚拟屏必需）
sudo ./setup/install.sh --uninstall  # 卸载程序文件（配置保留）
```

## 使用

```bash
magicscreen              # 打开设置窗口
magicscreen --minimized  # 驻留托盘
magicscreen on|off|status  # 命令行开启/解除/查看（命令行开启没有按键监听，建议用托盘）
magicscreen --test 15    # 测试模式：开启 N 秒后自动解除（--exit 结束后退出程序）
magicscreen --selftest   # 环境自检，写入 ~/.config/magicscreen/magicscreen-selftest.txt
```

界面操作：在“虚拟屏”卡片确认分辨率，“本地屏幕”卡片选择防护方案
（断开物理屏 / 遮罩层；遮罩层可选纯色并调色、场景预设，或自定义图片，
均支持“预览 5 秒”）→ 点“开启防护”；
结束前点“停止防护”（直接退出程序会先自动解除；异常退出后下次启动会从快照自动恢复布局）。

与场景预设相关的配置键（与 Windows 版一致）：

| 键 | 默认值 | 说明 |
|---|---|---|
| `OverlayMode` | 0 | 遮罩样式：0=纯色 1=图片 2=场景预设 |
| `OverlayPreset` | `away` | 场景：`away` / `remote` / `task` / `standby` |
| `AwayMinutes` | 30 | “暂时离开”预计时长（分钟，5-720） |

遮罩图片会被复制到配置目录（`~/.config/magicscreen/overlay.ext`），
建议不大于屏幕分辨率并选用不透明图片（透明区域会垫底色）。

## 虚拟输出（必需）

开启防护前必须存在可用的虚拟输出（VKMS 或 Xorg dummy），否则会拒绝开启：

```bash
echo vkms | sudo tee /etc/modules-load.d/magicscreen-vkms.conf
sudo modprobe vkms     # 重启后 xrandr 中应出现 Virtual-1
xrandr --listmonitors  # 确认
```

- 部分显卡（如 NVIDIA 专有驱动 + 混合显卡组合）不可用；Wayland 不支持。
- VKMS 多输出扩展在部分内核版本上存在光标/画面刷新问题，属上游限制。

## 已知限制

- 仅 X11；检测到 Wayland（含 XWayland）会拒绝开启。
- 遮罩层为 GTK 全屏窗口，仅在图形界面会话可用；命令行 `magicscreen on`
  开启时无法显示遮罩，状态栏会提示。
- 窗口管理器若强制管理全屏窗口可能导致遮罩不全。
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
