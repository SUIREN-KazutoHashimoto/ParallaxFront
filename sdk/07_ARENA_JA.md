# 模擬戦の装備と判定

「模擬戦」では、公開課題を集める駒と、札を出して得点を競う端末上の分身を同時に観戦できます。端末を装備した駒だけが参加します。分身が休んでいる間も、駒は通常どおり課題を進めます。

## 同じ条件で装備を比べる

配布版の `ParallaxFront` フォルダで実行します。Windows では `./cli/Parallax.Cli` の代わりに `.\cli\Parallax.Cli.exe` を使います。各出力先には未使用の名前を指定してください。

```sh
./cli/Parallax.Cli field kits
./cli/Parallax.Cli field costs --preset arena
./cli/Parallax.Cli field generate --preset arena --out coast.json
./cli/Parallax.Cli field fit --scenario coast.json --unit A1 --kit 2 --out water.json
./cli/Parallax.Cli field run --scenario coast.json --out morning
./cli/Parallax.Cli field run --scenario water.json --out water
./cli/Parallax.Cli field arena morning --tick 29
./cli/Parallax.Cli field arena morning --tick 30
./cli/Parallax.Cli field arena morning
./cli/Parallax.Cli field arena water
./cli/Parallax.Cli field replay water --verify
```

標準の海峡には18体、公開課題98件があります。制限時間は90秒、目標は99点です。各 tick の全処理後に勝敗を決めるため、両陣営が同じ tick で目標に届く場合もあります。

| 変更箇所 | 終了 tick | A | B | 勝者 |
|---|---:|---:|---:|---|
| 標準の A1「朝の光」 | 577 | 100 | 99 | A |
| A1 の端末一式を「水の輪」に交換 | 600 | 98 | 103 | B |

A1 の携行品はどちらも「野営」です。同じ初期配置と入力を用いた再現例です。装備ごとの勝率を示すものではありません。

## 部品と取り付け先

[従来の装備と配置予算](06_EQUIPMENT_JA.md)に2つの枝を追加しました。表の各行に10種類あります。ID の末尾は `01` から `10` の2桁です。`field kits` の `parts` で名称、価格、効果、子の枠を確認できます。`kits` と `cargo` には推奨一式の構成と価格が入ります。実際の駒の総額は `field costs` で確認します。

| 画面の項目 | ソケットのパス | ID の例 | 役割 |
|---|---|---|---|
| 端末 | `arena` | `arena-01` | 分身を作り、基礎値を補正します。 |
| デッキ | `arena/deck` | `deck-01` | 5枚の札の並びを定めます。 |
| チャーム | `arena/deck/charm` | `charm-01` | 特定の条件で札を強化します。 |
| セル | `arena/cell` | `cell-01` | EN 上限や充電量などを変えます。 |
| ベスト | `arena/vest` | `vest-01` | HP や守りなどを変えます。 |
| 思考チップ | `arena/mind` | `mind-01` | 札の選び方を定めます。 |
| 収納 | `pack` | `pack-02` | 3D の収納具を取り付けます。 |
| 寝具など | `pack/roll` | `roll-04` | 収納に寝具やシートを取り付けます。 |
| 補給品 | `pack/supply` | `supply-06` | 食料や水筒などを持たせます。 |
| カバー | `pack/cover` | `cover-05` | 色や柄だけを変えます。 |

```sh
./cli/Parallax.Cli field equip --scenario coast.json --unit A1 --socket arena/deck/charm --part charm-05 --out stone.json
./cli/Parallax.Cli field equip --scenario stone.json --unit A1 --socket pack/cover --part cover-03 --out blue.json
./cli/Parallax.Cli field fit --scenario blue.json --unit A1 --kit 7 --pack 8 --out both.json
./cli/Parallax.Cli field fit --scenario both.json --unit A1 --kit none --out pack-only.json
./cli/Parallax.Cli field costs --scenario pack-only.json
```

- `field fit` は指定した枝全体を交換します。番号は1〜10です。指定を省いた枝は保持し、`none` は指定した枝を子ごと外します。
- `field equip` は1か所を交換します。互換性のある子を引き継ぎます。取り外した枝の費用は全額戻ります。親のない子や、異なる枠の部品は配置できません。
- `equipment` は `rig` を根に持つ木です。`rig → arena-01 → deck-01 → charm-01` が4階層の例です。装備を省略したときは従来の標準装備になります。
- 本体、通常装備、端末、携行品、子孫をすべて陣営の予算に含めます。海峡の標準予算は各1,450点です。A は1,373点、B は1,365点を使います。A1 は本体20、通常装備20、端末一式34、携行品16の合計90点です。カバーにも価格があります。
- 収納と携行品は端末なしでも表示できます。性能の補正は分身に限られます。装備は準備中に確定し、試合中は固定されます。

