# Parallax Front

ユニットが装備を通して受け取った情報をもとに行動する様子を観戦するシミュレーターです。P9 では「統合作戦」から始まります。自由カメラで地上すれすれから上空まで移動し、試合の記録から各陣営の判断を見直せます。

- [配布版の起動と操作](distribution/README_JA.md)
- [OpenAI API と Ollama の設定、送信内容と利用料](distribution/LLM_JA.md)
- [P9 基地、偵察、運用費と出撃](sdk/10_OPERATION_JA.md)
- [P9 の標準戦と検証結果](docs/P9-validation.md)
- [P8 統合作戦の編成、装備、方針選択と記録](sdk/09_OPERATION_JA.md)
- [P8 の検証記録](docs/P8-validation.md)
- [P7 の編成、部品、記録の仕様](sdk/08_OPERATION_JA.md)
- [P7 の勝敗、処理時間と配布版の検証](docs/P7-validation.md)
- [模擬戦の100部品、手の選択と判定](sdk/07_ARENA_JA.md)
- [模擬戦と装備の検証](docs/P6-validation.md)
- [合同演習と装備・予算の検証](docs/P5-validation.md)
- [装備の部品表と固定マップの作例](sdk/06_EQUIPMENT_JA.md)
- [追加マップ「双岬湾」の導入と見どころ](examples/TwinCape/README_JA.md)
- [要件 T01〜T13 と各試験の対応](docs/acceptance.md)
- [P4 の自由カメラ、画質別の実測、配布確認](docs/P4-validation.md)
- [開発仕様と試験データ](handoff/00_START_HERE.md)
- [記録の分岐・比較、連続実行と計測結果](docs/P4-analysis.md)
- [作戦フェーズと途中復元の試験](docs/P3-validation.md)
- [手動エディターと書き出しの試験](docs/P2-validation.md)
- [広域マップとローカル配置の試験](docs/P1-validation.md)
- [P0 の受入結果と再現方法](docs/P0-validation.md)
- [変更履歴と採用した前提](CHANGELOG.md)
- [MOD API 1](handoff/03_MOD_SDK_v1.md)

## 最初に試すこと

1. 起動すると「統合作戦」で両陣営の計1,872体が動き始めます。「全体」のまま Space で停止し、「交戦へ」で交戦地点に移ります。
2. 「地雷設置へ」「投擲へ」「発射へ」のいずれかを押すと、次の該当場面で止まります。X で0.25倍速を選び、Space で再生すると、投擲物の軌道やミサイルの追跡状態を確認できます。左右矢印で0.1秒ずつ進めたり戻したりできます。
3. 右ドラッグで見回し、WASD で移動し、Q / E で高度を変えます。G で地上、O で全景に移ります。Tab で部隊一覧を開き、選択したユニットに F で追従します。「詳細」では搭載部品、残量、観測の受信時刻を確認できます。

「初期編成」で各陣営の歩兵800人、車両80両、航空機40機、艦艇16隻の構成や装備を変更できます。本体から子部品までの合計が各陣営の予算250,000点に収まるように編成します。試合を残すには、新しい編成を適用する前に「記録」→「現在の記録を保存」を押します。CLI で作成した `.pfop` は「記録」に表示される保存先に置き、一覧を開き直すと再生できます。

## 初期配置と途中の方針をモデルに依頼する

初期設定のままオフラインで遊べます。モデルを使う場合は次の画面から、陣営と役割ごとに OpenAI または Ollama を選びます。

- **統合作戦**では「全体」→「LLM」を開きます。現在の編成で新しい試合を準備します。「方針」で採用結果と問い合わせ履歴を確認できます。
- **広域マップ**では「メニュー」→「広域マップ」→「試合設定」→「LLM 接続　OpenAI / Ollama」を開きます。

OpenAI を選ぶと自陣営に許されたゲーム情報が外部に送られ、プレイヤーが設定した API キーの所有者に利用料が発生する場合があります。世界全体の状態や敵の座標はモデルに渡しません。再生と照合には記録した判断を使い、再問い合わせは行いません。キーの設定、送信回数の制限、失敗時の動作と CLI 例は [接続ガイド](distribution/LLM_JA.md) をご覧ください。

新規の統合作戦は `operation-v3` です。P7・P8 の `.pfop` と編成 JSON も読み込めます。`ruleset` を省略した編成は互換性のため `operation-v1` になります。P7 の標準編成を作るには `operation generate --ruleset operation-v1 --out legacy.json` を使います。統合作戦の LLM 設定と物体の追従には v2 以降が必要です。

