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

## Game Oasis との接続

公開の Play Room 起動要求に沿ったレビュー用の入口を用意しています。サンプルの要求で、別プロセスの起動と準備完了応答を確認できます。

```powershell
dotnet run -- --launch-request examples/review-launch.json
dotnet run -- --launch-request examples/review-launch.json --contract-smoke
```

Game Oasis 側からの起動登録、着手のルール判定とローカル対局、駒台の表示、USI エンジンとの対局、リモート対局は今後の実装項目です。初期版の棋譜表示は渡された指し手列を再生します。
