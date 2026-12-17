# 装備の組み替えと配置予算

`survey-v1` の[固定格子](04_SURVEY_SDK_JA.md)では、同じ種類のユニットにも別々の装備を指定できます。陣営ごとに、本体と装備の合計が予算に収まるように編成してください。ここでは、公開された課題に向かう調査競技を扱います。

P6 以降は `rig` に `arena` と `pack` の枝も取り付けられます。両方とも任意です。100種類の部品の選び方と模擬戦の判定は [模擬戦の装備と判定](07_ARENA_JA.md) に記載しています。

## まず費用を見る

配布版の `ParallaxFront` フォルダで実行します。Windows の PowerShell では、実行ファイルを `.\cli\Parallax.Cli.exe` に置き換えてください。`--out` には未使用のファイル名またはフォルダ名を指定します。

```sh
./cli/Parallax.Cli field costs --preset exercise
./cli/Parallax.Cli field generate --preset exercise --out exercise-copy.json
./cli/Parallax.Cli field validate exercise-copy.json
```

`exercise` は標準パック `pf.exercise` の固定格子です。配布版の原本は `sdk/mods/pf.exercise/scenarios/exercise.json`、ソース版の原本は `content/mods/pf.exercise/scenarios/exercise.json` にあります。`--preset exercise` を使う際は、地形のシード、寸法、駒数などの生成オプションは省いてください。自作の `generation.preset` には `ground`、`sea`、`integrated` のいずれかを指定します。

`field costs` の `teams` には陣営ごとの予算 `budget`、使用額 `spent`、残額 `remaining` が出ます。標準の `exercise` では各陣営に9種類を1駒ずつ配置し、予算900点のうち878点を使います。`units` では各駒の本体価格 `body`、装備価格 `parts`、合計 `total` と実際の装備 `equipment` を確認できます。`catalog` が部品の一覧です。

固定格子では `unitCatalog` に埋め込んだユニット定義を使います。`pf.exercise/units/` の5種類を自作レシピから参照する場合は、マニフェストの `requires` に `pf.exercise` の版 `1.0.0` を追加し、レシピの `unitCatalog` に `pf.exercise:infantry` などの修飾 ID を指定します。

## 調査艇の部隊章を替える

[港の固定格子](mods/demo.harbor/scenarios/harbor-grid.json)には、同じ型の調査艇 A1 と B1 が1隻ずつあります。両方とも本体45点と標準装備15点で、1隻60点です。次の操作は元のファイルを残し、変更のたびに新しい固定格子を保存します。

```sh
./cli/Parallax.Cli field budget --scenario sdk/mods/demo.harbor/scenarios/harbor-grid.json --team A --limit 65 --out harbor-65.json
./cli/Parallax.Cli field equip --scenario harbor-65.json --unit A1 --socket trim --part pennant --out harbor-flag.json
./cli/Parallax.Cli field equip --scenario harbor-flag.json --unit A1 --socket trim/badge --part wave --out harbor-wave.json
./cli/Parallax.Cli field costs --scenario harbor-wave.json
```

A1 に部隊章3点と波模様2点を加えたので、A の使用額は65点、残額は0点です。B1 は60点のままです。A1 の装備は[この JSON](tests/equipment.valid.json)と同じになります。外観だけの変更なので、ここで試合を実行すると元と同じく tick 7 に引き分けます。

次に B1 の通信と地図を外して、受け取る通知と動きの変化を確かめます。

```sh
./cli/Parallax.Cli field equip --scenario harbor-wave.json --unit B1 --socket link --part none --out harbor-chart.json
./cli/Parallax.Cli field equip --scenario harbor-chart.json --unit B1 --socket map --part none --out harbor-empty.json
./cli/Parallax.Cli field costs --scenario harbor-empty.json
./cli/Parallax.Cli field run --scenario harbor-empty.json --out harbor-empty-record
./cli/Parallax.Cli field replay harbor-empty-record --verify
```

B1 は装備0点、合計45点です。課題の通知を受け取らず出発地点にとどまります。A1 はブイに着き、tick 7 に A が2点を得て勝ちます。

`--socket` は下表の取付先です。空の枠には親から順に取り付けます。たとえば `link` が空なら、先に `radio` を付け、その後で `link/channel` に `all` を付けます。親の交換時には、新しい親に取り付けられる子だけを残します。`radio` を `courier` に替えると通知の種類は維持されます。`--part none` は親とその下の部品をまとめて外します。`none` は CLI 用の指定であり、JSON の部品名には使えません。

## 本体価格と移動間隔

[ユニット定義](contracts/survey.unit.schema.json)の `shapeId` が本体価格を決めます。`stepTicks` は次の行動までの間隔で、10 tick が1秒です。最初の行動は `max(1, readyTick)` で、その後は `stepTicks` ごとに行動します。

