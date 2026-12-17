# P7　大規模戦の編成とシナリオ

`operation-v1` の編成は [JSON ファイル1つ](contracts/operation.scenario.schema.json) で保存・交換できます。ゲーム内で「初期編成」→「読込」から JSON を選び、「編成を適用」を押すと新しい試合が始まります。「編成を保存」で別の名前を付けておけば、元のデータを後で比較できます。

## 標準編成から始める

配布版の `ParallaxFront` フォルダーで実行してください。Windows では `./cli/Parallax.Cli` を `.\cli\Parallax.Cli.exe` に読み替えてください。`--out` には毎回、新しいファイル名を指定します。

```sh
./cli/Parallax.Cli operation generate --out coast.json
./cli/Parallax.Cli operation validate coast.json
./cli/Parallax.Cli operation cost coast.json
./cli/Parallax.Cli operation catalog
```

初期配置には各陣営に歩兵800人、地上車両80両、航空機40機、艦艇16隻が含まれます。`teams` の `units` は本体数、`people` は歩兵と乗員を合わせた人数です。陣営別の内訳は `breakdown`、使用額は `cost`、残額は `remaining` で確認できます。編集後は歩兵を減らして他の種類に振り替えることもできます。

`catalog` は本体の一覧 `bodies` と部品の一覧 `parts` を返します。各本体の `gear` が標準装備、`families` が子部品を含む対応分類です。各部品の `price` は単価、`weight` は重量、`power` と `capacity` は分類ごとに作用の異なるゲーム内の値です。使える本体と部品はゲーム内蔵のカタログで決まります。

## 小さな編成で交換を試す

次の例を UTF-8 の `pair.json` として保存してください。歩兵2人で編成データの読み込みと予算計算を試せます。

```json
{
  "ruleset": "operation-v1",
  "budget": 45,
  "roster": [
    {
      "id": "A1", "team": 0, "kind": "Infantry", "x": 1200, "z": 2048,
      "gear": [
        {"id": "r", "part": "radio-2", "count": 1, "children": [
          {"id": "chip", "part": "relay-2", "count": 1, "children": []}
        ]},
        {"id": "m", "part": "map-2", "count": 1, "children": [
          {"id": "card", "part": "memory-2", "count": 1, "children": []}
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

`operation cost pair.json` の計算結果は A が45点、B が29点です。A の内訳は本体20点、通信端末と子部品が5＋4点、地図端末と子部品が5＋3点、救急品が4点×2個です。A の `chip` の `part` を `relay-1` に変更すると44点になり、1点余ります。B の装備には影響しません。

- `id` は装備の個体を区別する名前です。英数字・ハイフン・下線の1～48文字で、同じ本体内では階層をまたいで一意にします。同型の装備を別々に交換する場合は、異なる ID で2件登録してください。
- `part` はカタログの部品 ID です。末尾は `-1`～`-5` で、それぞれ軽量、標準、拡張、強化、複合の各型を表します。
- `count` は通常1です。`medical`、`repair`、`supply`、`ammo`、`shell`、`grenade`、`smoke`、`flare`、`mine` は1～99のパック数を指定できます。パックの価格と重量は数量分を加算します。
- `gear` は直付けの装備を最大32件、`children` は親ごとに最大8件まで指定できます。直付けの装備を1段目として最大4段までの形式です。組み合わせにより、許可される段数はさらに少なくなります。子部品のない場合も空配列 `[]` を書きます。例えば、`radio` の子には `relay`、`map` の子には `memory`、`power` の子には `cell` を付けられます。

## ファイルの条件

| キー | 省略時 | 条件 |
|---|---:|---|
| `roster` | 必須 | 両陣営合計で2～8,192体、各陣営に1体以上 |
| `budget` | 250,000 | 各陣営に同額を配分。1～1,000,000点 |
| `seconds` | 900 | 制限時間。1～3,600秒 |
| `holdSeconds` | 30 | 目標の連続確保時間。1～3,600秒 |
| `seed` | 42 | 0～2,147,483,647の整数 |
| `size` | 4,096 | 4,096固定。1辺の長さはゲーム内のメートル単位 |
| `ruleset` | `operation-v1` | `operation-v1` 固定 |

`roster` の各要素には例の6項目すべてを指定します。本体の `id` は先頭を英字にして、英数字・ハイフン・下線の1～48文字で両陣営を通じて一意にします。`team` は攻撃側が0、防衛側が1です。`kind` はカタログの表記をそのまま使います。配列順も試合の入力に含まれます。同じ配置から比較するときは順序を保ってください。

`x` と `z` の範囲はともに0以上4,096未満です。地上の `z` は2,560以下、水上・水中は2,560より大きい値にします。空中のユニットにはこの海岸線による制限がありません。同一層の同じ座標には2体置けません。

ファイル上限は64 MiBです。未知の項目や同じキーの重複は取り除いてください。スキーマの検査後に `operation validate` を実行すると、ID の重複、配置、親子の互換性、積載量、陣営ごとの総予算も確認できます。負荷試験用の `operation generate --stress 4096 --out stress.json` では4,096体は両軍の合計です。既存の `survey-v1` 用 MOD は従来の `field` コマンドで扱ってください。

## 同じ試合を再現する

```sh
./cli/Parallax.Cli operation run --scenario coast.json --out coast.pfop
./cli/Parallax.Cli operation replay coast.pfop --verify
./cli/Parallax.Cli operation replay coast.pfop --tick 300
./cli/Parallax.Cli operation branch coast.pfop --tick 300 --support 0 --out branch.pfop
./cli/Parallax.Cli operation replay branch.pfop --verify
```

1秒は10 tick です。30秒の時点から分岐する上の例では、攻撃側の支援方針を変更します。記録ファイル `.pfop` には初期編成、方針の変更、イベントと検証用の情報が入ります。再生時は初期編成から再計算し、記録を照合します。編集したい場合は編成 JSON を変更し、別の試合として保存してください。
