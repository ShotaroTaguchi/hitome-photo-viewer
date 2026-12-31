#!/bin/sh
# 動作確認をまとめて実行: tools/check.sh <作業フォルダ>
cd "$(dirname "$0")/../Hitome.Check" || exit 1
dotnet build -c Release -v q -nologo | grep -E "error|warning" | sort -u
X=./bin/Release/net8.0-windows/Hitome.Check.exe
"$X" "$1" samples
for p in decode browse look wall side view large keep safe update unread same; do timeout 100 "$X" "$1" $p > "$1/$p.log" 2>&1 & done
wait
# 画面全体を使うもの、一番手前の窓にしか届かない入力を使うものは、1つずつ動かす
for p in full input; do timeout 60 "$X" "$1" $p > "$1/$p.log" 2>&1; done
cat "$1/decode.log" "$1/browse.log" "$1/look.log" "$1/wall.log" "$1/side.log" "$1/view.log" "$1/large.log" "$1/keep.log" "$1/safe.log" "$1/update.log" "$1/unread.log" "$1/same.log" "$1/full.log" "$1/input.log"
