# Parallax Front P1 検証記録

対象は [要件の T01〜T05・T09・T12](../handoff/01_Requirements_v0.2.md) と [実装タスク05・06](../handoff/02_Implementation_v0.2.md) です。P0 の互換試験は従来のデータと照合しています。

## 05　広域マップ・編成・採点

標準データは `pf.survey 1.0.0` です。API 1 のまま、`survey-v1` に専用のシナリオ形式2を用意しました。地形・領域は整数格子上で判定し、映像では1セルを16 m、高さ1単位を1.35 mとして描画します。地上・海上・水中・空中の調査用の駒が公開課題を集めます。通常は同着した各陣営に得点が入り、同一陣営の通常課題とボーナス課題の同時成立には現在の方針を適用します。地形と試合のシードは独立しています。

最初の試遊で標準の3構成とも2.5秒で終了したため、標準の移動間隔と得点条件を調整し、時間差で課題を公開する方式に変更しました。下表は地形・試合シード42、各陣営4駒での結果です。状態数には開始tickを含みます。

| 構成 | 終了tick | 状態数 | A / B |
|---|---:|---:|---:|
| 地上 | 273 | 274 | 9 / 3 |
| 海上 | 241 | 242 | 9 / 6 |
| 統合 | 217 | 218 | 11 / 2 |

- Release の自動試験は旧版を含め115件合格しました。海上マップの航空機、海底と水面の間の移動、領域外配置、同着時の配点、生成シード、編集箇所の保持、視点と進行倍率を検証しました。
- 元のパックを含まないCLI実行環境で、3プリセットと編集後の統合マップの計952状態を照合しました。意図的な不整合をtick 10で検出し、固定ファイルの破損も拒否しました。P0 の全415状態も一致しました。
- MOD の新4スキーマと [サンプル](../sdk/04_SURVEY_SDK_JA.md) の2構成を検証し、異常28件を拒否しました。
- Linux の Godot 4.8 .NET と Mesa llvmpipe で、実際のウィンドウから4種の近景、全景、配置、試合、結果と再生を記録しました。画面の自動試験35件と旧画面48件が合格しました。UIから保存した2試合をCLIで各218状態まで再生しました。ソフトウェア描画のため、専用GPUでのフレームレートは未計測です。

検証ログはリポジトリ直下の `artifacts/05/` にある `test2.log`、`accepted/report.json`、`sdk.log`、`isles1/fields.json`、`isles1/*.png` と `artifacts/04/fields-regression.log` です。検証用のフォルダーには未使用の名前を指定します。

```sh
dotnet build Parallax.Headless.slnx -c Release
PF_LARGE_MOD_TESTS=1 dotnet test Parallax.Headless.slnx -c Release --no-build
python3 tools/accept-p0.py --out artifacts/p0-current
python3 tools/accept-fields.py --out artifacts/fields-current
python3 -B sdk/check_survey.py --cli src/Parallax.Cli/bin/Release/net10.0/Parallax.Cli
tools/check-fields.sh artifacts/desktop-current
```