## 以前のシナリオを試す

「メニュー」から従来のシナリオへ移れます。起動時の引数に `-- --legacy` を指定すると直接開けます。

「模擬戦」で「試合を開始」を押すと、3秒ごとに駒の分身が札を出します。右側に選択理由、左上に確定した2人の手が出ます。「次の判定」で1ラウンドずつ進められます。試合前の「初期配置」→「装備・予算」で A1 の「朝の光」を「水の輪」に替えて、同じ海峡の勝者を比べてみてください。「携行品」→「外観を見る」で装備を着けた姿を回して確認できます。

「合同演習」を開くと海峡沿いの歩兵に追従します。右側の一覧から戦車、装甲車、軍艦、戦闘機に視点を移せます。「試合を開始」を押し、Page Up / Page Down で切り替えてみてください。WASD で追従を離れ、Q / E で高度を変えられます。演習は公開課題の得点競争です。

「初期配置」から「装備・予算」を開くと、陣営別に本体と全装備の価格を確認できます。初期の A1 を選んで地図端末を外し、開始後に「個体」を選ぶと、課題を受信したまま待機する様子がわかります。元に戻すには同じ画面で地図端末を選び直します。

最初の画面の「体験飛行」を押すと、調査車の前から高度約 671 m まで上がり、船の近くに降りてくる 24 秒の観戦が始まります。WASD や右ドラッグでいつでも操縦を引き継げます。Space で一時停止、V で最初から、Esc で広域マップの準備画面へ移ります。

「広域マップ」で「統合」を選ぶと地上・海上・水中・空中の4層を観戦できます。初期選択の A1 に R で接近し、G で目線の高さに合わせ、Q で地表 45 cm まで下げてください。H で画面表示を隠し、Shift＋Home で上空へ、Shift＋G で足元へ、Shift＋R で選択した駒に向かって滑らかに移動できます。試合を停止したままでも操作できます。

Page Up / Page Down で対象を選び、F で追従します。G で地表に沿う移動を解除すると、水面下にも潜れます。Ctrl＋5〜9 で視点を保存し、数字だけで復帰、Shift＋数字で滑らかに移動します。地表に沿って移動していた視点なら、元の高さを保ったまま再び走れます。F2 は画質、M は音の切替です。

広域マップのリプレイでは、T を押して再生位置を整数で指定できます。双岬湾で 953 を入力し、B3 を選んで F で追従してから右矢印を1回押すと、決勝点の瞬間を見直せます。

直線コースの標準で開始し、結果画面で「リプレイ」を開いて 70 tick に移動してください。「全体」では目標が X 80、「個体」で B1 を選ぶと X 60 です。右矢印で 1 tick 進めると、B1 は更新を受け取って再び動き出します。Late Bell ではその連絡が 10 tick 遅れます。

カメラは WASD で移動し、Q で下降、E で上昇します。右ドラッグまたは IJKL で見回せます。Shift は高速、Ctrl は低速です。R で道沿い、Home で俯瞰、F で追従、Tab で拡大、H で表示切替、F11 で全画面です。停止や 1 tick 送りは Space と右矢印を使います。

## 追加マップ「双岬湾」

[双岬湾](examples/TwinCape/README_JA.md) は、二つの岬とその間の水路を自由に観戦できるデータ MOD です。104×72セル、8体の同じ試合を朝・夕・雨で比べられます。配布物の本体と分けて提供します。ソースでは `examples/TwinCape` に収録しています。標準の試合や体験飛行の開始条件は変わりません。

## ソースから動かす

