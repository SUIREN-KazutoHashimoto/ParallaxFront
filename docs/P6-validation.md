# Parallax Front P6　装備と模擬戦の検証

起動後に「模擬戦」を開くと、陣営ごとに9種類の駒と分身が参加します。各駒の装備は「初期配置」→「装備・予算」で変更できます。分身は3秒ごとに光・波・葉の札を選ぶか、回復を選びます。課題点と模擬戦点の合計で勝者を決めます。遊び方は[配布ガイド](../distribution/README_JA.md)、部品の親子関係と判定式は[模擬戦の仕様](../sdk/07_ARENA_JA.md)をご覧ください。

## 装備だけを替える試験

ほかの17体と地形、公開課題、陣営予算を同じにして A1 の装備だけを変更しました。標準の A1 は本体20点、通常装備20点、模擬戦の一式34点、携行品16点です。全体の予算は各1,450点です。

| A1 の端末一式 | 携行品 | A1 の費用 | A 陣営費用 | 終了 tick | A 得点 | B 得点 | 勝者 |
|---|---|---:|---:|---:|---:|---:|---|
| 朝の光 | 野営 | 90 | 1,373 | 577 | 100 | 99 | A |
| 水の輪 | 野営 | 87 | 1,370 | 600 | 98 | 103 | B |
| 木々の歌 | 野営 | 99 | 1,382 | 577 | 94 | 99 | B |
| 木々の歌 | 昼食 | 99 | 1,382 | 570 | 101 | 88 | A |
| 端末なし | 野営 | 56 | 1,339 | 600 | 92 | 100 | B |

「木々の歌」の2例では、携行品の価格はどちらも16点です。「野営」は HP +12、EN −1、回復 +1、「昼食」は HP +4、EN +2、回復 +3 です。選択した手と分身の復帰時期が変わると、その後の得点にも差が出ます。

Linux x64 配布版で端末10通りと携行品10通りの全100組を実行し、記録を検証しました。計58,870状態、A の勝利45件、B の勝利55件、引き分け0件でした。A1 の総費用は80〜105点です。全組で A1 以外の初期条件、費用、部品別補正、KO の集計を確認しました。各試合が続いている区間では、模擬戦の結果と終了イベントを除く履歴が各 tick で一致しました。この配置の試験結果をほかのコースに一般化することはできません。

別配布の `ParallaxFront-P6-replays.zip` では携行品を「野営」に固定し、端末10一式と端末なしの記録、初期配置、部品表を収録しました。ZIP から展開した11試合、計6,484状態を両方の配布 CLI で再計算しました。Linux では新しい保存先に11試合を置き、一覧から標準の記録を開いて tick 0 → 30 → 0 → 30 と移動しました。全ファイルの内容は操作前と同一でした。

## 情報の範囲と判定

- [手の選択](../src/Parallax.Core/Fields/ArenaDecision.cs)が受け取るのは、装備から計算した自分の性能と自分の前回の状態です。引数の各項目は整数と文字列です。相手、盤面、セッション、全体観戦のデータや問い合わせ用の関数を渡しません。
- [審判](../src/Parallax.Core/Fields/ArenaReferee.cs)は手が確定した後で、双方の判定前の値から同時に結果を計算します。同時 KO、回復、休み、復帰、始動境界、人数差、複数陣営、順序の入れ替えを検証しました。組み合わせには席順、陣営、ラウンドだけを使います。個体と陣営の表示に対戦表は含まれません。
- [CLI 受入試験](../tools/accept-arena.py)では標準と装備交換後の合計702件の判定について、直前の状態と装備から選択を別実装で照合し、得点を集計しました。端末のない旧合同演習に判定は発生しませんでした。
- [連続試験](../tests/Parallax.Tests/ArenaRulesTests.cs)では推奨一式の組み合わせ100通りで、それぞれ1,200ラウンドを進めました。HP・EN の範囲、KO と離脱、得点の整合性を確認しました。[記録の試験](../tests/Parallax.Tests/ArenaLedgerTests.cs)では1,024体、280ラウンド、286,720件の受領記録を含む64 MiB 超のイベント列を保存、検証しました。
- 判定前に非公開の配置を変える試験、個体に届かない課題を変える試験、途中復元・分岐後の比較を実施しました。関係のない相手の装備や位置を変更しても、初手は同じでした。得点改変や旧ビルドを装った新装備の記録は拒否しました。

## ビルドと受入結果

記録互換ビルドは `pf-0.4.0-p6.1` です。コミット `b501dcb` を空のディレクトリに展開してビルドしました。ソース ZIP は全組比較の検査ツールと本記録を追加した版です。環境は Debian GNU/Linux 13 x64、.NET SDK 10.0.405、同梱ランタイム 10.0.16、Godot 4.8 stable .NET です。

