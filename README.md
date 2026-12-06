# OasisShogi

Game Oasis 向けの将棋 GUI です。C# と MonoGame で作り、初期版は Windows で平手初期局面、SFEN の局面、USI 形式の指し手列を表示します。

## CSA コネクター

独立した CSA コネクターは [connectors/CsaConnector](connectors/CsaConnector/README.md) にあります。
`scripts/Publish-CsaConnector.ps1` でランタイム同梱の Windows x64 ZIP と SHA-256 を生成します。
GUI とは別の実行ファイルで、接続確認・USI エンジンによる１対局・標準入出力による起動制御に対応します。
ゲームオアシス側には CSA transport 対応が必要です（公開済み v4.3.0 には含まれていません）。

## 起動

Windows と .NET 8 Desktop Runtime が必要です。開発時は .NET SDK を使います。

タイトルのテーマ表示をクリック、または **Tキー**で「木のぬくもり」「夜景ガラス」「空と雲」「石造りの城」「大海原」「お花畑」「ジャングル」「雨」「流氷」を順番に切り替えられます。夜景ガラスは街の灯りと星空、バックライトの光る浮遊ガラス盤、空と雲は青空と雲・淡い青の盤を描画します。城は石壁と塔、海は水平線と波、花畑は色とりどりの花、ジャングルは木々とつる、雨は雨筋と水面、流氷は寒色の海に浮く氷を描画します。盤・駒台・情報欄の配色も連動します。切り替えても局面や棋譜の位置は変わりません。起動時は9つのテーマからランダムに選びます（続けて同じテーマになることもあります）。選択状態は終了時に保存しません。画像ファイルや通信を必要としない描画です。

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

持ち時間を設定できる新しい［将棋ローカルマッチ］は、次のコマンドで起動します。

```powershell
dotnet run --project OasisShogi.csproj -- --local-match
dotnet run --project OasisShogi.csproj -- --local-match --config examples/local-match.example.json --headless
```

共通のトーナメントルール選択・編集画面と EngineSelector を使います。詳しい設定・記録先・対応範囲は [将棋ローカルマッチ](OasisShogi.LocalMatch/README.md) を参照してください。
`scripts/Publish-LocalMatch.ps1 -Register` で配置・登録すると、対応するゲームオアシス本体のロビーに［将棋ローカルマッチ］が現れます。登録済みエンジン・エントリーを選んで対局できます。
以下の `--engine-match` は既存の疎通確認用コマンドです。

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

## Floodgate / CSA リモート接続

設定画面は Game Oasis 側で作る方針のため、こちらは JSON 設定とコマンドで操作します。

```powershell
# 最初の1回だけ：専用パスワードを生成してローカル設定を作成（既存ファイルは上書きしません）
dotnet run -- --csa-init config/floodgate.local.json

# ログイン・ログアウトだけ確認。対局への合意は送らず、すぐ切断します
dotnet run -- --csa-check config/floodgate.local.json

# 実際の対局待ちに入り、1局だけエンジンで対局して終了（専用GUIは開きません）
dotnet run -- --csa-play config/floodgate.local.json
```

接続先は `wdoor.c.u-tokyo.ac.jp:4081`、ログイン名は `KifuwarabeMaple` です。`--csa-init` はこの用途専用のランダムな文字列を生成し、Floodgate の CSA モード用パスワード形式で保存します。他のサービスのパスワードは使用しません。認証情報を含まない構成例は `examples/floodgate.example.json` です。実設定の読み込み・生成は `*.local.json` という名前に限定し、`.gitignore` でこの名前と `config/private/` を除外しています。認証情報を含む設定の値を、公開用の構成例にコピーしないでください。

`engine` は `random` または外部 USI エンジンの `.exe` / `.dll` パスです。相対パスは起動時の作業ディレクトリ基準です。`connectTimeoutSeconds` は接続待ち、`responseTimeoutSeconds` はサーバー応答待ちです。ログイン中は35秒以上の送信間隔を空けてキープアライブを送ります。ログとエラーメッセージではパスワードとその trip 部分を伏せます。

