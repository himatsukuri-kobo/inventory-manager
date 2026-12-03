#!/bin/zsh
# サンプルデータを入れ直してアプリを起動し、スクリーンショットを撮り直す。
# 使い方: ./shoot-all.sh
# 撮る前に DB（App_Data/inventory.db）を消すので、毎回「今日」を基準にしたサンプルの状態から撮れる。
set -eu
setopt null_glob
cd "$(dirname "$0")"
ROOT=$(cd ../.. && pwd)
APP="$ROOT/src/InventoryManager"
export DOTNET_ROOT=${DOTNET_ROOT:-$HOME/.dotnet}
export PATH="$DOTNET_ROOT:$PATH"
[ -d node_modules ] || npm ci
npx playwright install chromium >/dev/null

(cd "$APP" && dotnet build -v q -clp:NoSummary)
rm -f "$APP/App_Data/inventory.db" "$APP/App_Data/inventory.db-shm" "$APP/App_Data/inventory.db-wal"
rm -f "$ROOT"/docs/screenshots/*.png
# Development で起動（Production だと CSS などの静的ファイルが読み込まれない）
(cd "$APP" && dotnet run --no-build --launch-profile http >/tmp/inventory-manager.log 2>&1) &
for i in {1..90}; do curl -fs -o /dev/null http://localhost:5232/Account/Login && break; sleep 1; done

# 乳製品のうち、記録すると発注点を下回る商品（お知らせが出る様子を撮るため）。sqlite3 がなければ先頭の商品
CROSS=""
QTY=1
if command -v sqlite3 >/dev/null; then
  ROW=$(sqlite3 -separator '|' "$APP/App_Data/inventory.db" \
    "SELECT Name, Stock - ReorderPoint + 1 FROM Products WHERE IsActive = 1 AND Category = '乳製品・卵' AND Stock >= ReorderPoint ORDER BY Stock - ReorderPoint, Id LIMIT 1;")
  if [ -n "$ROW" ]; then CROSS=${ROW%%|*}; QTY=${ROW##*|}; fi
fi

node shoot.mjs http://localhost:5232 "$CROSS" "$QTY"
pkill -f "InventoryManager" || true
echo "docs/screenshots/ に保存しました"
