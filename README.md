# Parallax Front

同じ場所にいる駒でも、届いた情報によって行動が変わる様子を観戦するシミュレーターです。3D の地表を歩くように移動し、上空へ飛び上がり、各陣営の判断を記録から見直せます。

- [配布版の起動と操作](distribution/README_JA.md)
- [開発仕様と試験データ](handoff/00_START_HERE.md)
- [作戦フェーズと途中復元の試験](docs/P3-validation.md)
- [手動エディターと書き出しの試験](docs/P2-validation.md)
- [広域マップとローカル配置の試験](docs/P1-validation.md)
- [P0 の受入結果と再現方法](docs/P0-validation.md)
- [変更履歴と採用した前提](CHANGELOG.md)
- [MOD API 1](handoff/03_MOD_SDK_v1.md)

## 最初に試すこと

「広域マップ」で「統合」を選ぶと4層を観戦できます。Page Up / Page Down で対象を選び、R で接近、F で追従してください。海上マップでは海面下まで潜れます。

直線コースの標準で開始し、結果画面で「リプレイ」を開いて 70 tick に移動してください。「全体」では目標が X 80、「個体」で B1 を選ぶと X 60 です。右矢印で 1 tick 進めると、B1 は更新を受け取って再び動き出します。Late Bell ではその連絡が 10 tick 遅れます。

カメラは WASD で移動し、Q で下降、E で上昇します。右ドラッグまたは IJKL で見回せます。Shift は高速、Ctrl は低速です。R で道沿い、Home で俯瞰、F で追従、Tab で拡大、H で表示切替、F11 で全画面です。停止や 1 tick 送りは Space と右矢印を使います。

## ソースから動かす

[.NET SDK 10.0.405](https://dotnet.microsoft.com/download/dotnet/10.0) と [Godot 4.8 stable の .NET 版](https://godotengine.org/download/archive/4.8-stable/) を使用します。下記では .NET 対応エディターを `godot` として PATH に設定しています。検査スクリプトは Python 3.10 以上です。CLI だけなら Godot は不要です。

```bash
dotnet build Parallax.Headless.slnx -c Release
PF_LARGE_MOD_TESTS=1 dotnet test Parallax.Headless.slnx -c Release --no-build
python3 tools/accept-p0.py --out artifacts/first-cli
dotnet build client/Parallax.Godot/Parallax.Godot.csproj -c Release
godot --headless --path client/Parallax.Godot --build-solutions --quit
godot --path client/Parallax.Godot
```

初回に NuGet のパッケージを復元します。PowerShell の場合は `$env:PF_LARGE_MOD_TESTS = "1"` をテスト前に指定してください。画面を使う検査は Linux のグラフィカルセッションで実行します。各出力名は新しいものにしてください。

```bash
tools/check-ui.sh artifacts/first-ui
tools/check-fields.sh artifacts/first-fields
tools/flight-preview.sh artifacts/first-flight
```

動画記録だけは ffmpeg と ffprobe が必要です。15 秒のカメラ移動を 30 fps で出力します。連番画像はゲーム内の描画結果です。動画のコマ数は実行環境の描画性能を示しません。

## 配布版の作成

[公式の .NET 用エクスポートテンプレート](https://godotengine.org/download/archive/4.8-stable/) をエディターと同じ版で用意します。Linux x64 から両プラットフォーム用の自己完結版を作成し、展開して確認できます。

```bash
python3 tools/package.py --stage P3 --out artifacts/dist
python3 tools/check-package.py --stage P3 --out artifacts/dist
```

Windows 版では PE 形式、アーキテクチャ、依存物、同梱データ、ZIP の整合性を検査します。Linux 版ではシステムの .NET SDK に依存せずにゲームを起動し、配布 CLI で受入試験を実行します。Windows 上での画面確認はこのスクリプトに含まれません。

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