Floodgate は毎時0分・30分に組み合わせを行います。`--csa-check` は待機せずログイン成功後すぐログアウトします。対局通知と競合した場合も `REJECT` して終了します。`--csa-play` はエンジンの準備完了後にログインし、対局条件を解析して `AGREE`、`START` を待ちます。自分の手番でUSIエンジンから得た指し手をCSAに変換し、自分の着手を含めサーバーの確認通知でのみ盤面を更新します。残り時間と加算・秒読み条件をUSIに渡します。勝敗・千日手・反則・手数上限はサーバーの判定に従います。自動再接続・次局の自動参加は行いません。Ctrl+C は接続とエンジンを終了します（対局中の切断はサーバー側の扱いになります）。

局面通知は CSA 標準の `P1`〜`P9` と持ち駒、再開時の指し手列に対応します。`PI` 省略記法・`AL`、独自拡張モードや再接続による対局再開は対象外です。時間管理の最終判定はサーバーに任せます。エンジンの時間指示無視に対する厳密な強制停止は未実装です。

通信ログ・結果・再生用 `review.json` は Git 対象外の `artifacts/csa/<日時-ID>/` に保存します。接続確認ログは同じ場所の `*-check/connection.log` に保存します。実サーバーでの確認範囲はログイン・ログアウトまでで、対局進行はローカル模擬サーバーで検証しています。

参照：[Floodgate 接続案内](https://wdoor.c.u-tokyo.ac.jp/shogi/)、[CSA サーバープロトコル 1.2.1](https://www.computer-shogi.org/protocol/tcp_ip_server_121.html)。

## Game Oasis との接続

公開の Play Room 起動要求に沿ったレビュー用の入口を用意しています。サンプルの要求で、別プロセスの起動と準備完了応答を確認できます。

```powershell
dotnet run -- --launch-request examples/review-launch.json
dotnet run -- --launch-request examples/review-launch.json --contract-smoke
```

Game Oasis 側からの起動登録、人間の着手入力によるローカル対局、リモート対局の設定GUIは今後の実装項目です。棋譜表示は渡された指し手列を再生します。評価値折れ線グラフは Game Oasis 側の機能を利用する方針です。


## ゲームオアシスとのソース分離

CSA の画面・接続設定・実行ブリッジは、このリポジトリーの OasisShogi.Connectors.Csa.Application と OasisShogi.Connectors.Csa.Gui にあります。前者の CsaEngineSelector は共有 EngineSelector へエントリーを投影し、後者の CsaConnectorGuiModule がプラットフォームの IConnectorGuiModule を実装します。USI切替ラッパーも OasisShogi.Tools.UsiEngineSwitch に移動しました。

ゲームオアシス本体はこれらを参照せず、登録した connector.json の guiModule から外部GUIを読み込みます。CSA Connector の publish 出力にはGUIも含めます。対応する本体とコネクターパッケージが必要で、既に起動中のアプリはソースの移動では変更されません。

共有ライブラリーは、隣の KifuwarabeGo2026 チェックアウトを既定で参照します。別の場所に置いた場合は GameOasisRoot を指定します。

```powershell
dotnet build OasisShogi.slnx -c Release -p:GameOasisRoot=D:/path/to/KifuwarabeGo2026
dotnet run --project OasisShogi.Tests.GameOasis -c Release
# publish済みCSAパッケージのGUIロードを確認
 dotnet run --project OasisShogi.Tests.GameOasis -c Release -- --gui-module artifacts/csa-gui-package-check
```

CSA / USI の将来用アダプター枠も OasisShogi.FormalAdapter.Csa / OasisShogi.FormalAdapter.Usi としてこちらに置きます。現在の通信実装そのものは CsaConnection.cs / UsiMatch.cs です。