| 対象 | 確認結果 |
|---|---|
| Release と自動テスト | 画面なしの構成と Godot クライアントは警告0、エラー0です。大規模試験を含む418件が成功し、失敗とスキップは0件でした。 |
| MOD と SDK | 9種類の形状、従来294通りと追加298通りの装備構成、既存の異常例53件と追加49件の拒否理由を検査しました。部品表は根1件、既存10件、新規100件です。 |
| 配布版 | Linux x64 と Windows x64 の ZIP は各534ファイルです。両方で直線コース、広域マップ、編集、配置、作戦、分岐、連続実行、合同演習、模擬戦の9組が成功しました。模擬戦は各43コマンド、3試合、1,740状態です。 |
| 相互再生 | 10条件を両方向に交換し、往復20件、片方向あたり3,243状態が一致しました。破損コピーは両方で拒否しました。 |
| Linux 画面版の記録 | 直線コース5件、広域マップ9件、合同演習2件、模擬戦1件の計17件、3,117状態を両方で照合しました。512体の試合では画面版と CLI が122状態すべてで一致しました。 |
| 旧記録 | P1 から順に3、4、6、17、27件の計57件、13,165状態を Linux 配布版で再生しました。分岐9件を含み、元のファイルは変化していません。 |
| 追加条件 | 地形条件を変えた18マップ3,754状態と、追加マップ「双岬湾」の朝・夕・雨3,003状態を Linux 配布版で再現しました。 |

## 画面操作の検査

Linux と Wine 上の Windows で、配布 ZIP のゲームをそれぞれ仮想画面で起動しました。マウスとキーボードで装備を開き、携行品の全体・接写を確認し、A1 の端末一式を「水の輪」に変更しました。A の予算を1,369点にすると適用できず、1,370点にすると適用できました。確定後に「次の判定」、L、H、4倍速を使い、tick 600、A 98点、B 103点で終了しました。画面15か所の比較と保存後の601状態の照合が両方で成功しました。識別子が入る目録と結果を分けて照合し、初期状態、イベント、チェックポイントなど残り50ファイルも個別のハッシュが一致しました。

Windows の画面版が保存した17試合も Linux の配布 CLI で再計算し、対応する Linux 画面版の試合と照合しました。

同じソースの Linux Debug と Windows ExportDebug では、模擬戦127項目、合同演習49項目、直線コース54項目、広域マップ240項目がそれぞれ成功しました。件数は撮影確認を含みます。全124画面のうち、PNG がバイト単位で一致したのは67画面です。日時や試合 ID を含む記録一覧などで差があります。模擬戦33画面の最小 SSIM は0.997632でした。試合の一致は画素と別に記録で検証しています。

映像は実際のプレビュー、1試合から時点を選んだ5種類の追従、結果画面を順に収録しています。1280×800、30 fps、24秒、ステレオ48 kHz です。720フレーム、各追従区間の移動量、音声、試合の得点内訳を検査し、映像と音声を最後までデコードしました。フレームレートは録画の設定です。

## 制約

- 架空の分身が札を使うゲームです。3D の装備、接地、旋回、海面の揺れ、航跡や表示効果は観戦表現です。模擬戦の判定は駒の距離や視線を使いません。
- Windows は Wine 10.0 上の確認です。Windows 実機と専用 GPU の性能は未確認です。仮想画面、Mesa llvmpipe、ダミー音声を使用しました。Linux では垂直同期の切替に関する警告が出ました。Wine では WinRT の `CreateDispatcherQueueController` が `0x80004001` を返し、SDR の白レベル取得に関する警告も出ました。これらの環境で描画、入力、保存、再生の試験を完了しました。

## 再現コマンド

[必要な開発環境](../README.md)を用意し、出力先には未使用の名前を指定してください。画面試験は Linux のデスクトップで行い、動画の生成には FFmpeg と ffprobe を使用します。

```bash
dotnet build Parallax.Headless.slnx -c Release
PF_LARGE_MOD_TESTS=1 dotnet test Parallax.Headless.slnx -c Release --no-build
python3 -B handoff/tools/check_handoff.py
python3 -B handoff/tools/check_mods.py
python3 -B sdk/check_survey.py --cli src/Parallax.Cli/bin/Release/net10.0/Parallax.Cli
python3 -B tools/accept-arena.py --out artifacts/arena-cli
python3 -B tools/check-arena-combinations.py --jobs 3 --out artifacts/arena-combinations
tools/check-arena.sh artifacts/arena-ui
tools/check-arena.sh artifacts/arena-film --arena-film
tools/check-ui.sh artifacts/line-ui
tools/check-fields.sh artifacts/field-ui
tools/check-exercise.sh artifacts/exercise-ui
python3 -B tools/package.py --stage P6 --out artifacts/dist
python3 -B tools/check-package.py --stage P6 --out artifacts/dist
```

Windows 側の実行には、展開したゲームのディレクトリ、同じ場所で指定した Windows プログラムを起動できる Wine ランナー、Windows 用デバッグ版の画面試験出力を用意します。

```bash
python3 -B tools/check-varied-fields.py --cli "$linuxApp/cli/Parallax.Cli" --out artifacts/terrain.json
python3 -B tools/check-twincape.py --cli "$linuxApp/cli/Parallax.Cli" --out artifacts/capes.json
python3 -B tools/check-desktop-exchange.py --windows "$winApp" --linux "$linuxApp" --runner "$wineRunner" \
  --markers artifacts/line-ui --fields artifacts/field-ui --exercise artifacts/exercise-ui \
  --arena artifacts/arena-ui --out artifacts/exchange.json
python3 -B tools/compare-ui-runs.py --line artifacts/line-ui "$winDebug/ui" \
  --fields artifacts/field-ui "$winDebug/fields" --exercise artifacts/exercise-ui "$winDebug/exercise" \
  --arena artifacts/arena-ui "$winDebug/arena" --out artifacts/screens.json
```