[.NET SDK 10.0.405](https://dotnet.microsoft.com/download/dotnet/10.0) と [Godot 4.8 stable の .NET 版](https://godotengine.org/download/archive/4.8-stable/) を使用します。下記では .NET 対応エディターを `godot` として PATH に設定しています。検査スクリプトは Python 3.10 以上です。CLI だけなら Godot は不要です。

```bash
dotnet build Parallax.Headless.slnx -c Release
PF_LARGE_MOD_TESTS=1 dotnet test Parallax.Headless.slnx -c Release --no-build
python3 tools/accept-p0.py --out artifacts/first-cli
python3 tools/accept-exercise.py --out artifacts/first-exercise
python3 tools/accept-arena.py --out artifacts/first-arena
dotnet build client/Parallax.Godot/Parallax.Godot.csproj -c Release
godot --headless --path client/Parallax.Godot --build-solutions --quit
godot --path client/Parallax.Godot
```

初回に NuGet のパッケージを復元します。PowerShell の場合は `$env:PF_LARGE_MOD_TESTS = "1"` をテスト前に指定してください。各出力名は新しいものにしてください。

### 統合作戦とモデル連携の試験

上記の Release ビルド後に実行します。編成検査には Python の `jsonschema` 4.18 以降を使用します。連携試験はローカルの模擬サーバーで広域マップと統合作戦の配置、方針、記録と再生を確認します。実サービスの API キーやモデルは不要です。

```bash
cli=src/Parallax.Cli/bin/Release/net10.0/Parallax.Cli
python3 sdk/check_operation.py --cli "$cli"
python3 tools/check-planners.py --cli "$cli" --out artifacts/first-planners
"$cli" operation generate --out artifacts/first-operation.json
"$cli" operation run --scenario artifacts/first-operation.json --phase-a openai --phase-seconds 1 --max-calls 0 --until 310 --out artifacts/first-operation.pfop
"$cli" operation replay artifacts/first-operation.pfop --verify
```

この例では `--max-calls 0` で送信を禁止します。開始1秒後に `result.plans` の選択が `keep` となり、`calls` は0のままです。再生結果の `verified` が `true` であることを確認してください。

### 画面の試験

Linux のグラフィカルセッションで実行します。

```bash
godot --path client/Parallax.Godot --resolution 1280x800 -- --operation "$PWD/artifacts/first-operation" checks
tools/check-ui.sh artifacts/first-ui
tools/check-fields.sh artifacts/first-fields
tools/check-arena.sh artifacts/first-arena-ui
tools/check-arena.sh artifacts/first-arena-film --arena-film
tools/check-exercise.sh artifacts/first-gear
tools/check-exercise.sh artifacts/first-film --exercise-film
tools/flight-preview.sh artifacts/first-flight
tools/field-flight.sh artifacts/first-islands
```

動画記録だけは ffmpeg と ffprobe が必要です。模擬戦では装備プレビュー、5種類の駒の追従、得点内訳を1280×800の24秒にまとめます。実際に記録した試合を CLI で再計算して、画面と照合します。直線コースは15秒、合同演習は20秒、統合マップは24秒のカメラ移動を 30 fps で出力します。統合マップは体験飛行と同じカメラ経路、0.5 倍速の試合、ステレオ合成音を使用します。1920×1080 の映像と音声を最後までデコードし、カメラの移動量と 720 枚の画像を検査します。連番画像はゲーム内の描画結果です。動画のコマ数は実行環境の描画性能を示しません。

## 配布版の作成

[公式の .NET 用エクスポートテンプレート](https://godotengine.org/download/archive/4.8-stable/) をエディターと同じ版で用意します。Linux x64 から両プラットフォーム用の自己完結版を作成し、展開して確認できます。

```bash
python3 tools/package.py --stage P9 --out artifacts/dist
python3 tools/check-package.py --stage P9 --out artifacts/dist
```

`artifacts/dist` に `ParallaxFront-P9-linux-x64.zip`、`ParallaxFront-P9-win-x64.zip`、`SHA256SUMS` を出力します。Windows 版では PE 形式、アーキテクチャ、依存物、同梱データ、ZIP の整合性を検査します。Linux 版ではシステムの .NET SDK に依存せずにゲームを起動し、配布 CLI で v3 の記録、送信回数0での方針維持、P7・P8 の再現性などを検証します。Windows 上での実行確認と P9 の性能評価はこの検査に含まれません。

## コードの配置

| ディレクトリ | 役割 |
|---|---|
| src/Parallax.Core | 整数 tick の更新、個体の判断、観戦用の情報の選別 |
| src/Parallax.App | 配置・シナリオの検証、試合の進行と再生 |
| src/Parallax.Adapters | JSON、データ MOD、記録と照合、OpenAI と Ollama への接続 |
| src/Parallax.Cli | 画面なしの検証と実行 |
| client/Parallax.Godot | 3D、カメラ、入力、HUD |
| tests/Parallax.Tests | ゲームエンジンに依存しない自動試験 |
| handoff | 提供された 36 ファイルの原本。試験用の正解は製品から参照しません。 |

標準パックとサンプル MOD は [Content.targets](Content.targets) で出力先にコピーします。ユーザーデータと分離して扱います。第三者ソフトウェアとフォントの権利表示は [配布ライセンス一覧](distribution/LICENSES/SOURCES.md) にあります。
