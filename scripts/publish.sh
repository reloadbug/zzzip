#!/usr/bin/env bash
# zzzip 发布脚本：产出可直接分发的绿色目录
#
#   ./scripts/publish.sh              # 自包含单文件（推荐，目标机无需装 .NET）
#   ./scripts/publish.sh -f           # 框架依赖（体积小，需目标机装 .NET 10 运行时）
#
# 产物位于 dist/zzzip-win-x64/，分发包放在 dist/ 下，且只保留最新一版。
set -euo pipefail

cd "$(dirname "$0")/.."
ROOT="$(pwd)"
OUT="$ROOT/dist/zzzip-win-x64"

FRAMEWORK_DEPENDENT=false
[[ "${1:-}" == "-f" ]] && FRAMEWORK_DEPENDENT=true

# 清理旧产物。加固环境（如安全中心的删除拦截）会把 rm 改写成「移入回收站」，
# 并在部分失败时中断整个脚本 —— 这里容忍失败：publish 是覆盖写，
# 残留的同名旧文件会被直接盖掉，随包文件随后也会重新拷贝。
rm -rf "$OUT" 2>/dev/null || true
mkdir -p "$OUT"

if $FRAMEWORK_DEPENDENT; then
  echo ">> 发布：框架依赖版本"
  dotnet publish src/zzzip.App/zzzip.App.csproj \
    -c Release -r win-x64 --self-contained false \
    -p:PublishSingleFile=true \
    -p:DebugType=none -p:DebugSymbols=false \
    -o "$OUT" --nologo
else
  echo ">> 发布：自包含单文件版本（目标机无需安装 .NET）"
  dotnet publish src/zzzip.App/zzzip.App.csproj \
    -c Release -r win-x64 --self-contained true \
    -p:PublishSingleFile=true \
    -p:IncludeNativeLibrariesForSelfExtract=true \
    -p:EnableCompressionInSingleFile=true \
    -p:DebugType=none -p:DebugSymbols=false \
    -o "$OUT" --nologo
fi

# 双保险：个别 SDK 版本即使关了 DebugSymbols 也会把附属 pdb 拷进输出目录，
# 绿色版不需要调试符号，直接清掉（避免用户在目录里看到一堆无用文件）。
find "$OUT" -maxdepth 1 -name '*.pdb' -delete 2>/dev/null || true

# 随包附带 7-Zip 引擎（缺失时程序会自动降级为仅 ZIP，不会崩溃）
SEVENZIP=""
for c in "${ZZZIP_7Z:-}" \
         "/c/Program Files/7-Zip/7z.exe" \
         "/c/Program Files (x86)/7-Zip/7z.exe"; do
  if [[ -n "$c" && -f "$c" ]]; then SEVENZIP="$c"; break; fi
done

if [[ -n "$SEVENZIP" ]]; then
  cp "$SEVENZIP" "$OUT/7z.exe"
  echo ">> 已附带 7-Zip 引擎：$SEVENZIP"
  for sfx in "/c/Program Files/7-Zip/7z.sfx" "/c/Program Files (x86)/7-Zip/7z.sfx"; do
    [[ -f "$sfx" ]] && cp "$sfx" "$OUT/7z.sfx" && echo ">> 已附带自解压模块：$sfx" && break
  done
else
  echo "!! 未找到 7z.exe，产物将只能处理 ZIP 格式。"
  echo "   请将 7z.exe 放到 $OUT/ 或参考 native/7z/README.md"
fi

# 附带说明文件
[[ -f "$ROOT/README.md" ]] && cp "$ROOT/README.md" "$OUT/使用说明.md"
[[ -f "$ROOT/native/7z/README.md" ]] && cp "$ROOT/native/7z/README.md" "$OUT/7-Zip引擎说明.md"

# 打成可分发的 zip（解压即用）。用随包的 7z.exe 完成，不额外依赖 zip 命令。
VERSION=$(sed -n 's/.*<Version>\([^<]*\)<\/Version>.*/\1/p' "$ROOT/src/zzzip.App/zzzip.App.csproj" | head -1)
VERSION="${VERSION:-0.0.0}"
DIST_NAME="zzzip-${VERSION}-win-x64.zip"
DIST_PATH="$ROOT/dist/$DIST_NAME"

