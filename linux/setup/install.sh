#!/usr/bin/env bash
set -euo pipefail

# MagicScreen 魔屏 (Linux) 安装脚本
#   sudo ./install.sh              系统级安装到 /opt/magicscreen
#   ./install.sh --user            用户级安装到 ~/.local
#   sudo ./install.sh --vkms       额外配置 vkms 内核模块（虚拟屏实验功能）
#   ./install.sh --user --uninstall  卸载用户级安装（系统级用 sudo）

SRC="$(cd "$(dirname "$0")/.." && pwd)"
MODE=system
UNINSTALL=0
VKMS=0
for arg in "$@"; do
  case "$arg" in
    --user) MODE=user ;;
    --uninstall) UNINSTALL=1 ;;
    --vkms) VKMS=1 ;;
    *) echo "未知参数: $arg"; exit 2 ;;
  esac
done

if [ "$MODE" = system ] && [ "$(id -u)" -ne 0 ]; then
  echo "系统级安装需要 root：sudo ./install.sh   （或使用 --user 用户级安装）"
  exit 1
fi

if [ "$MODE" = system ]; then
  LIB=/opt/magicscreen
  BIN=/usr/local/bin
  APPS=/usr/local/share/applications
  ICONS=/usr/local/share/icons/hicolor
else
  LIB="$HOME/.local/lib/magicscreen"
  BIN="$HOME/.local/bin"
  APPS="$HOME/.local/share/applications"
  ICONS="$HOME/.local/share/icons/hicolor"
fi

uninstall() {
  rm -rf "$LIB"
  rm -f "$BIN/magicscreen"
  rm -f "$APPS/magicscreen.desktop"
  for s in 16 32 48 128 256; do rm -f "$ICONS/${s}x${s}/apps/magicscreen.png"; done
  echo "已卸载程序文件。用户配置保留在 ~/.config/magicscreen/（可手动删除）。"
  if [ "$MODE" = system ]; then
    rm -f /etc/modules-load.d/magicscreen-vkms.conf
  fi
}

if [ "$UNINSTALL" = 1 ]; then uninstall; exit 0; fi

echo "== 检查依赖 =="
MISSING=0
check() { command -v "$1" >/dev/null 2>&1 || { echo "  缺少: $1"; MISSING=1; }; }
python3 -c "import gi" 2>/dev/null || { echo "  缺少: python3-gi / gir1.2-gtk-3.0"; MISSING=1; }
python3 -c "import Xlib" 2>/dev/null || { echo "  缺少: python3-xlib"; MISSING=1; }
check xrandr
check ddcutil
if [ "$MISSING" = 1 ]; then
  echo
  echo "Debian/Ubuntu 安装依赖："
  echo "  sudo apt install python3-gi gir1.2-gtk-3.0 python3-xlib x11-xserver-utils ddcutil"
  echo "可选托盘库：sudo apt install gir1.2-ayatanaappindicator3-0.1"
fi

echo "== 安装文件到 $LIB =="
rm -rf "$LIB"
mkdir -p "$LIB"
cp -r "$SRC/magicscreen" "$LIB/magicscreen"
find "$LIB" -name __pycache__ -type d -exec rm -rf {} + 2>/dev/null || true

mkdir -p "$BIN" "$APPS"
cat > "$BIN/magicscreen" <<EOF
#!/usr/bin/env bash
export PYTHONPATH="$LIB\${PYTHONPATH:+:\$PYTHONPATH}"
exec python3 -m magicscreen "\$@"
EOF
chmod 755 "$BIN/magicscreen"

install -Dm644 "$SRC/data/magicscreen.desktop" "$APPS/magicscreen.desktop"
for s in 16 32 48 128 256; do
  install -Dm644 "$SRC/data/icons/magicscreen-${s}.png" \
    "$ICONS/${s}x${s}/apps/magicscreen.png"
done
if command -v gtk-update-icon-cache >/dev/null 2>&1; then
  gtk-update-icon-cache -f -t "$ICONS" >/dev/null 2>&1 || true
fi

if [ "$VKMS" = 1 ]; then
  if [ "$MODE" != system ]; then
    echo "--vkms 需要系统级安装（sudo）"
    exit 1
  fi
  echo "== 启用 vkms 内核模块（虚拟屏实验功能） =="
  echo "vkms" > /etc/modules-load.d/magicscreen-vkms.conf
  modprobe vkms || echo "  modprobe vkms 失败：当前内核可能未提供 vkms"
  echo "  已配置开机加载；重启后 xrandr 中可能出现 Virtual-1 输出。"
fi

echo
echo "安装完成。"
echo "  启动界面：magicscreen"
echo "  托盘常驻：magicscreen --minimized"
echo "  命令行：  magicscreen on|off|status"
echo "  自检：    magicscreen --selftest"
if [ "$MODE" = user ]; then
  echo "  注意：确保 ~/.local/bin 在 PATH 中。"
fi
