# OasisShogi

Game Oasis 向けの将棋 GUI です。C# と MonoGame で作り、初期版は Windows で平手初期局面、SFEN の局面、USI 形式の指し手列を表示します。

## 起動

Windows と .NET 8 Desktop Runtime が必要です。開発時は .NET SDK を使います。

タイトルのテーマ表示をクリック、または **Tキー**で「木のぬくもり」「夜景ガラス」「空と雲」「石造りの城」「大海原」「お花畑」を順番に切り替えられます。夜景ガラスは街の灯りと星空、バックライトの光る浮遊ガラス盤、空と雲は青空と雲・淡い青の盤を描画します。城は石壁と塔、海は水平線と波、花畑は色とりどりの花を描画します。盤・駒台・情報欄の配色も連動します。切り替えても局面や棋譜の位置は変わりません。起動時は6つのテーマからランダムに選びます（続けて同じテーマになることもあります）。選択状態は終了時に保存しません。画像ファイルや通信を必要としない描画です。

```powershell
dotnet run
dotnet run -- --demo
dotnet run -- --moves 7g7f 3c3d 2g2f
```

［前へ］［次へ］、または左右キーで一手ずつ確認できます。［最初］［最後］や Home / End で先頭・末尾へ移動します。`--sfen "<SFEN>"` で指定局面の盤面を確認できます。

盤の左上に後手、右下に先手の駒台を表示します。SFEN の持ち駒と、棋譜中の駒取り・駒打ちを反映し、各種類の枚数を表示します。持ち駒がない場合は「なし」と表示します。

画面上部は共通の欄に上段「▽後手」、下段「▲先手」を1行ずつ表示し、各行に名前、残り時刻、残り時間バーを横並びにします。手番側の行頭に「★」を表示します。欄の中央下には現在表示している局面の手数（初期局面は0手目）を表示します。名前が欄に収まらない場合は末尾を `...` で省略します。名前の保存値には文字数制限を設けていません。

```powershell
dotnet run -- --players "先手のハンドル" "後手のハンドル" --demo
```

起動要求の `configuration.content` 内では、`blackPlayer` / `whitePlayer` に `name`、`mainTimeSeconds`（基本持ち時間・秒）、`remainingSeconds`（残り時間・秒）を指定できます。`examples/review-launch.json` に表示例があります。バーは残り時間／基本持ち時間の割合を示し、10%以下で赤くなります。時間が未指定の場合は「残り --:--」と空のバーを表示します。現在は棋譜閲覧用の時刻表示で、自動計時・秒読み・各手の消費時間の記録は未実装です。

対局結果は盤を隠さず、ヘッダーの手数の横に表示します。棋譜を戻しても「対局結果」として残り、最終局面では手番の星を消します。棋譜閲覧では起動オプション `--result <code>` または `configuration.content` 内の `result` で指定します。エンジン対局では下記の終了条件を判定します。

| code | 表示 |
| --- | --- |
| `black-win` | 先手の勝ち |
| `white-win` | 後手の勝ち |
| `repetition` | 千日手 |
| `move-limit` | 引き分け（512手） |
| `black-illegal-loss` | 先手の反則負け |
| `white-illegal-loss` | 後手の反則負け |
| `error` | 何らかのエラー |

```powershell
dotnet run -- --result black-win --demo
dotnet run -- --result repetition --demo
```

`--players` と `--result` は、`--demo`、`--moves`、`--sfen`、`--launch-request` より前に指定します。結果未指定時は手数のみ表示します。

## USI エンジン同士の対局

```powershell
# 確認用ランダムエンジンを2つの別プロセスで起動し、GUIに対局を表示
dotnet run -- --engine-match random random

# 画面を開かずに最後まで対局
dotnet run -- --engine-match random random --headless

# 外部エンジンを指定（.exe / .dll、同じエンジン同士でも可）
dotnet run -- --engine-match "D:\engines\first.exe" "D:\engines\second.dll"
```

平手から対局します。`usi` → `usiok`、`isready` → `readyok`、`usinewgame`、`position startpos moves ...`、`go` → `bestmove`、`gameover`、`quit` の標準入出力通信に対応します。エンジン名は `id name` から表示します。通信仕様の参照先は [将棋所のUSI解説](https://shogidokoro2.stars.ne.jp/usi.html) です。

駒の動き、自玉の王手放置、二歩、行き所のない駒、成り、打ち歩詰めを検査し、反則手は着手者の負けにします。投了または合法手なしで勝敗を決め、**512手（先後合わせた着手数）までに決着しなければ引き分け**にします。512手目が詰みの場合は勝敗を優先します。合法手判定は KifuwarabeShogiMaple の `Position.cs` を参照した独立のスナップショットで、元プロジェクトへの依存や変更はありません。

現在は疎通確認用の固定 `go btime 0 wtime 0 byoyomi 100` を送ります。持ち時間の厳密な計時・時間切れ判定、千日手（連続王手の千日手を含む）・入玉宣言の自動判定、先読み、エンジンオプション設定は未実装です。`bestmove win` の入玉宣言は現段階では反則扱いになります。確認用ランダムエンジンは `--random-usi` で起動できます。

Norton 等による起動待ちを考慮し、各応答の待ち時間は120秒です。応答がない・終了したエンジンはエラーとして表示します。GUIを閉じると対局をキャンセルし、起動した子プロセスに `quit` を送ります。終了しなければその子プロセスを停止します。

対局中も棋譜を前後に移動でき、最後の局面を見ている場合は新しい着手を自動追従します。終了した対局は `artifacts/matches/<日時-ID>/` に次のファイルを保存します（Git対象外）。

- `usi.log`：両プロセスの通信ログとエラー
- `summary.json`：手数・結果・エンジン名
- `review.json`：`dotnet run -- --launch-request "<review.jsonのパス>"` で再生できる棋譜

```powershell
# 合法手・反則・投了・512手上限・異常終了・キャンセルの検証
dotnet run --project tests/OasisShogi.Checks.csproj -- --checks
```

## Game Oasis との接続

公開の Play Room 起動要求に沿ったレビュー用の入口を用意しています。サンプルの要求で、別プロセスの起動と準備完了応答を確認できます。

```powershell
dotnet run -- --launch-request examples/review-launch.json
dotnet run -- --launch-request examples/review-launch.json --contract-smoke
```

Game Oasis 側からの起動登録、人間の着手入力によるローカル対局、リモート対局は今後の実装項目です。棋譜表示は渡された指し手列を再生します。評価値折れ線グラフは Game Oasis 側の機能を利用する方針です。