## 自分の手を選ぶ

1 tick は0.1秒です。始動時刻を迎えた端末は、tick 30 から30 tick ごとに自分の手を提出します。選択関数 `ArenaDecision.Explain` の引数は自分の装備から決まる `ArenaProfile` と自分の直前の `ArenaState` の2つです。盤面、他の駒、組み合わせ、未公開の課題、観戦画面を参照する経路はありません。

基礎値は HP 66、EN 6、強さ13、守り1、充電1、回復9です。端末、セル、ベスト、携行品の補正を加えます。デッキがなければ「光波葉波光」を使い、チップがなければ先頭の札を繰り返します。初期 HP と EN は上限値です。

| 手 | 消費 EN | 強さの加算 | 有利な相手 |
|---|---:|---:|---|
| 光 | 4 | 3 | 葉 |
| 波 | 3 | 1 | 光 |
| 葉 | 2 | 0 | 波 |
| 回復 | 0 | 札を休む | なし |

HP が0なら復帰のために一回休みます。EN が2未満なら回復を選びます。チップの方針を適用した後も EN が足りない場合は回復します。札を実際に出した回数だけデッキの読み出し位置が進みます。

| チップ | 選び方 |
|---|---|
| 順送り、逆送り | 左から、または右から順番に読みます。 |
| 一枚飛ばし、二連奏 | 1枚ずつ飛ばすか、同じ位置を2回ずつ使います。 |
| 温存、立て直し | EN が2以下のとき、または HP が35%以下で前回が回復以外のときに回復します。 |
| 節約、交互奏 | 順送りの位置から、使える札または前回と違う札を探します。 |
| 折り返し、全開 | 両端で進む方向を変えるか、満充電時に消費の大きい札を優先します。 |

## 同時判定と得点

手の提出が終わると、審判が陣営と席順とラウンド番号から組み合わせを決めます。人数の多い2陣営から1人ずつ選び、同数の場合の優先順と最初の席を毎回ずらします。2陣営が同数で参加者が固定なら、ひと巡りで相手全員と1回ずつ当たります。

1. 両者の判定前の値を使います。札の強さは「分身の強さ ＋ 札の加算 ＋ チャームの加算 ＋ 相性」です。相性は有利で +8、不利で −7、その他は0です。
2. 相手が札を出した場合、自分の HP 減少量は「相手の札の強さ − 自分の守り」で、最小2です。相手が回復なら減少量は0です。自分が回復を選んだ場合は回復量を同時に加え、最後に HP を0から上限の範囲に収めます。
3. 札を使ったときは EN 消費後に充電します。回復時は EN が全快します。HP が0になった分身がいれば、相手が3点を得ます。同時 KO は双方が3点です。次の判定で休んだ分身は HP と EN が全快します。相手のいない分身や復帰中の相手と組んだ分身は、札も EN も使いません。
4. 公開課題点と模擬戦点を足し、目標点または制限時間で判定します。最高点が同じなら引き分けです。

## 観戦と記録

「全体」では確定後の対戦表を表示します。陣営・個体の視点には対戦表を渡しません。端末が受け取る結果には自分の手、選択理由、HP、EN、得失点に関する集計が入り、相手の ID や座標は入りません。`field arena` は記録全体を検証してから、指定した tick の全体観戦用の結果を返します。

記録は `survey-v1`、形式3です。P5 の合同演習と分岐記録を引き続き再生できます。端末も携行品もない試合では以前の状態とイベントのバイト列を保ちます。新しい部品を含む記録を旧ビルドとして読み込むことはできません。イベントの読み書きでは元の64 MiB に「装備した端末数 × 最大ラウンド数 × 320 バイト」を加えた範囲で、各行の内容とハッシュを照合します。

固定マップの配布用パックは `pf.arena`、プロファイルは `arena` です。固定マップを生成する場合は `field generate --preset arena` を使用します。自作レシピの `generation.preset` の値は従来どおりです。
