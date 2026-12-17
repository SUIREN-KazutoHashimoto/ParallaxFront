# 海と陸の調査シナリオを作る

**MOD API 1 ・ シナリオ形式2**
地形をシードから毎回生成する場合は「レシピ」、地形や配置を一セルずつ指定する場合は「固定格子」を選びます。ユニットごとの装備と陣営の予算は[装備の組み替えと配置予算](06_EQUIPMENT_JA.md)で試せます。どちらもマニフェストでは `kind` を `scenario`、シナリオ内では `schemaVersion` を `2`、`ruleset` を `survey-v1` にします。

## 最初の動作確認

作成例 [demo.harbor](mods/demo.harbor/manifest.json) は標準の配色を使います。配布版の `ParallaxFront` フォルダで次のコマンドを実行してください。Windows の PowerShell では先頭のコマンドを `.\cli\Parallax.Cli.exe` に置き換えます。`--out` には新しい保存先を指定してください。

```sh
./cli/Parallax.Cli field mods validate --root sdk/mods --profile sdk/profiles/harbor-grid.json
./cli/Parallax.Cli field run --root sdk/mods --profile sdk/profiles/harbor-grid.json --out harbor-record
./cli/Parallax.Cli field replay harbor-record --verify
```

| プロファイル | 内容 | タスク05での確認結果 |
|---|---|---|
| [harbor-grid](profiles/harbor-grid.json) | 12×12の固定格子で、両岸から調査艇が同じブイを目指します。 | tick 7で両陣営が2点ずつ獲得し、引き分けになります。 |
| [harbor-recipe](profiles/harbor-recipe.json) | 24×18の海域を生成し、各陣営に海上・水中・空中の駒を配ります。 | tick 53にAが8対2で勝ちます。得点は同時加算されるため、終了基準の6点を超えます。 |

試しに作業用コピーの [固定格子](mods/demo.harbor/scenarios/harbor-grid.json) で `scoreRule.simultaneous` を `share` から `first` に変更してください。同じ tick 7にAだけが2点を得ます。元の記録は以前の設定を含むため、再生すると引き分けのままです。

## パックの配置と参照

- `--root` で指定するフォルダには、依存先の `pf.base` も含めてください。配布版の `sdk/mods` はこの構成です。ソースから試す場合は、新しい作業用フォルダに `handoff/mods/pf.base` と `sdk/mods/demo.harbor` をそれぞれコピーし、その親を `--root` に指定します。
- ユーザー領域に導入する場合は、独自パックを `mods/<パックID>/`、選択用のJSONを `profiles/` に置きます。`pf.base`、`pf.survey`、`pf.exercise` は本体の標準パックです。同名のパックをユーザー領域に置かないでください。
- 新作は `demo.harbor` を別名で複製し、フォルダ名、マニフェストの `id`、定義の参照先、`nameKey`、プロファイルの `enabled` と `scenario` をそろえます。公開時はパックの `version` と参照側の指定版を同時に更新します。
- パックIDはドットで区切った小文字の英数字で各部分の先頭は英字、全体で64文字以内です。定義IDは小文字の英字から始まる48文字以内の英数字・ハイフン・アンダースコアで、種類をまたいで一意にします。`file` は `units/skiff.json` のように1ディレクトリとファイル名で記述します。
- `demo.harbor:skiff` のような修飾IDは、自パックまたは `requires` に直接宣言したパックを指します。必要なバージョンは完全一致です。`unit.id` と `scenario.scenarioId` は対応するマニフェストの定義IDと一致させます。`nameKey` も同じ参照先の制約を受けます。[翻訳の登録](05_LOCALE_JA.md) で日本語の駒名を指定できます。
- JSONはBOMなしのUTF-8で保存してください。キーの大文字・小文字を区別します。重複キー、未知の項目、実行コードを含めないでください。整数は小数点や指数を使わず記述します。マニフェストは64 KiBまで、宣言は128件まで、各データは4 MiBまでです。

## レシピを使う

