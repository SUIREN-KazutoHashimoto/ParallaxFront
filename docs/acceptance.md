# 受入条件 T01〜T13 と確認結果

[要件定義の第5章](../handoff/01_Requirements_v0.2.md) の順に、[実装設計の固定試験と開発タスク](../handoff/02_Implementation_v0.2.md) および [MOD API 1](../handoff/03_MOD_SDK_v1.md) の検証内容を対応付けました。状態数には試合開始時の tick 0 を含みます。得点は A 対 B で表します。

## 試験の再現方法

[起動・ビルド手順](../README.md) に従い、リポジトリ直下で実行してください。各項のメソッド名は `dotnet test` の絞り込みに、英語の画面試験名は結果の `checks` を探すときに使えます。次の例では T01 の単体試験と、関連する CLI・画面試験を実行します。

```sh
dotnet test Parallax.Headless.slnx -c Release --no-build --filter FullyQualifiedName~SurfaceUnderwaterAndAirUseIndependentHeightsOnTheSameSea
out=$(mktemp -d)
python3 tools/accept-p0.py --out "$out/p0"
python3 tools/accept-fields.py --out "$out/fields"
tools/check-ui.sh "$out/line-ui"
tools/check-fields.sh "$out/field-ui"
```

ほかの `accept-*.py` も `--out` に未使用の出力先を指定します。配布版では `--cli` に実行ファイルを指定してください。[直線コース](../tools/check-ui.sh) と [広域マップ](../tools/check-fields.sh) の画面試験にはグラフィカルセッションが必要です。配置・作戦の通信障害はローカルの模擬 HTTP サーバーや差し替え時計で再現しました。

## 盤面・編集・認識

### T01　R01　地上と空域の境界、海上での航空

標準の直線コースでは地上の A1 が X=40 で停止し、航空の B1 は tick 41 に X=41 を通過しました。初期配置でも地上の X=41 を拒否し、航空では許可しました。海上プリセットで航空の駒を確認し、同じ海域に置いた海上・水中・航空の駒が各領域内で移動できました。

[Boundary and single-step](../client/Parallax.Godot/Main.Checks.cs) ／ [Sea with air](../client/Parallax.Godot/FieldDesk.Checks.cs) ／ [`SurfaceUnderwaterAndAirUseIndependentHeightsOnTheSameSea`](../tests/Parallax.Tests/Fields/SurveyTests.cs)

### T02　R02　地形生成の再現と編集の保持

地形生成器の版と生成条件を固定し、試合シードや駒数を変えても地形・行動領域が一致しました。画面では 16×12 セルの平地に水路を描き、取り消し・やり直し・別名保存・再読込後の高さを照合しました。地上と空域の編集も個別に保存されました。

[`VersionedTerrainIsIndependentOfMatchSetup`](../tests/Parallax.Tests/Fields/GeneratorTests.cs) ／ [Reopen with new identity and preserved channel](../client/Parallax.Godot/FieldDesk.EditorChecks.cs) ／ [`ManualScenarioFromBlankGridSurvivesReloadAndFinishesWithoutPlacementProvider`](../tests/Parallax.Tests/Fields/FieldEditorTests.cs)

### T03　R02・R06　空のマップから手動で完走

空のマップに両陣営の駒と課題を置き、得点条件を設定しました。未完成時は開始・書き出しを拒否し、下書きは保存できました。LLM の接続先を指定しない CLI 例では再読込後も tick 11 に 3 対 0 で A が勝ちました。画面で手作りした別の例では、推論を使わず tick 11 に 1 対 0 で A が勝ちました。

[accept-editor.py の manual・draft](../tools/accept-editor.py) ／ [Manual creation end to end](../client/Parallax.Godot/FieldDesk.EditorChecks.cs)

### T04　R03　未受信情報と観戦視点

標準の tick 70 では全体から見た目標は X=80、B1 が受け取った位置は X=60 でした。B1 は tick 71 の受信で移動を再開しました。再生時も tick 70 の B1 表示は一致しました。個体・陣営に未配信の課題や観戦専用の履歴は現れず、視点を行き来しても認識と試合の状態列は変わりませんでした。

