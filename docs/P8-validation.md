# Parallax Front P8　統合作戦とモデル連携の検証

対象ビルドは `pf-0.6.0-p8.1` です。Linux x64、.NET SDK 10.0.405、Godot 4.8 .NET を使用しました。新規の統合作戦は `operation-v2` です。通常の観戦と記録再生にモデルや API キーは必要ありません。

## すぐに確認できる場面

起動して Space で一時停止し、「全体」視点で「発射へ」「地雷設置へ」「投擲へ」を選択します。該当時刻で止まるので、0.25倍や0.5倍で再生してください。「投擲へ」は擲弾発射器や発煙弾も対象です。「記録」に表示されるフォルダーに配布した `.pfop` を置き、一覧を開き直すと「先頭から」「保存時点へ」を選べます。

同梱の samples フォルダーには、ループバックで試験した短い統合作戦記録と広域マップの記録も収録しています。

映像はシード42の標準戦から抽出した12カットです。速度と視点を変えた同じ試合の映像で、各カットの間には時間の移動があります。1秒は10 tick です。

| 映像内の開始 | 標準戦での時刻 | 確認できること |
|---|---|---|
| 00:02.3 / 00:04.6 | 00:25.3～00:27.1 | 戦闘機の発射後、物体1が5回の位置更新を受けます。追従部分は0.25倍です。 |
| 00:08.6 / 00:10.8 | 01:06.7 / 01:55.2 | 戦車砲と海上のミサイル発射です。 |
| 00:13.3 / 00:15.2 | 03:10.7～03:17.4 | 地雷2323を設置し、2秒後に有効化します。接触後に消費します。 |
| 00:17.4 / 00:19.0 / 00:22.8 | 03:16.1～03:18.7 | グレネード2775が放たれ、03:17.8 と03:18.0 に反発してから炸裂します。 |
| 00:24.5 / 00:26.5 | 03:19.7 / 03:26.8 | 発煙と拠点の崩壊です。帰還までの続きは配布記録で確認できます。 |

## 終戦と記録の再現

1陣営につき歩兵800人、車両80両、航空機40機、艦艇16隻です。乗員込みの人数は各1,151人です。入れ子の装備を含む標準費用は137,332点、予算250,000点の残りは112,668点です。

| 記録 | 条件 | 終了 | 攻撃側の帰還 / 生存 | 状態 SHA-256 の先頭 |
|---|---|---|---|---|
| standard.pfop | 標準戦 | 08:03.2 | 1,114 / 1,114 | `ad7bdab624bceb` |
| support.pfop | 70秒から A の方針を支援優先にした分岐 | 08:02.3 | 1,129 / 1,129 | `1490b50a2c92b8` |
| mixed.pfop | A は模擬 OpenAI、B は模擬 Ollama。初期配置と10、30、70秒の計8判断 | 08:48.3 | 1,098 / 1,098 | `163106a2230f3a` |

3試合とも A の勝利です。標準戦ではミサイル発射106件、受信による飛行更新522件、地雷設置79件、投擲407件を記録しました。投擲の内訳は手投げグレネード331件、発射器38件、発煙弾19件、照明弾19件です。物体の履歴14,650件には発射と着弾、反発、消滅などが別々に含まれます。標準戦で発生しなかった失探は、小編成で受信が途絶える条件を作って確認しました。

## 判断と情報の境界

