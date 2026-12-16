# Parallax Front　P4 観戦版の検証

[操作ガイド](../distribution/README_JA.md) ／ [受入条件 T01〜T13](acceptance.md) ／ [分岐・比較・無人実行・描画なしの計測](P4-analysis.md)

## 最初に確認する場面

「体験飛行」は統合マップの実際の試合を使った24秒の観戦です。地上45 cmで調査車の前に構え、集落と畑の上を抜けて島を見渡し、海面近くを進む船に寄ります。いつでも自由操作に移れます。試合の配置や記録は変更しません。

| 操作 | 観察する点 |
| --- | --- |
| 体験飛行中に Space、H、WASD、右ドラッグ | 時計が止まったまま自由に見回せます。V で始点に戻ります。 |
| 広域マップで R、G、Q の順に操作 | 選択中の駒に接近し、1.65 m から 0.45 m に下げられます。WASD は起伏に沿って進みます。 |
| Ctrl＋5、Shift＋Home、Shift＋5 | 保存した低い視点から全景まで上がり、同じ位置・向き・画角に戻ります。移動中も操作できます。 |
| 船の近くで G の高さ維持を解除し、Q で潜る | 高度の基準が海面から海底に切り替わります。水中から G で海面に戻ります。 |
| 通常の試合を停止してから右矢印 | 停止とシークでは確定位置を即時表示します。右矢印で1 tick 進みます。 |
| F2、M、Tab、F11 | 画質、音、観戦領域の拡大、全画面を切り替えます。 |

1セルの水平間隔を16 m、高さの1単位を1.35 mとして広域マップを描きます。高さはモデルと同じ三角形で評価します。風、船の航跡、旋回時の傾き、草木や集落は描画上の表現です。試合は1秒10 tickの整数格子上で進み、公開課題の得点と、駒ごとに異なる通知の到着を扱います。補間中に通常の試合を止めると、直近の確定位置に合わせて駒と追従視点が動く場合があります。[実装設計第5章](../handoff/02_Implementation_v0.2.md) に従う動作です。

## ビルドと検証範囲

配布名は `P4-r2`、記録互換ビルドは `pf-0.2.0-p4.1` です。[受入条件の対応表](acceptance.md) で仕様と試験コードを追えます。P0の計算、データによるMODの追加、P1の地形生成・自動配置、P2の手動編集、P3の方針決定と復元、P4の分岐比較と無人連続実行を同じソースに収録しています。

`handoff` の36ファイルは提供された ZIP の内容と SHA-256 で照合しています。テスト時の参照値と製品データは分けてあります。参照スクリプト自体の成功と、実装から出力した記録の一致を個別に確認します。

## 再現手順

ビルドは [README](../README.md) の順に実行してください。以下は Linux のリポジトリ直下で、画像出力に使えるデスクトップから実行します。出力先は毎回新しいフォルダにしてください。

```bash
out=$(mktemp -d)
tools/check-ui.sh "$out/line"
tools/check-fields.sh "$out/fields"
tools/field-flight.sh "$out/movie"
```

配布物を展開し、開発用の SDK を使わずに CLI と Release 画面を確認できます。画面計測はターミナルから起動し、9試合が終わるまでウィンドウを開いたままにしてください。

```bash
unzip -q artifacts/dist/ParallaxFront-P4-r2-linux-x64.zip -d "$out/linux"
game="$out/linux/ParallaxFront"
cli="$game/cli/Parallax.Cli"
python3 tools/check-varied-fields.py --cli "$cli" --out "$out/terrain.json"
python3 tools/check-field-render.py "$out/fields" --cli "$cli" --out "$out/recordings.json"
"$game/ParallaxFront.x86_64" --audio-driver Dummy -- --measure-view "$out/display"
python3 tools/check-view.py "$out/display/view.json" --cli "$cli" --out "$out/display/verification.json"
```

Windows 用の実行ファイルとの相互再生には別途 Wine の x64 環境を使用します。次の例で `wine_runner` は Wine を同じ専用プレフィックスで起動する実行ファイルの絶対パス、`drive_c` はそのプレフィックスの C ドライブに対応するディレクトリです。保存先の検査でシンボリックリンクや再解析ポイントを拒否するため、ZIP は C ドライブの実ディレクトリに展開します。

```bash
windows=$(mktemp -d "$drive_c/pf-test.XXXXXXXX")
unzip -q artifacts/dist/ParallaxFront-P4-r2-win-x64.zip -d "$windows"
python3 tools/check-desktop-exchange.py --windows "$windows/ParallaxFront" \
  --linux "$game" --runner "$wine_runner" --fields "$out/fields" --markers "$out/line" \
  --out "$out/exchange.json"
```

[配布検査](../tools/check-package.py) の `execution` はそのスクリプト内の静的検査についての記述です。[Windows 版との相互試験](../tools/check-desktop-exchange.py) は別の工程です。Wine 上の実行結果から Windows 実機での動作や性能は保証できません。
