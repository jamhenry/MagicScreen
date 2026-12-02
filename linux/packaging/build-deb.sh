#!/usr/bin/env bash
set -euo pipefail

# 构建 .deb 与 tar.gz（在 Debian/Ubuntu 上执行；CI 使用 ubuntu-22.04）
# 输出：linux/packaging/out/

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
VER="${VERSION:-0.2.0}"
OUT="$ROOT/packaging/out"
STAGE="$OUT/stage"

rm -rf "$STAGE"
mkdir -p "$STAGE/DEBIAN" \
         "$STAGE/usr/bin" \
         "$STAGE/usr/lib/magicscreen" \
         "$STAGE/usr/share/applications" \
         "$STAGE/usr/share/doc/magicscreen"

cp -r "$ROOT/magicscreen" "$STAGE/usr/lib/magicscreen/"
find "$STAGE/usr/lib/magicscreen" -name __pycache__ -type d -exec rm -rf {} + 2>/dev/null || true
find "$STAGE/usr/lib/magicscreen" -name "*.pyc" -delete 2>/dev/null || true

cat > "$STAGE/usr/bin/magicscreen" <<'EOF'
#!/usr/bin/env python3
import sys
sys.path.insert(0, "/usr/lib/magicscreen")
from magicscreen.app import main
sys.exit(main())
EOF
chmod 755 "$STAGE/usr/bin/magicscreen"

install -Dm644 "$ROOT/data/magicscreen.desktop" \
  "$STAGE/usr/share/applications/magicscreen.desktop"
for s in 16 32 48 128 256; do
  install -Dm644 "$ROOT/data/icons/magicscreen-${s}.png" \
    "$STAGE/usr/share/icons/hicolor/${s}x${s}/apps/magicscreen.png"
done

if [ -f "$ROOT/README.md" ]; then
  cp "$ROOT/README.md" "$STAGE/usr/share/doc/magicscreen/README.md"
fi
cat > "$STAGE/usr/share/doc/magicscreen/copyright" <<'EOF'
Format: https://www.debian.org/doc/packaging-manuals/copyright-format/1.0/
License: MIT
Copyright: 2026 jamhenry
EOF

cat > "$STAGE/DEBIAN/control" <<EOF
Package: magicscreen
Version: ${VER}
Architecture: all
Maintainer: jamhenry <jamhenry@users.noreply.github.com>
Section: utils
Priority: optional
Homepage: https://github.com/jamhenry/MagicScreen
Depends: python3 (>= 3.8), python3-gi, gir1.2-gtk-3.0, python3-xlib, x11-xserver-utils, ddcutil
Recommends: gir1.2-ayatanaappindicator3-0.1
Description: MagicScreen 魔屏 -- remote-control privacy screen
 Turn physical monitors off while remote-controlling, unlock by
 repeated key presses or a backup hotkey. X11 only.
EOF

cat > "$STAGE/DEBIAN/postinst" <<'EOF'
#!/bin/sh
set -e
if command -v gtk-update-icon-cache >/dev/null 2>&1; then
  gtk-update-icon-cache -f -t /usr/share/icons/hicolor >/dev/null 2>&1 || true
fi
exit 0
EOF
cat > "$STAGE/DEBIAN/postrm" <<'EOF'
#!/bin/sh
set -e
if command -v gtk-update-icon-cache >/dev/null 2>&1; then
  gtk-update-icon-cache -f -t /usr/share/icons/hicolor >/dev/null 2>&1 || true
fi
exit 0
EOF
chmod 755 "$STAGE/DEBIAN/postinst" "$STAGE/DEBIAN/postrm"

mkdir -p "$OUT"
DEB="$OUT/magicscreen_${VER}_all.deb"
dpkg-deb --root-owner-group -Zxz --build "$STAGE" "$DEB"

# tar.gz：解压到 / 即安装（与 deb 内容一致，无依赖自动安装）
TARDIR="$OUT/tar"
rm -rf "$TARDIR"
mkdir -p "$TARDIR"
cp -r "$STAGE/usr" "$TARDIR/usr"
tar -czf "$OUT/magicscreen-${VER}-linux-all.tar.gz" -C "$TARDIR" usr
rm -rf "$TARDIR" "$STAGE"

echo "deb:   $DEB"
echo "targz: $OUT/magicscreen-${VER}-linux-all.tar.gz"
