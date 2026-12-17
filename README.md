# Parallax Front

同じ場所にいる駒でも、届いた情報によって行動が変わる様子を観戦するシミュレーターです。3D の地表を歩くように移動し、上空へ飛び上がり、各陣営の判断を記録から見直せます。

- [統合作戦の編成、部品、記録の仕様](sdk/08_OPERATION_JA.md)
- [P7 の勝敗、処理時間と配布版の検証](docs/P7-validation.md)
- [模擬戦の100部品、手の選択と判定](sdk/07_ARENA_JA.md)
- [模擬戦と装備の検証](docs/P6-validation.md)
- [合同演習と装備・予算の検証](docs/P5-validation.md)
- [装備の部品表と固定マップの作例](sdk/06_EQUIPMENT_JA.md)
- [配布版の起動と操作](distribution/README_JA.md)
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

起動すると「統合作戦」で両陣営の計1,872ユニットが動き始めます。全体視点のまま Space で停止し、「交戦へ」を押してください。最初の交戦は25.2秒です。左右矢印で0.1秒ずつ進めたり戻したりできます。右ドラッグで見回し、WASD で移動し、Q / E で高度を変えます。G で地上、O で全景、F で選択中のユニットを追従します。

「初期編成」で各陣営の歩兵800人、車両80両、航空機40機、艦艇16隻の構成や装備を変更できます。予算は各陣営250,000点です。「記録」には保存先が表示されます。配布した `.pfop` をそこに置き、一覧を開き直すと、同じ試合を再生できます。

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

初回に NuGet のパッケージを復元します。PowerShell の場合は `$env:PF_LARGE_MOD_TESTS = "1"` をテスト前に指定してください。画面を使う検査は Linux のグラフィカルセッションで実行します。各出力名は新しいものにしてください。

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
python3 tools/package.py --stage P7 --out artifacts/dist
python3 tools/check-package.py --stage P7 --out artifacts/dist
```

Windows 版では PE 形式、アーキテクチャ、依存物、同梱データ、ZIP の整合性を検査します。Linux 版ではシステムの .NET SDK に依存せずにゲームを起動し、配布 CLI で受入試験を実行します。Windows 上での画面確認はこのスクリプトに含まれません。Wine での配布物間の検証、地形条件を変えた試合と画質別の計測は、[観戦版の検証記録](docs/P4-validation.md) に手順があります。

## コードの配置

| ディレクトリ | 役割 |
|---|---|
| src/Parallax.Core | 整数 tick の更新、個体の判断、観戦用の情報の選別 |
| src/Parallax.App | 配置・シナリオの検証、試合の進行と再生 |
| src/Parallax.Adapters | JSON、データ MOD、記録、ファイルの照合 |
| src/Parallax.Cli | 画面なしの検証と実行 |
| client/Parallax.Godot | 3D、カメラ、入力、HUD |
| tests/Parallax.Tests | ゲームエンジンに依存しない自動試験 |
| handoff | 提供された 36 ファイルの原本。試験用の正解は製品から参照しません。 |

標準パックとサンプル MOD は [Content.targets](Content.targets) で出力先にコピーします。ユーザーデータと分離して扱います。第三者ソフトウェアとフォントの権利表示は [配布ライセンス一覧](distribution/LICENSES/SOURCES.md) にあります。
