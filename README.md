# Hitome

深い階層に散らばった写真を、まとめて一覧できるWindows用の軽量ビューアです。

![一覧](docs/list.jpg)
![タイル表示](docs/tile.jpg)
![1枚表示](docs/photo.jpg)

## 使い方

1. [最新版の `Hitome.exe`](https://github.com/ShotaroTaguchi/hitome-photo-viewer/releases/latest) をダウンロードする
2. [.NET 10 デスクトップ ランタイム（x64）](https://dotnet.microsoft.com/ja-jp/download/dotnet/10.0) を入れる
3. `Hitome.exe` を開き、写真の入ったフォルダをドロップする

警告が出たら「詳細情報」→「実行」で開けます。

メニューはマウスを画面の上端に、フォルダ一覧は左端に寄せると出ます。ピンで固定でき、外すと写真だけの表示になります。表示する写真は、フォルダ一覧のチェックで選びます。

新しい版が出ると、右上の設定に青い点が付き、そこから更新できます。起動時にGitHubへ最新版の番号を確認します（設定でオフにできます）。

## 操作

| 操作 | できること |
|---|---|
| Ctrl+ホイール | 写真の大きさ（1枚表示では拡大） |
| クリック / ダブルクリック / Esc | 写真を選ぶ / 1枚表示 / 戻る |
| ホイール / ← → | 1枚表示で前後の写真（拡大したままでも可） |
| T | タイル表示 |
| E / I | 写真の上にExifを表示 / 情報パネル |
| Ctrl+B | フォルダ一覧の固定と解除 |
| 写真との境目をドラッグ | フォルダ一覧と情報パネルの幅の変更 |
| F / F11 | 全画面 |
| Ctrl+F | 検索 |
| フォルダをドラッグ / Alt+↑↓ | フォルダの並べ替え（Ctrl+Z で取り消し） |
| Delete | 写真をゴミ箱に移動（設定で許可したときだけ。Ctrl+Z で取り消し） |

## 対応形式

JPEG、PNG、TIFF、BMP、GIF、WebP。HEIC、AVIF、JPEG XL はWindowsの拡張機能があれば表示できます。RAWは非対応です。

## ビルド

```powershell
dotnet publish Hitome -c Release -o dist
```

## ライセンス

ソースコードとアプリは [MIT](LICENSE) です。

`docs/` の画像と、そこに写っている写真はMITの対象外です。無断での転載・加工・再利用はご遠慮ください。
© Shotaro Taguchi (illuminer). All rights reserved.