[`ProjectionCannotDisclosePendingOrSpectatorInformation`](../tests/Parallax.Tests/SimulationTests.cs) ／ [`RewindingAndSwitchingPerspectivesDoNotRevealUndeliveredTasksOrClosures`](../tests/Parallax.Tests/Fields/FieldIntegrationTests.cs) ／ [`DifferentClocksMatchWithoutSkippingAnySteps`](../tests/Parallax.Tests/SessionTests.cs)

## 配置・作戦・再生

### T05　R04　不正な配置の拒否と手動復帰

2陣営目の不正な候補を拒否すると、先に届いた案も適用されず、手動編集と固定した駒が残りました。手動へ戻して開始できました。自動配置の成功例では両陣営の案をまとめて採用し、採用後の実行・再生で追加の問い合わせは0回でした。

[`InvalidSecondResponseRejectsWholeDraftThenAllowsManualFallback`](../tests/Parallax.Tests/Planning/PlacementTests.cs) ／ [accept-planning.py の invalid-second・manual-recovery・play-prepared・verify](../tools/accept-planning.py)

### T06　R05　回答待ち中の時計停止と非開示

tick 10 に A が回答した後も B の回答待ちの間は時計が止まり、B に A の選択や未受信の課題は表示されませんでした。全員の回答確定時も tick 10 の状態を保ち、tick 11 から方針を適用しました。模擬 HTTP で返答を遅らせた間も状態列は増えませんでした。

[`FreezeAllViewsRejectStaleAnswersAndResumeOnTheNextTick`](../tests/Parallax.Tests/Fields/PhaseSessionTests.cs) ／ [Second team sees neither answer nor undelivered task](../client/Parallax.Godot/FieldDesk.PhaseChecks.cs) ／ [accept-phases.py の swap](../tools/accept-phases.py)

### T07　R05　切断後の方針維持と自動再開

作戦回答の途中で接続を切り、要求開始からの期限まで待つことを差し替え時計で検査しました。模擬通信の切断例では前回のボーナス優先を維持して自動再開し、tick 40 に 5 対 1 で終了しました。送信した陣営情報は陣営 ID、時刻、得点、方針、選択肢、公開課題の6項目で、観戦専用の識別子や未公開の課題は含まれませんでした。

[`LostServiceWaitsOnlyForTheBalanceOfTheOriginalDeadline`](../tests/Parallax.Tests/Planning/PhaseModelTests.cs) ／ [accept-phases.py の disconnected・timeout](../tools/accept-phases.py)

### T08　R05・R06　終了の優先と無得点の引き分け

作戦予定が得点終了の tick 10 または時間切れの tick 40 と重なる例では、どちらも作戦の問い合わせは0回でした。直線コースの `timeout` は tick 100 に 0 対 0 で引き分け、`last-tick` は制限時刻の tick 90 に得点が優先され B が勝ちました。

[accept-phases.py の score-end・time-end](../tools/accept-phases.py) ／ [`AllTicksMatchOracleEvenWhenReordered`](../tests/Parallax.Tests/SimulationTests.cs) ／ [`AScorelessMatchEndsAtTheDeadline`](../tests/Parallax.Tests/Fields/SurveyTests.cs)

### T09　R06　速度・描画・再生の一致

1倍・4倍・描画なしで、直線コース・広域マップともに各試合の状態列と最終結果が一致しました。作戦を含む試合では、通知待ちや回答確定直後に戻り、次の tick と終了結果まで照合しました。作戦の CLI 試験で再生した9試合・339状態について、再問い合わせは0回でした。

[`DifferentClocksMatchWithoutSkippingAnySteps`](../tests/Parallax.Tests/SessionTests.cs) ／ [`DefaultRecipeAndGeneratedTerrainAgreeAcrossClocksAndSeek`](../tests/Parallax.Tests/Fields/FieldIntegrationTests.cs) ／ [`SeekFromPersistedDecisionsBeforeAndAfterNoticeDelivery`](../tests/Parallax.Tests/Fields/PhaseSessionTests.cs) ／ [accept-phases.py](../tools/accept-phases.py)

P4-r3 では、再生時に直近の移動方向も確認しました。停止中の時刻に戻してから進める例と分岐した例を、順方向の再生と照合しました。画面での時刻指定では、空欄、負数、小数、整数の上限を超える値、試合終了後の時刻を拒否し、停止位置が変わらないことを確認しました。

