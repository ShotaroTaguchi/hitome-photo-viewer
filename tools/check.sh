#!/bin/sh
# 動作確認をまとめて実行: tools/check.sh <作業フォルダ>
cd "$(dirname "$0")/../Hitome.Check" || exit 1
dotnet build -c Release -v q -nologo | grep -E "error|warning" | sort -u
X=./bin/Release/net8.0-windows/Hitome.Check.exe
"$X" "$1" samples
for p in decode browse large; do timeout 100 "$X" "$1" $p > "$1/$p.log" 2>&1 & done
wait
cat "$1/decode.log" "$1/browse.log" "$1/large.log"
