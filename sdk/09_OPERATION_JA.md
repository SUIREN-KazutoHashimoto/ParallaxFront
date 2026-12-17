# P8　統合作戦の編成、方針選択、再生

標準の統合作戦は `operation-v2` で始まります。シナリオは [編成用 JSON スキーマ](contracts/operation.scenario.schema.json) に従って交換できます。LLM の利用は任意です。シナリオの読み込みだけで外部通信が始まることはありません。

## 標準編成を調べる

配布版の `ParallaxFront` フォルダーで実行します。Windows では `./cli/Parallax.Cli` を `.\cli\Parallax.Cli.exe` に読み替えてください。`--out` には未使用のファイル名を指定してください。

```sh
./cli/Parallax.Cli operation generate --out coast.json
./cli/Parallax.Cli operation validate coast.json
./cli/Parallax.Cli operation cost coast.json
./cli/Parallax.Cli operation catalog
```

標準編成は各陣営に歩兵800人、地上車両80両、航空機40機、艦艇16隻の計936体です。歩兵の一部には地雷、発煙弾、照明弾、携行ロケット、擲弾発射器を割り当てています。各陣営の予算は250,000点です。

`cost` の出力では陣営ごとに `units` が本体数、`people` が乗員を含む人数、`cost` が使用額、`remaining` が残額、`breakdown` が本体別の内訳です。

`catalog` で本体21種と装備50分類・250品目を調べられます。`bodies` の `gear` は本体ごとの標準装備です。実際に配られた装備は生成した JSON の `roster` で確認してください。`roots` は本体に直接取り付けられる部品の分類、`children` は親の分類ごとに選べる子部品の分類です。装備の単価は `parts` の `price`、重量は `weight` で確認できます。

## 試合中の装備と情報

- `operation-v2` では取り付け位置の ID ごとに在庫、受信 tick、損傷を記録します。親の故障はその子にも影響します。弾薬の補給で、既に切り離した地雷、手投げ弾、ミサイルが再出現することはありません。編成画面と同じ初期集計には C# の `Operation.EvaluateV2` を使います。
- 審判が接触と観測を処理し、受信時刻を過ぎた観測のみを判断に使います。地雷は設置から20 tick 後に有効になります。投擲物は地面や建物との接触で反発し、発煙・照明は時間とともに消えます。煙のある区画は新しい観測を遮ります。
- 搭載架のミサイルに子レーダーを取り付けると、射出後も遅れて届く位置情報で飛行を更新できます。子レーダーを外すと新しい観測を受け取れません。最後の情報が古くなった場合も、最後に受信した位置だけを使います。
- 全体観戦の `OpView.Objects` は現在の物体、`ObjectEvents` は直近30 tick の履歴です。制限視点では物体一覧は空になり、視点内の使用者による設置・投擲・発射の開始だけを匿名化して表示します。独立した物体の追従は全体観戦で利用できます。

## 装備を入れ替える

次の例を UTF-8 の `pair.json` として保存してください。2人の歩兵で費用と親子関係を確認できます。

```json
{
  "ruleset": "operation-v2",
  "budget": 53,
  "roster": [
    {
      "id": "A1", "team": 0, "kind": "Infantry", "x": 1200, "z": 2048,
      "gear": [
        {"id": "r", "part": "radio-2", "count": 1, "children": [
          {"id": "chip", "part": "relay-2", "count": 1, "children": []}
        ]},
        {"id": "bag", "part": "pack-2", "count": 1, "children": [
          {"id": "m", "part": "mine-2", "count": 1, "children": []},
          {"id": "g", "part": "grenade-2", "count": 1, "children": []}
        ]},
        {"id": "aid", "part": "medical-2", "count": 2, "children": []}
      ]
    },
    {
      "id": "B1", "team": 1, "kind": "Infantry", "x": 2900, "z": 2048,
      "gear": [
        {"id": "r", "part": "radio-2", "count": 1, "children": [
          {"id": "chip", "part": "relay-2", "count": 1, "children": []}
        ]}
      ]
    }
  ]
}
```

`./cli/Parallax.Cli operation cost pair.json` で、A は53点、B は29点になります。A は本体20点、通信端末と子部品が5＋4点、携行装備と地雷・グレネードが5＋7＋4点、救急品が4点×2個です。A の `chip` だけを `relay-1` に交換すると52点に下がります。

- 本体の `id` は両陣営を通じて一意とし、先頭を英字にします。装備の `id` は本体ごとに全階層で一意にします。どちらも半角英数字、ハイフン、下線の1～48文字です。
- `part` はカタログの部品 ID です。`count` は通常1です。`stackable` にある分類では1～99のパック数を指定できます。費用と重量は子部品まで含め、数量に応じて加算されます。
- `gear` は最大32件、各装備の `children` は最大8件です。直付けを1段目として4段まで記述できます。親子の互換性と積載量も満たしてください。子部品がない場合も `[]` を指定します。

航空機では、架台 `rack` に空対空ミサイル `aam` を付け、さらにその子に `radar` を取り付けられます。誘導に使えるのはコンポーネントを通った時刻付きの観測情報で、更新が途絶えると追跡を失います。