[レシピの例](mods/demo.harbor/scenarios/harbor-recipe.json) では `mapPreset` と `scoreRule` に修飾IDを1件ずつ、`unitCatalog` に修飾IDを1〜128件指定しています。必要な各層について、配列の先頭から見て最初に一致した種類が使われます。解決後の駒の `id` は、別パック由来でも重複できません。

| 定義とスキーマ | 設定する内容 |
|---|---|
| [mapPreset](contracts/survey.mapPreset.schema.json) | `generatorVersion` は `islands-v1` です。`width` と `depth` は各12〜128、陸地率 `landPercent` は0〜100、起伏 `relief` は2〜24です。[地形例](mods/demo.harbor/maps/lagoon.json) |
| [unit](contracts/survey.unit.schema.json) | `layer`、`shapeId`、移動間隔 `stepTicks` は下表の組です。`colorKey` は `team`、`ruleId` は `collect-v1` です。[調査艇の例](mods/demo.harbor/units/skiff.json) |
| [scoreRule](contracts/survey.scoreRule.schema.json) | `collectPoints` と `bonusPoints` は各1〜1000、`limit` は1〜100000です。[得点例](mods/demo.harbor/rules/tide.json) |
| [scenario](contracts/survey.scenario.schema.json) | `countPerTeam` は1〜256、`timeLimitSeconds` は1〜3600です。地形用の `seed` と配布用の `matchSeed` は各0〜2147483647です。 |

`preset` は `ground`（地上・航空）、`sea`（海上・航空・水中）、`integrated`（地上・航空・海上・水中）から選びます。課題と候補枠を置けるだけの連続した領域が必要です。`CAPACITY` が出たら、幅や奥行きを広げる、陸地率を変更する、または駒数を減らしてください。レシピから生成する際、制限時間を過ぎてから公開される課題は除外されます。生成時の陣営予算は `max(900, 80 × countPerTeam)` です。選んだ種類と標準装備の合計が予算を超えると検証に失敗します。予算や個別の装備を指定する場合は固定格子を使ってください。

## 固定格子を使う

`mapPreset` キーを省き、[固定格子の例](mods/demo.harbor/scenarios/harbor-grid.json) のように全データを埋め込みます。`generation` は生成条件の記録です。読み込み時には保存済みの `map` と `regions` が使われます。`unitCatalog` は駒の定義の配列、`scoreRule` は得点定義のオブジェクトです。単体の固定格子は `field validate <ファイル>` で検証できます。

- `map.width` と `map.depth` を `generation` 内の寸法とそろえます。`map.heights`、`map.land`、`regions.ground`、`regions.air` はいずれも幅×奥行き分の一次元配列です。XとZは0から始まり、添字は `z * width + x` です。Yは上に向かって増加します。
- 高さは−64〜64、海面 `seaLevel` は−48〜48です。各セルの `land` は `heights > seaLevel` のときだけ `true` にします。`airCeiling` は1〜128で海面より上です。

| 層 | 形状 | stepTicks | 配置できる位置 |
|---|---|---|---|
| `ground` | `truck` | 1〜10 | 陸地かつ `regions.ground` が有効なセルの地表です。 |
| `ground` | `infantry` | 1〜60 | `truck` と同じです。 |
| `ground` | `tank`、`carrier` | 1〜30 | `truck` と同じです。 |
| `surface` | `boat` | 1〜10 | `regions.surface` が有効な水域の海面です。 |
| `surface` | `ship` | 1〜30 | `boat` と同じです。 |
| `underwater` | `sub` | 1〜10 | `regions.underwater` が有効な水域の海底より上、海面より下です。 |
| `air` | `vtol`、`jet` | 1〜10 | `regions.air` が有効なセルで、地表と海面の両方より上から `airCeiling` までです。 |

