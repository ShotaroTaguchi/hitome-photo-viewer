#!/bin/sh
# 動作確認をまとめて実行: tools/check.sh <作業フォルダ>
# 窓は画面に出ない場所に開くので、確認中もPCを使える
cd "$(dirname "$0")/../Hitome.Check" || exit 1
dotnet build -c Release -v q -nologo | grep -E "error|warning" | sort -u
X=./bin/Release/net8.0-windows/Hitome.Check.exe
"$X" "$1" samples
ALL="decode browse look wall side view large keep safe update unread same full input order rename pins wheel fast trash checks pick edge"
# 一斉に動かすとメモリが足りなくなることがあるので、同時には10項目まで
printf '%s\n' $ALL | xargs -P 10 -I{} sh -c 'timeout 100 "$1" "$2" {} > "$2/{}.log" 2>&1 || echo "{}: 終了コード $?"' _ "$X" "$1"
# 動きの滑らかさを測るので、ほかと同時には動かさない
timeout 60 "$X" "$1" zoom > "$1/zoom.log" 2>&1
for p in $ALL zoom; do cat "$1/$p.log"; done