# 只保留一个最新版：打包前清掉 dist 下历史版本的分发包
rm -f "$ROOT"/dist/zzzip-*-win-x64.zip 2>/dev/null || true

if [[ -n "$SEVENZIP" ]]; then
  rm -f "$DIST_PATH"
  # 在产物目录内以相对路径输出，避开 Git Bash 与 7z 之间的路径写法差异
  if ( cd "$OUT" && "$SEVENZIP" a -tzip "../$DIST_NAME" ./* > /dev/null ); then
    echo ">> 已打包分发文件：$DIST_PATH"
    echo "   $(du -h "$DIST_PATH" | cut -f1)  sha256=$(sha256sum "$DIST_PATH" | cut -c1-16)…"
  else
    echo "!! 打包失败（7z 返回非 0），发布目录本身仍可直接使用。"
  fi
else
  echo "!! 未找到 7z.exe，跳过 zip 打包。"
fi

# 部署到本机安装目录，覆盖旧版本。dist 是每次打包的产物，本机长期运行的是这一份；
# 右键菜单的动词命令里嵌的是绝对路径，安装目录固定不变，所以以后打包不必重新注册菜单。
INSTALL_DIR="${ZZZIP_INSTALL_DIR:-/d/Program Files/zzzip}"
if mkdir -p "$INSTALL_DIR" 2>/dev/null; then
  cp -f "$OUT/zzzip.exe" "$INSTALL_DIR/zzzip.exe" 2>/dev/null && DEPLOYED=true || DEPLOYED=false
  for extra in 7z.exe 7z.sfx 使用说明.md 7-Zip引擎说明.md; do
    [[ -f "$OUT/$extra" ]] && cp -f "$OUT/$extra" "$INSTALL_DIR/$extra" 2>/dev/null || true
  done
  if $DEPLOYED; then
    printf '%s\n' "$VERSION" > "$INSTALL_DIR/version.txt" 2>/dev/null || true
    echo ">> 已部署到本机安装目录：$INSTALL_DIR（替换旧版本 v$VERSION）"
  else
    echo "!! 无法写入 $INSTALL_DIR/zzzip.exe（可能程序正在运行，退出后重跑），dist 产物不受影响。"
  fi
else
  echo "!! 安装目录 $INSTALL_DIR 不可写，跳过部署（可用 ZZZIP_INSTALL_DIR 指定其它路径）。"
fi

# 按用户要求：每次发版都往 D 盘 Program Files 的**根目录**再放一份，替换掉上一版。
# 根目录那份是「散装版」：程序启动时先找同目录的 7z.exe，所以 7z 引擎也一并放过去，
# 保证根目录这份的解压能力与绿色目录一致（否则只能解 ZIP）。
ROOT_DEPLOY_DIR="${ZZZIP_ROOT_DEPLOY_DIR:-/d/Program Files}"
if [[ -d "$ROOT_DEPLOY_DIR" ]]; then
  if cp -f "$OUT/zzzip.exe" "$ROOT_DEPLOY_DIR/zzzip.exe" 2>/dev/null; then
    for extra in 7z.exe 7z.sfx; do
      [[ -f "$OUT/$extra" ]] && cp -f "$OUT/$extra" "$ROOT_DEPLOY_DIR/$extra" 2>/dev/null || true
    done
    echo ">> 已部署到根目录：$ROOT_DEPLOY_DIR/zzzip.exe（替换旧版本 v$VERSION）"
  else
    echo "!! 无法写入 $ROOT_DEPLOY_DIR/zzzip.exe（可能程序正在运行，退出后重跑）。"
  fi
else
  echo "!! 根目录 $ROOT_DEPLOY_DIR 不存在，跳过根目录部署。"
fi

echo
echo ">> 完成：$OUT"
ls -lh "$OUT"
