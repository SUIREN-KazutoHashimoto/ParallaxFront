# Parallax Front　観戦ガイド

## 起動

ZIP を書き込み可能な場所に展開します。実行ファイルと同じ階層のデータフォルダは移動しないでください。Godot、.NET SDK、Python、インターネット接続は不要です。観戦にはデスクトップと OpenGL 3.3 以上に対応したグラフィックス環境を使用してください。

| 環境 | 操作 |
|---|---|
| Windows x64 | `ParallaxFront.exe` を起動します。署名のない試作版です。 |
| Linux x64 | 展開したフォルダで `./ParallaxFront.x86_64` を実行します。展開ソフトが実行属性を落とした場合は `chmod +x ParallaxFront.x86_64 cli/Parallax.Cli` を実行します。 |

## 最初の試合

「標準」のまま「試合を開始」を選んでください。A1 は地上の調査車、B1 は垂直離着陸式の観測機です。中立マーカーの位置に最初に到達すると 1 点が入り、試合が終わります。表示上の山や草、道路の凹凸は採点に影響しません。

1. 最初の試合が終わったら結果画面でリプレイを開き、時間バーを 70 tick に合わせます。10 tick が 1 秒です。
2. 「全体」では目標が X 80 にあります。「個体」で B1 を選ぶと、目標は X 60 です。B1 は更新の連絡をまだ受け取っていません。
3. 右矢印で 1 tick 進めると、B1 は 20 tick に発生した連絡を 71 tick で受け取り、再び移動します。標準の決着は 90 tick です。
4. 「再生を終了」から準備に戻り、同梱の「Late Bell」に切り替えます。配色が変わり、B1 への連絡が 81 tick、決着が 100 tick に変わります。

「試合の準備」では、駒を選んで「俯瞰」で地面をクリックするか、X 座標を入力して初期位置を変えられます。地上は X 0～40、航空は X 0～100 までです。最初の目標とは重ねられません。

## カメラと時間

| 操作 | 効果 |
|---|---|
| 右ドラッグ / I・J・K・L | 周囲を見回します。追従中は駒の周りを回ります。 |
| W / S、A / D | 視線に沿って前進・後退、左右に移動します。追従中に移動すると自由カメラに戻ります。 |
| Q / E | 下降・上昇します。地表に近づくと自動で止まります。 |
| Shift / Ctrl を押しながら移動 | 高速移動・微調整に切り替えます。 |
| ホイール / 中ドラッグ | ズーム・水平移動を行います。 |
| R / Home / F | 道沿いの地上視点・俯瞰・選択中の駒への追従を切り替えます。 |
| Tab / H / F11 | 観戦領域の拡大・表示を消した撮影用画面・全画面を切り替えます。 |
| Space / 右矢印 / 1 / 4 | 停止と再開・停止中の 1 tick 送り・通常速度・4 倍速です。 |
| 左矢印 / 時間バー | リプレイ中に 1 tick 戻る・指定した時点への移動ができます。 |

HDG はカメラの方角、AGL は表示地形からの高さです。カメラ移動は試合を停止したままでも使えます。見失ったら Home で全体に戻せます。

## 保存先と MOD

標準のユーザー領域は Windows では `%LOCALAPPDATA%\ParallaxFront`、Linux では `${XDG_DATA_HOME:-~/.local/share}/ParallaxFront` です。画面右上の「MOD 管理」と「記録を開く」から各フォルダを表示できます。

- `mods/<id>/manifest.json` と `profiles/<名前>.json` を配置し、「再検証」してから適用してください。進行中の変更は次回に予約されます。
- [MOD 仕様書と作成例](sdk/03_MOD_SDK_v1.md) を参照してください。サンプルは `sdk/mods/example.latebell` と `sdk/profiles/late-bell.json` にあります。標準パック `pf.base` は本体に含まれます。
- `matches/<試合ID>` に試合ごとの記録を保存します。使用した MOD もコピーされるため、元の MOD を外しても互換環境で再生できます。破損した記録や非互換の記録は再生を中止します。記録の公開や自動共有は行いません。

## 画面を使わずに確認する場合

配布フォルダから次の順で実行できます。Windows の PowerShell では実行ファイル名を `.\cli\Parallax.Cli.exe` に変更してください。既存の記録には上書きできません。再実行する場合は別の出力先を指定してください。

```sh
./cli/Parallax.Cli mods validate --root sdk/mods --profile sdk/profiles/late-bell.json
./cli/Parallax.Cli run --root sdk/mods --profile sdk/profiles/late-bell.json --out my-match
./cli/Parallax.Cli replay my-match --verify
```

本体は [LICENSE](LICENSE)、同梱ランタイムなどの権利表示は [LICENSES/SOURCES.md](LICENSES/SOURCES.md) をご参照ください。
