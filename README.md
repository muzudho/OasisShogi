# OasisShogi

Game Oasis 向けの将棋 GUI です。C# と MonoGame で作り、初期版は Windows で平手初期局面、SFEN の局面、USI 形式の指し手列を表示します。

## 起動

Windows と .NET 8 Desktop Runtime が必要です。開発時は .NET SDK を使います。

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

## Game Oasis との接続

公開の Play Room 起動要求に沿ったレビュー用の入口を用意しています。サンプルの要求で、別プロセスの起動と準備完了応答を確認できます。

```powershell
dotnet run -- --launch-request examples/review-launch.json
dotnet run -- --launch-request examples/review-launch.json --contract-smoke
```

Game Oasis 側からの起動登録、着手のルール判定とローカル対局、USI エンジンとの対局、リモート対局は今後の実装項目です。初期版の棋譜表示は渡された指し手列を再生します。評価値折れ線グラフは Game Oasis 側の機能を利用する方針です。