- `teams` は2〜8陣営です。名前は1〜48文字、色は `#RRGGBB` で指定します。各陣営に1駒以上を置き、全体の `roster` は1024駒までです。`team` には陣営ID、`type` には埋め込んだ種類のIDを指定します。各一覧のIDは英字から始まる48文字以内の英数字・ハイフン・アンダースコアで、一覧内で一意にします。
- 各陣営の `budget` は0〜1000000です。各駒の `equipment` に部品と子部品をまとめます。旧データで両方を省略すると、各陣営の予算は100000、各駒の装備は標準構成の15点です。[形状別の本体価格と装備の指定方法](06_EQUIPMENT_JA.md)を参照してください。
- 各駒には `position`、配置を固定する `fixed`、通知の遅延 `delayTicks`（0〜36000）を指定します。始動時刻 `readyTick` は省略時0、指定時は0〜終了予定tickです。`slots` は配置候補の配列で、空配列から4096件までです。駒同士、候補同士の初期座標は重複できません。駒と候補には同じ座標を使えます。
- `tasks` は1〜128件、駒数×課題数は32768以下です。`kind` は `collect` または `bonus`、`layer` は表の4種類または `any` です。`x` と `z` で到達先を指定し、公開時刻 `opensAt` は0〜終了予定tickにします。カタログの対象層の少なくとも1種類が入れるセルを選びます。
- `environment.hour` は0〜23、`weather` は `clear`、`haze`、`rain` です。`placement` は `manual` または `localLlm` です。自動配置の場合、依頼する陣営と各層について空きスロットを用意し、実行時に `--model` でローカルモデル名を指定します。接続先やモデル名はMODには記載できません。作戦が不要なら `phase` を `keep`、`phaseTimesSeconds` を空配列にします。
- `phaseTimesSeconds` は開始からの秒数を重複なく昇順に指定します。1以上、制限時間以下の整数です。陣営の `phase` は `manual`、`localLlm`、`keep` のいずれかです。終了と重なった回は開催しません。画面を使わない `field run` では手動の回答を待つ設定を拒否します。

## 進行と得点

1秒は10 tickです。tick 0で初期通知を処理し、採点はtick 1から始まります。各駒は装備で受け付けた課題について、公開時刻に自分の `delayTicks` と通信部品の追加遅延を足した時刻に通知を受け取ります。課題の消化も同じ経路で通知されるため、別の駒がすでに達成した課題へ向かい続ける場合があります。

地図を装備した駒は、自分が受け取った通知をもとに、上下左右の隣接セルから最短経路を選びます。試合中は複数の駒が同じセルを通過できます。公開済みの課題に対象層の駒が到達すると、その課題を一度だけ採点します。同時達成時に `share` では該当する各陣営が同じ点を受け取り、`first` では陣営IDのOrdinal順で先頭の陣営だけが得点します。同陣営が同じ課題を同時に達成しても1件分です。

初期方針 `score` は通常課題を優先します。同じ陣営が同じtickに通常課題とボーナス課題を達成すると通常課題だけを加算し、両方を消化します。得点を一括反映し、得点基準への到達、時間切れの順で判定します。首位が複数の場合は引き分けです。

## スキーマと実装の検査

JSON Schema 2020-12 の `survey.*.schema.json` は[翻訳](contracts/survey.locale.schema.json)を含む5ファイルです。同じフォルダに置いてください。陣営ごとの予算と費用の比較、寸法の積、地形と配置の整合性、IDの参照関係、依存先の版、同時に成立する制約は実装側で検査します。JSON Schemaで整数とみなされる `1.0` も、本体の整数入力には使用できません。

ソース一式では Python 3.10 以上と `jsonschema` 4.18 以上を用意すると、同梱例、[従来の異常例](tests/invalid.json)、[装備と予算の異常例](tests/equipment.invalid.json)を確認できます。異常例は正常データのコピーに対する変更内容です。`semantic` が `true` の例は、形式上は正しく、実装による検査で拒否されます。

```sh
python3 sdk/check_survey.py
python3 sdk/check_survey.py --cli src/Parallax.Cli/bin/Release/net10.0/Parallax.Cli
```

2行目はビルド済みのCLIを使います。作業用コピーで港の2種類の試合と装備変更後の試合を実行してリプレイを確認し、異常例ごとに終了コード2と理由コードの一致を検査します。配布版のゲームやCLIを使うだけなら、Pythonの導入は不要です。
