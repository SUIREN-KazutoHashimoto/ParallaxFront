# Parallax Front P5　海峡合同演習の検証

[操作ガイド](../distribution/README_JA.md) ／ [部品表と作例](../sdk/06_EQUIPMENT_JA.md) ／ [P0〜P4 の受入条件](acceptance.md)

## 試し方

「合同演習」を選ぶと、64×48 セルの海峡で A1 の歩兵を近くから観戦できます。「試合を開始」を押し、右の一覧で対象を選んでください。表示を消すには H、自由移動は WASD、下降と上昇は Q と E、地形に沿う移動は G、全景は Home、追従に戻すには F を使います。歩兵の足の接地、車体の傾き、船の航跡を低い目線で確認できます。戦闘機は開始から約16秒で海峡の上を旋回します。

| 選択 | 種類 | 本体価格 | 見どころ |
| --- | --- | ---: | --- |
| A1 | 歩兵 | 20 | 歩幅と足裏の高さ、背負い荷の揺れ |
| A2 | 戦車 | 120 | 履帯の動きと車体の上下動 |
| A3 | 装甲車 | 75 | 車輪、斜面での姿勢、土煙 |
| A4 | 戦闘機 | 155 | 旋回の前後に機体が傾いて戻る動き |
| A5 | 軍艦 | 180 | 海面のうねり、船体の揺れと航跡 |

調査車、調査艇、水中探査艇、垂直離着陸機も含め、A と B に各9種類、計18体を配置しています。両陣営とも本体が740点、装備が138点、上限900点、残り22点です。制限時間90秒、目標43点で、標準の試合は tick 560 に A が42点、B が44点で終了します。

## 配置と装備の確認

1. 「初期配置」から A1 の「装備・予算」を開きます。無線機を伝令に替えると、子の受信設定が残り、価格は4点下がります。通信を外すと子の価格も引かれます。取り消すと、変更前の装備と合計に戻ります。
2. 標準の編成で上限に877を入力すると1点超過と表示され、確定できません。878なら確定できます。編集画面では予算を下げた下書きを修正できます。超過中は試合の開始と MOD 書き出しが無効です。
3. A1 の地図端末だけを外して試合を始め、1 tick 進めて「個体」に切り替えます。通知は届きますが、移動候補を取得できずに待機します。記録を開き、同じ tick でも装備と判断が再現されることを確認します。
4. 編集画面で元の4種類だけの地図に新しい種類を配置します。定義の追加、駒、装備と費用はひとつの操作で取り消し、やり直しができます。

## 情報の境界

課題の公開と消化、得点の裁定は [SurveyBoard](../src/Parallax.Core/Fields/SurveyBoard.cs) が担当します。[装備](../src/Parallax.Core/Fields/FieldGear.cs) の通信経路と受信設定を通った通知を、到着時刻に本人へ渡します。地図端末は[公開地形とその本人宛ての通知](../src/Parallax.Core/Fields/SurveyRoutes.cs)から行き先の候補を作ります。[個体の判断](../src/Parallax.Core/Fields/UnitDecision.cs)への入力は、候補の値の列と、どちらの課題を優先するかという方針だけです。世界、試合、他の駒、通知待ちの一覧への参照を渡しません。

[境界試験](../tests/Parallax.Tests/Fields/DecisionBoundaryTests.cs)では他の駒の位置と未着の行き先を変更し、到着前の判断が一致し、到着後に変わることを確認します。別人宛ての通知や到着時刻より早い通知を混ぜても候補に入りません。[装備と観戦範囲](../tests/Parallax.Tests/Fields/EquipmentProjectionTests.cs)と[固定マップの試験](../tests/Parallax.Tests/Fields/ExerciseTests.cs)も参照してください。

## 再現コマンド

[ビルド手順](../README.md)の .NET SDK と Godot .NET を使います。出力先には毎回未使用の名前を選んでください。画面検証は Linux のグラフィカルセッションで実行します。

```bash
dotnet build Parallax.Headless.slnx -c Release
PF_LARGE_MOD_TESTS=1 dotnet test Parallax.Headless.slnx -c Release --no-build
python3 -B sdk/check_survey.py --cli src/Parallax.Cli/bin/Release/net10.0/Parallax.Cli
python3 -B tools/accept-exercise.py --out artifacts/exercise-cli
tools/check-ui.sh artifacts/line-ui
tools/check-fields.sh artifacts/field-ui
tools/check-exercise.sh artifacts/exercise-ui
tools/check-exercise.sh artifacts/exercise-film --exercise-film
python3 -B tools/package.py --stage P5 --out artifacts/dist
python3 -B tools/check-package.py --stage P5 --out artifacts/dist
```

## 表現と制約

架空の3Dモデルを使う公開課題の得点競技です。実際の兵器を制御する機能、探知、誘導、交戦の処理はありません。試合の位置は従来どおり1秒10 tickの格子で決まり、表示側で姿勢と移動を補間します。波、草、土煙、接地、旋回は観戦用です。補間中の外見によって得点や通知の到着時刻は変わりません。各4秒の映像は同一マップで異なる開始時刻から撮影した5場面です。動画の30 fpsは書き出し設定です。
