#!/usr/bin/env bash
# 用 NuGet 引用程序集编译（不需要装游戏），并打包成可以直接解压进游戏目录的 zip。
#   用法：build/package.sh <版本号> [输出目录，默认 dist]
#   产物：<输出目录>/SilksongAutoParry-<版本号>.zip，内部结构：
#     BepInEx/plugins/SilksongAutoParry/SilksongAutoParry.dll   加载器
#     BepInEx/autoparry-logic/SilksongAutoParry.Logic.dll       逻辑（可热更新）
set -euo pipefail

VERSION="${1:?用法: build/package.sh <版本号> [输出目录]}"
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"
OUT="${2:-dist}"
mkdir -p "$OUT"
OUT="$(cd "$OUT" && pwd)"

dotnet build SilksongAutoParry.slnx -c Release -nologo -p:UseGameLibs=true -p:Version="$VERSION"

STAGE="$OUT/stage"
rm -rf "$STAGE"
mkdir -p "$STAGE/BepInEx/plugins/SilksongAutoParry" "$STAGE/BepInEx/autoparry-logic"
cp src/SilksongAutoParry/bin/Release/netstandard2.1/SilksongAutoParry.dll "$STAGE/BepInEx/plugins/SilksongAutoParry/"
cp src/SilksongAutoParry.Logic/bin/Release/netstandard2.1/SilksongAutoParry.Logic.dll "$STAGE/BepInEx/autoparry-logic/"
cp README.md LICENSE "$STAGE/"

ZIP="$OUT/SilksongAutoParry-$VERSION.zip"
rm -f "$ZIP"
if command -v zip >/dev/null 2>&1; then
  ( cd "$STAGE" && zip -qr "$ZIP" BepInEx README.md LICENSE )
else
  # 没有 zip 命令（例如 Windows 的 Git Bash）时用 Python 打包
  PY=""
  for c in python3 python py; do
    if command -v "$c" >/dev/null 2>&1 && "$c" -c "import zipfile" >/dev/null 2>&1; then PY="$c"; break; fi
  done
  [ -n "$PY" ] || { echo "需要 zip 或 Python 来打包" >&2; exit 1; }
  ( cd "$STAGE" && "$PY" -m zipfile -c "$ZIP" BepInEx README.md LICENSE )
fi
rm -rf "$STAGE"
echo "打包完成：$ZIP"
