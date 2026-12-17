# Parallax Front　Codexへの実装依頼

**最初のゴールは、標準構成と追加MODを切り替えて1試合を観戦し、同じ結果を再生できるP0を完成させること。** 同梱の資料は設計と試験データ。実行可能なゲーム本体はまだ含まれていない。

## 読む順序

1. [要件定義 v0.2](01_Requirements_v0.2.md)　R01〜R07とT01〜T13を確認する。前版からの追加はMOD対応。
2. [実装設計 v0.2](02_Implementation_v0.2.md)　特に第4章の固定試験、第8章のタスク00〜04を優先。
3. [MOD API 1](03_MOD_SDK_v1.md)　標準コンテンツも追加MODと同じ経路で読み込む。

## Codexに渡す指示文

> Parallax Front の開発を開始してください。上記3文書と既存のリポジトリ指示を確認し、P0のタスク00〜04を順番に実装・ビルド・試験してください。設計の再提案だけで終了せず、CLIと観戦画面の両方で標準・追加MOD・リプレイを確認してください。既存の作業と無関係な変更は保持してください。P0では中立マーカーの得点ルールを使用します。P1以降の機能と実用的な兵器制御・識別・探知・交戦処理を持ち込まないでください。テストの期待ファイルや参照スクリプトは実装に合わせて書き換えず、製品コードからも読み込まないでください。環境不足があれば独立して進められる作業を行い、完了、失敗、未実施を区別して報告してください。受入結果、再現コマンド、画面の証跡、既知の課題を残してください。

## 準備

展開したこのフォルダをリポジトリの handoff/ に置いた想定。別の場所なら以下のパスを読み替える。補助ツールはPython 3.10以上の標準ライブラリで動作する。ゲーム本体にPythonは不要。参考データはfixture専用とし、製品の標準パックはビルド出力に明示的に含める。

**今すぐ実行可能な資料の自己確認**　展開フォルダ内で次を実行する。

```sh
python3 tools/check_handoff.py
python3 tools/check_mods.py
```

4試合314状態、LLM応答例11件、2構成のlock、MODの異常例10件、追加シナリオ101状態を確認する。ここで成功してもC#実装や画面の合格とはみなさない。

## 実装後に提供するCLI

以下は完成時にリポジトリのルートから通すコマンド案。PowerShellではpython3を環境に応じてpy -3に読み替える。Godotの実行ファイルには.NET版を使う。

```sh
dotnet build Parallax.Headless.slnx -c Release
dotnet test Parallax.Headless.slnx -c Release --no-build
dotnet run --project src/Parallax.Cli -c Release -- validate handoff/fixtures/p0/boundary.json
dotnet run --project src/Parallax.Cli -c Release -- verify-suite handoff/fixtures/p0 --trace-dir artifacts/traces
python3 handoff/tools/check_handoff.py --actual-dir artifacts/traces
dotnet run --project src/Parallax.Cli -c Release -- mods validate --root handoff/mods --profile handoff/profiles/late-bell.json --lock artifacts/late-bell.lock.json
dotnet run --project src/Parallax.Cli -c Release -- run --root handoff/mods --profile handoff/profiles/late-bell.json --trace artifacts/late-bell.ndjson --out artifacts/replay-late
python3 handoff/tools/check_mods.py --actual-lock artifacts/late-bell.lock.json --actual-trace artifacts/late-bell.ndjson
dotnet run --project src/Parallax.Cli -c Release -- replay artifacts/replay-late --verify
dotnet build client/Parallax.Godot/Parallax.Godot.csproj -c Release
godot --headless --path client/Parallax.Godot --build-solutions --quit
godot --path client/Parallax.Godot
```

- verify-suiteは指定フォルダの4つのJSONだけを読み、各試合の出力を `<scenarioId>.ndjson` に書く。Pythonが独立に照合する。MOD試験は実装側のテストでlockとlate-bell.ndjsonをfixtures/modsの期待値と構造比較する。
- 標準出力は結果JSON、診断は標準エラー。終了コードは0成功、2入力・MOD検証エラー、3記録の不一致・非互換、4保存・外部接続エラー、1予期しないエラー。既存記録を無断で置換しない。再実行では新しい出力先を用意する。
- Godotの起動だけでは画面検証にならない。手動配置、停止、1tick送り、4倍速、視点切替、MOD選択、再生を試し、標準のtick 70の全体／B1視点とMODの結果画面を保存する。

## 完了報告

| 確認項目 | 残す証跡 |
|---|---|
| ビルド・環境 | 実際のSDK、Godot、OS、ビルド番号、再現コマンド |
| 計算 | 4試合＋MODの計415状態、最初に異なるtickがあれば期待・実測値 |
| 表示 | 標準のtick 70で全体は80、B1の認識は60。MODで配色が変わりtick 100でBが勝つ |
| MOD・再生 | 2つのlock、拒否例、MOD未導入でも固定コピーから再現した結果 |
| 進捗 | 実装済みタスク、T01〜T13の該当箇所、未実施と理由、残課題、次に着手可能なタスク |

P0で採用した仮定は変更履歴に残す。成功条件の緩和や後続段階の完了扱いはしない。対象環境でコンパイルできなかった場合はその事実を明記する。