[`RewindThenStepMatchesForwardPlaybackEvenBetweenMovementTicks` と分岐の確認](../tests/Parallax.Tests/Fields/HeadingTests.cs) ／ [T pauses replay・Rewind into a stopped interval](../client/Parallax.Godot/FieldDesk.Checks.cs) ／ [Held climb and keyboard look agree at 2 and 10 fps](../client/Parallax.Godot/FieldDesk.CameraChecks.cs)

P4-r4 では、対地高度 45 cm の視点を保存し、上空から戻ったあとも、試合を開始せずに同じ高さで横移動を続けられました。初期位置の駒について、接近する構図を変える前後で観戦用の状態が一致しました。[低い視点での試験](P4-validation.md) に結果を記載しています。

## MOD の切替・保護

### T10　R07　配色と終了時刻の切替

標準では A の色が `#007C91` で tick 90 に B が勝ち、Late Bell では `#8150C9` に変わって B が tick 100 に勝ちました。試合中の変更は次の準備まで保留されました。無効化直後は標準色への復帰を確認しました。

Late Bell の終了後に記録を再生して標準に戻し、シナリオ `boundary`、標準色、標準パックだけの構成、tick 90 の B 勝利を確認しました。復帰後に画面から開始した試合の `boundary-restored.ndjson` は、[標準の全91状態](../handoff/fixtures/p0/boundary.ndjson) と一致しました。

[Disabled MOD returns to standard・Late Bell result saved](../client/Parallax.Godot/Main.Checks.cs) ／ [accept-p0.py の boundary・late-bell](../tools/accept-p0.py)

### T11　R07　不正な MOD の拒否と設定保全

依存不足、版の不一致、循環、ID やパスの重複、許可外のパス・種類など [10件の異常例](../handoff/fixtures/mods/cases.json) を個別に読み込み、指定された理由で拒否しました。失敗後も切替前の構成と編集中の配置を維持しました。

[`NegativeCasesAreRejectedWithoutChangingConfiguredProfileOrEdits`](../tests/Parallax.Tests/ModTests.cs)

### T12　R07・R06　元の MOD がない状態での再生と破損検出

元の MOD を更新した後も保存時の色を維持し、削除後も手動配置と全状態を復元しました。固定した配色ファイルを1バイト変更すると終了コード3で停止しました。広域マップでは `checks.ndjson` の状態ハッシュを変更し、ファイル自体のハッシュを合わせた場合でも最初の不一致を tick 10 と特定しました。

[`ManualPlacementAndFrozenContentSurviveUpdateAndRemoval`](../tests/Parallax.Tests/ReplayIntegrityTests.cs) ／ [accept-p0.py](../tools/accept-p0.py) ／ [accept-fields.py](../tools/accept-fields.py)

### T13　R07・R02　解決順と別名保存

標準パックと追加 MOD のフォルダ作成順を逆にしても、2構成のロックがそれぞれの期待値と一致しました。手入力、下書き、書き出し、別名コピーの4通りで各12状態が一致しました。元の MOD、プロファイル、下書きの内容は変わりませんでした。

[`ResolvePacksInCanonicalOrder`](../tests/Parallax.Tests/ModTests.cs) ／ [`PublishedEditsPreserveTheSourceAndEveryTickEvenAfterRemovingTheInstallation`](../tests/Parallax.Tests/Fields/FieldExportTests.cs) ／ [accept-editor.py の export・copy](../tools/accept-editor.py)

## 配布版での照合範囲

[配布検査](../tools/check-package.py) では直線コースの5例・415状態と、広域マップの地上・海上・統合・編集後の4例・952状態を照合しました。別途、画面から保存した直線コースの標準・Late Bell と広域マップ9試合を配布版 CLI で再生しました。[広域マップの画面記録](../tools/check-field-render.py) も計952状態ですが、前述の4例とは異なる試合集合です。このうち512駒の試合は同条件で新規に実行した全122状態と一致しました。

P4 の追加試験では [分岐](../tools/accept-branches.py) の独立再生で14記録・545状態、[無人連続実行](../tools/accept-series.py) で3試合・546状態を照合しました。再現手順と計測結果は [分岐・比較と計測の記録](P4-analysis.md) をご参照ください。