- 審判が接触・視界・通知の配送を担当します。個体は自身の状態と受信内容を使います。飛翔物の更新には、独立した受信部品が受け取った過去の観測点を使います。未受信の敵の座標を変更した2試合の軌道を比較し、情報が届くまでは同じことを確認しました。
- 陣営・個体視点では飛翔物一覧を渡しません。視点を変えると追従と軌跡を解除します。親の故障による子部品の停止、子部品だけの損傷、使用者の喪失後に残る物体、補給で再生しない消費済みの装備を試験しました。
- 統合作戦でモデルに送る情報は、自陣営の編成集計、公開された時計と段階、自陣営の受信済み報告の集計、選択肢などです。敵の位置や個体一覧は含みません。方針は両軍の選択が確定した次の tick から反映します。
- OpenAI は [Responses API](https://platform.openai.com/docs/api-reference/responses/create) の[構造化出力](https://platform.openai.com/docs/guides/structured-outputs)を使います。モデルが選べるのは検証可能な候補だけです。キーは個人が設定します。1台では両軍で同じキーを共有します。新規試合の既定値は自動判断なしです。
- 送信の回数と1回の出力上限を設定できます。金額の上限ではありません。設定、送信項目、課金、キーの削除方法は配布版の `LLM_JA.md` にあります。問い合わせ時に認証や検証に失敗すると、初期配置は確定せず、途中の該当陣営は現在の方針を維持します。

## 試験と制約

- Linux の自動試験535件が合格しました。統合作戦の画面50項目、共通のモデル設定13項目、編成画面23項目を確認し、観戦画面と CLI の終戦ハッシュが一致しました。広域マップでは画面243項目を確認し、9試合の952状態を照合しました。
- 両ルールの編成スキーマと CLI で各21件の境界条件を確認しました。P7 の標準戦、支援分岐、長時間戦の既存記録を Linux の P8 で再計算しました。
- 実際の OpenAI API への送信や、実モデルによる判断品質の測定は行っていません。OpenAI の応答とエラーは差し替えた HTTP 処理で試験しました。Ollama 互換のローカル試験サーバーでは9ケース、14回の送信を確認し、再生・シークでは送信0回でした。OS 保管庫の試験は代替ストアを使い、個人のキーは使用していません。
- 両配布 ZIP の各538ファイルを検査しました。Linux の同梱 CLI で、標準・追加 MOD、マップ編集、方針、分岐、連戦、合同演習、模擬戦の回帰試験を通過しました。配布版を展開した後のファイルに変化はありませんでした。Linux の配布画面でも標準記録を読み込み、勝敗表示と帰還人数を確認しました。
- Windows x64 配布版は Wine 上で起動し、0.25倍のミサイル追跡と装備の詳細画面を確認しました。標準戦、支援分岐、模擬モデル混在戦、P7 標準戦の4本で Windows 版 CLI と Linux 版の再現結果が一致しました。Windows 実機での確認は未実施です。Wine で WinRT のキュー作成エラー、SDR 白レベル取得の警告、Bluetooth ドライバー初期化のエラーが出ています。画面のない CLI では Wine のトレイも初期化されません。これらは上記の試験を妨げませんでした。
- 反発・飛行・損傷はゲーム独自の簡略モデルです。地上・水上の接触判定には簡略化した外形を使います。航空機同士と水中の接触は対象外です。砲塔の旋回は表示演出です。地上輸送車両の乗降は近距離で代表者を表示します。
- 性能評価は対象外です。映像は実際の試合を固定間隔で書き出した1280×800、20 fps、29.7秒、ステレオ音声付きの記録です。実行時のフレームレートを示すものではありません。

## 再現コマンド

ソースのルートで実行します。出力には未使用のパスを指定してください。描画にはグラフィカルセッション、映像には ffmpeg、配布版作成には Godot .NET のエクスポートテンプレートが必要です。以下の試験は個人の API キーを必要としません。

```bash
unset OPENAI_API_KEY
dotnet build Parallax.Headless.slnx -c Release
mkdir -p artifacts
PF_LARGE_MOD_TESTS=1 PF_TEST_OPERATION_LLM_REPLAY="$PWD/artifacts/mixed.pfop" dotnet test Parallax.Headless.slnx -c Release --no-build
cli="$PWD/src/Parallax.Cli/bin/Release/net10.0/Parallax.Cli"
python3 -B sdk/check_operation.py --cli "$cli"
python3 -B sdk/check_survey.py --cli "$cli"
python3 -B tools/check-planners.py --cli "$cli" --out artifacts/planners
"$cli" operation generate --out artifacts/standard.json
"$cli" operation run --scenario artifacts/standard.json --out artifacts/standard.pfop
"$cli" operation branch artifacts/standard.pfop --tick 700 --support 0 --out artifacts/support.pfop
"$cli" operation replay artifacts/standard.pfop --verify --tick 1969
"$cli" operation replay artifacts/mixed.pfop --verify
dotnet build client/Parallax.Godot/Parallax.Godot.csproj -c Release
godot --headless --path client/Parallax.Godot --import
godot --headless --path client/Parallax.Godot --build-solutions --quit
godot --path client/Parallax.Godot --resolution 1280x800 --audio-driver Dummy -- --operation "$PWD/artifacts/desk" checks
bash tools/check-fields.sh artifacts/fields
godot --path client/Parallax.Godot --resolution 1280x800 --audio-driver Dummy -- --operation "$PWD/artifacts/film" film
bash tools/encode-operation.sh artifacts/film artifacts/operation.mp4
python3 -B tools/package.py --stage P8 --out artifacts/dist
python3 -B tools/check-package.py --stage P8 --out artifacts/dist
```