| 表示名 | shapeId | layer | stepTicks | 本体価格 |
|---|---|---|---|---:|
| 調査車 | `truck` | `ground` | 1〜10 | 30 |
| 歩兵 | `infantry` | `ground` | 1〜60 | 20 |
| 戦車 | `tank` | `ground` | 1〜30 | 120 |
| 装甲車 | `carrier` | `ground` | 1〜30 | 75 |
| 調査艇 | `boat` | `surface` | 1〜10 | 45 |
| 軍艦 | `ship` | `surface` | 1〜30 | 180 |
| 水中探査艇 | `sub` | `underwater` | 1〜10 | 50 |
| 垂直離着陸機 | `vtol` | `air` | 1〜10 | 65 |
| 戦闘機 | `jet` | `air` | 1〜10 | 155 |

## 駒ごとに装備を設定する

[固定格子のスキーマ](contracts/survey.scenario.schema.json)で、`roster` の各要素に `equipment` を指定します。次は通常課題だけを受け取る構成です。`equipment` の値として使ってください。装備は合計8点です。

```json
{
  "part": "rig",
  "children": [
    {"part": "courier", "children": [{"part": "regular", "children": []}]},
    {"part": "chart", "children": []}
  ]
}
```

| 取付先 | 部品と価格 | 役割 |
|---|---|---|
| 根 | `rig` 0点 | 装備全体をまとめます。 |
| `link` | `radio` 6点、`courier` 2点 | 無線機は追加遅延0 tick、伝令は追加遅延12 tickです。 |
| `link/channel` | `all` 5点、`regular` 2点、`bonus` 3点 | 両方、通常課題 `collect` のみ、ボーナス課題 `bonus` のみの順です。 |
| `map` | `chart` 4点 | 受信した課題への経路を使えるようにします。 |
| `trim` | `stripe` 1点、`pennant` 3点 | 外観の帯または部隊章です。 |
| `trim/badge` | `sun` 2点、`wave` 2点 | 部隊章に付ける太陽または波の模様です。 |
| `arena` | `arena-01` 〜 `arena-10` | 模擬戦の分身を作ります。 |
| `pack` | `pack-01` 〜 `pack-10` | 収納と携行品を表示します。 |

- 根は必ず `rig` です。各部品には `part` と `children` を書き、子がない場合も `"children": []` とします。部品名は大文字と小文字を区別します。価格や取付先は本体側で決まります。
- 各枠は空でも構いません。1枠につき最大1部品です。兄弟の順序は自由です。たとえば `radio` と `courier` は同じ枠を使うため併用できません。`stripe` は子を持てません。
- `equipment` の省略時と `null` 指定時は、`radio` に `all` を付け、`chart` を備えた標準装備15点です。空にするには `{"part":"rig","children":[]}` を明記します。個別に装備を書いた場合、省いた枠は空になります。

### 何が駒に届くか

公開と消化の通知は同じ経路を通ります。`link` か `link/channel` が空の駒には、どちらの通知も届きません。陣営の別の駒に届いた内容も、そのまま当人の判断には使えません。上の例で `delayTicks` が2なら、tick 0 の通常課題の公開通知は tick 14 に届きます。ボーナス課題の通知は届きません。`field costs` の `regularDelay` と `bonusDelay` は各通知の合計遅延を示し、受信対象外なら `null` です。

地図を外しても通知は届きます。地図がない駒は行動時に `no-chart` で待機します。地図があっても自分が向かえる課題の通知がなければ `no-task` で待機します。得点は別途判定します。始動済みで、対象の層と課題の場所が一致すれば、通知を受け取っていない駒でも得点できます。

## 予算と検証

`teams` の各要素に `budget` を0〜1000000の整数で指定します。固定格子で省略または `null` の場合は、旧データとの互換性のため100000点になります。空の盤面は各陣営900点、レシピの生成時は各陣営 `max(900, 80 × countPerTeam)` 点です。生成後に駒を増やしても予算は増えません。

陣営ごとに `roster` にある全駒の本体と、子を含む全装備の価格を合計します。固定配置の駒や始動前の駒も含めます。未使用の配置候補 `slots` は無料です。上限と同額なら配置できます。予算を下げて超過した下書きは、装備を外すなどして使用額を減らせます。超過中は試合開始や MOD 書き出しができません。CLI の `field budget` と `field equip` は検証に合格した固定格子だけを保存します。

| CLI の理由コード | 確認する箇所 |
|---|---|
| `BUDGET` | 陣営の予算が範囲内か、固定配置や子部品まで含めて収まるかを確認します。例の A の上限を65点から64点に下げると、このエラーになります。 |
| `EQUIPMENT` | 部品名、親子関係、枠の重複を確認します。例えば `link/channel` に `wave` は置けません。 |
| `BAD_SHAPE` | 必須の `children` の欠落や、独自の `price` など未定義の項目を確認します。 |
| `FIELD` | 形状と層の組み合わせや `stepTicks` の範囲を確認します。 |

[異常例](tests/equipment.invalid.json)は正常な港の作例に対して1か所ずつ変更を加える形式です。スキーマでは部品の構成や数値の範囲を調べ、CLI では合計費用と予算の関係も検証します。[検査の実行手順](04_SURVEY_SDK_JA.md)を参照してください。