## 配置と検証

`roster` は両軍合計2～8,192体で、攻撃側の `team` は0、防衛側は1です。各陣営に1体以上を置きます。`kind` はカタログと大文字・小文字を合わせます。`x` と `z` は0以上4,096未満で、地上は `z` が2,560以下、水上・水中は2,560より大きい場所に置きます。空中は海岸線の制約を受けません。同じ層の同一座標には複数の本体を置けません。

| 項目 | 省略時 | 条件 |
|---|---|---|
| `ruleset` | `operation-v1` | P8 では `operation-v2` を明記します |
| `budget` | 250,000 | 各陣営1～1,000,000点 |
| `seconds` | 900 | 制限時間1～3,600秒 |
| `holdSeconds` | 30 | 連続確保時間1～3,600秒 |
| `seed` | 42 | 0～2,147,483,647の整数 |
| `size` | 4,096 | 4,096固定 |

シナリオは最大64 MiBです。未知の項目や重複したキーは使えません。スキーマで形式を確認した後に `operation validate` を実行し、重複、配置、装備の互換性、積載量、予算を検査してください。

## 初期配置と途中の方針を選ぶ

次の例は送信回数を0にして、外部通信なしで方針を維持する処理と記録を確認します。1秒は10 tick です。試合開始1秒後の選択は `result.plans` に `keep` と記録されます。

```sh
./cli/Parallax.Cli operation run --scenario coast.json --phase-a openai --phase-seconds 1 --max-calls 0 --until 310 --out coast.pfop
```

**次の例では OpenAI API の利用料が発生する場合があります。** 配布フォルダーの `LLM_JA.md` に従い、各プレイヤーが自分の環境に API キーを設定します。キーはコマンド、シナリオ、MOD に記載しないでください。`local:1b` は手元の Ollama に導入済みのモデル名に置き換えてください。

```sh
./cli/Parallax.Cli operation run --scenario coast.json --place-a openai --place-b ollama --model-b local:1b --phase-a openai --phase-seconds 3,10 --max-calls 4 --max-output-tokens 8192 --out mixed.pfop
```

- 陣営ごとに初期配置を `--place-a`、`--place-b`、途中の方針を `--phase-a`、`--phase-b` で指定します。各指定には `openai` または `ollama` を選びます。省略した役割では LLM を呼び出しません。
- OpenAI の既定モデルは `gpt-4.1-mini` で、`--openai-model-a`、`--openai-model-b` で変更できます。Ollama では対象側の `--model-a`、`--model-b` が必要です。`--port` は Ollama 専用で既定は11434です。
- `--phase-seconds` には試合開始からの秒数を、1以上で制限時間以内の整数で重複なく昇順に指定します。方針の指定と併用してください。既定の待ち時間は `--timeout 60` 秒、両陣営を通じた送信上限は `--max-calls 12` 回、OpenAI の出力上限は `--max-output-tokens 8192` です。

初期配置の入力は自陣営の分類別の数と選択可能な候補です。歩兵、車両、航空機、艦艇の順に、配置順の維持を0、反転を1、半周移動を2で記録します。候補は編成に応じて絞られ、選択後も同じ陣営、同じ分類、同じ層で占めていた場所だけを使います。初期配置に失敗した場合は試合を開始しません。

途中の方針選択には自陣営に許された情報の集計を渡します。世界の状態を直接参照する権限は与えません。選択肢は現状維持の `keep`、通常の `normal`、支援の `support` です。通信失敗や回数上限に達した場合は現在の方針を維持します。`calls` と `usage` で送信回数と結果、`result.plans` で判定時刻、陣営、用途、提供元、モデル識別用のハッシュ、判定理由、選択、トークン数を確認できます。

## 再生と互換性

```sh
./cli/Parallax.Cli operation replay coast.pfop --verify
./cli/Parallax.Cli operation replay coast.pfop --tick 300
./cli/Parallax.Cli operation branch coast.pfop --tick 300 --support 0 --out branch.pfop
./cli/Parallax.Cli operation replay branch.pfop --verify
./cli/Parallax.Cli operation generate --ruleset operation-v1 --out legacy.json
```

上の例は30秒地点から攻撃側の支援方針を変えて分岐します。再生・検証では保存した選択を使い、LLM への問い合わせを行いません。`operation-v2` の記録は `.pfop` の `match.json` で `format` が2です。`directives.json` に方針の変更と選択記録、`events/` にイベントと作戦中のオブジェクトの記録が入ります。

`result.objectEvents` はオブジェクトのイベント総数、`result.objectHistory` は種類別の集計です。たとえば地雷の設置は `plant`、作動可能な状態への移行は `armed`、グレネードなどの投擲は `throw`、ミサイルの発射は `launch`、誘導情報の更新は `update` と記録されます。

[P7 の編成](08_OPERATION_JA.md) と既存の記録も読み込めます。P7 用の標準編成を新規生成するときは上の最終行のように `--ruleset operation-v1` を指定します。`--scenario` を指定する場合はファイルの `ruleset` が使われるため、`--ruleset` と併用できません。統合作戦の LLM 指定は `operation-v2` で利用できます。
