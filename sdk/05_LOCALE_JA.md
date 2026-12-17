# 調査シナリオの表示名と別名書き出し

MOD API 1 の調査シナリオで `locale` を使うと、駒の `nameKey` に対応する表示名を言語ごとに登録できます。マーカー盤面の P0 では、従来どおり `scenario` と `palette` のみを受け付けます。

## 既存のパックに表示名を付ける

[港の作例](mods/demo.harbor/manifest.json) を試す場合は、配布版の `sdk/mods` と `sdk/profiles` を作業用の `work` フォルダにコピーしてください。ソース版では `handoff/mods/pf.base` も `work/mods/pf.base` にコピーします。

1. [日本語の例](tests/locale.valid.json) を `work/mods/demo.harbor/locales/ja.json` として保存します。
2. 作業用の `manifest.json` の `content` 配列に次の要素を追加します。ほかの定義と重複しない `id` と `file` を指定してください。

```json
{"kind":"locale","id":"labels-ja","file":"locales/ja.json"}
```

3. 作業用のプロファイルを使って読み込みを確認します。下のコマンドは配布版のフォルダから実行します。Windows では実行ファイルを `.\cli\Parallax.Cli.exe` に置き換えてください。

```sh
./cli/Parallax.Cli field mods validate --root work/mods --profile work/profiles/harbor-grid.json
```

別の作品として配布するときは、パックのフォルダ名、マニフェストの ID、各定義の参照先、翻訳キーとプロファイルを新しい ID にそろえてください。同じ作品の更新版を配布する場合は、版と依存する側の指定版を同時に変更します。

## 翻訳ファイルの規則

[JSON Schema 2020-12](contracts/survey.locale.schema.json) に沿って、BOM のない UTF-8 で保存します。ルートの項目は `language` と `strings` の2つです。

```json
{
  "language": "ja",
  "strings": {
    "demo.harbor:skiff": "沿岸調査艇",
    "demo.harbor:bell": "水中観測艇",
    "demo.harbor:kite": "航空測量機"
  }
}
```

- `language` は英小文字2〜3字の言語に、必要に応じて文字体系と地域をハイフンでつなぎます。文字体系は先頭だけ大文字の英字4字、地域は英大文字2字または数字3桁です。`ja`、`en-GB`、`zh-Hant-TW` などを使えます。
- `strings` は1ファイルに1〜256件の対応表です。各キーは自パックの ID と小文字のローカル ID をコロンで結んだ文字列です。依存先を含め、ほかのパックの翻訳を上書きできません。
- 1つの表示名は1〜96文字です。空白だけの値、制御文字、改行、双方向テキストの埋め込み・分離用制御文字を使わないでください。角括弧や波括弧は文字として表示します。装飾や置換は行いません。
- 同じ言語とキーの組はパック内で1回だけ登録します。別の言語を追加するときは、異なるファイルと定義 ID をマニフェストに追加します。
- 画面の既定言語は日本語の `ja` です。地域付きの表示名を要求すると、完全一致の後に末尾の区分を順に外して探します。日本語では `pf.survey` の4種と `pf.exercise` の5種に組込み名があります。対応する名前がない場合は駒の種類 ID を表示します。

| 検査例 | 期待される結果 |
|---|---|
| [通常の日本語](tests/locale.valid.json) | 上の手順で3種類の表示名を登録できます。 |
| [不正な言語タグ](tests/locale.invalid.json) | アンダースコアを含むため、スキーマ検査に失敗し、CLI は `BAD_SHAPE` を返します。 |
| [他パックのキー](tests/locale.foreign.json) | 形式検査は通ります。`demo.harbor` に登録すると本体が `REFERENCE` で拒否します。 |

## 編集済みの盤面を別の MOD として保存する

次の例では新しい作業用フォルダ `my-data` を使います。生成した `coast.json` を編集してから書き出すこともできます。入力を `--draft` または `--profile` に替える場合は、該当する依存パックも同じユーザー領域または標準領域に用意してください。

```sh
./cli/Parallax.Cli field generate --preset integrated --out coast.json
./cli/Parallax.Cli field export --scenario coast.json --user my-data --id demo.inlet --name "入江の調査"
./cli/Parallax.Cli field mods validate --user my-data --profile my-data/profiles/demo.inlet.json
./cli/Parallax.Cli field run --user my-data --profile my-data/profiles/demo.inlet.json --out inlet-record
./cli/Parallax.Cli field replay inlet-record --verify
```

書き出しでは `my-data/mods/demo.inlet/` に、新しいシナリオ ID を持つ固定格子、配色、日本語表示名、版 `1.0.0` のマニフェストを作成します。元の種類 ID は維持し、表示名のキーを新しい名前空間へ移します。既存の日本語訳を引き継ぎます。日本語以外の翻訳を添える場合は、新しいキーに合わせて別の翻訳ファイルを登録してください。

元のパックは変更せず、必要な版を固定します。元の有効パックが32件を超えるときは、マニフェストに収まらない参照を選択用プロファイルに記録します。別の環境では新しいパックと `my-data/profiles/demo.inlet.json` に加えて、指定版の依存パックも必要です。配布の前に依存先の利用条件を確認してください。

同じパックフォルダまたはプロファイルがすでにある場合、書き出しは中止されます。未完成の盤面は下書きとして保存できます。公開には駒・課題・領域の検証に合格した盤面を使用してください。翻訳だけでも内容を変更すると該当パックのハッシュが変わります。過去の記録は試合時の固定コピーで再生されます。
