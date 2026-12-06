# CSA Connector

OasisShogi の CSA 通信・USI エンジン実行を独立したプロセスで提供します。
配布フォルダーの `OasisShogi.CsaConnector.exe` と `connector.json` は一緒に置いてください。
ゲームオアシスへの登録には CSA transport に対応したビルドが必要です（v4.3.1 以降）。接続先登録とエントリー選択の新画面は、ゲームオアシス v4.4.0 以降で利用します。

## 単独実行

```powershell
.\OasisShogi.CsaConnector.exe --init-config .\floodgate.local.json
# 生成した JSON の接続先・ログイン名・エンジンを確認してから実行
.\OasisShogi.CsaConnector.exe --check --config .\floodgate.local.json
.\OasisShogi.CsaConnector.exe --play --config .\floodgate.local.json
```

`--check` はログイン・ログアウトだけを行い、対局待ちには入りません。
`--play` は１対局を行います。`engine` が `random` なら内蔵のランダム USI エンジン、パスなら外部 USI エンジンを起動します。
`--play-continuous` は正常終了した対局の棋譜を保存し、３０秒後に再ログインして次の対局を待ちます。STOP / Ctrl+C で停止でき、START 前の REJECT は対局成立取り消しとして記録し、終了局数に加えず３０秒後に再ログインします。通信・エンジンエラーや START 後の REJECT は停止します。
外部エンジンの相対パスは設定ファイルのあるフォルダーを基準に解決します。
v1.2.0 では `engineArguments`（起動引数）、`engineWorkingDirectory`（作業フォルダー）、`engineOptions`（USI オプションの名前と文字列値）も指定できます。USI オプションは `usiok` の後、`isready` の前に `setoption` で渡します。
相対の作業フォルダーは設定ファイルのあるフォルダーを基準に解決します。無指定の場合は実行ファイルのあるフォルダーを使います。
Ctrl+C で終了します。通信ログと閲覧用 `review.json` の既定保存先は `%LOCALAPPDATA%/OasisShogi/CsaConnector/Logs`、記事分析用棋譜は同じ親フォルダーの `Records` です。設定の `recordDirectory` で棋譜の保存先を指定できます。相対パスは設定ファイルのフォルダーを基準にします。ゲームオアシス経由ではロビーのデータフォルダーを基準に保存します。

## 分析記事用棋譜

１局ごとに一意な `*.shogi.json`（`format: oasisshogi-record`, `schemaVersion: 1`）を保存します。KIF ではなく、分析情報を含む独自 JSON です。中断・エラー時も取得済みの局面を残します。開始前に取り消された組み合わせは result.code が pairing-rejected、gameStartedAt が null になります。これは対局済み棋譜・勝敗として集計しません。

- `gameId`、開始・終了日時（時差付き）、サーバー、サーバーが通知した対局名・対局条件・レーティング等。
- `blackPlayer` / `whitePlayer`、`ourSide`、`initialSfen`、USI 表記の全着手 `moves`、結果、終了理由。
- `timeControl` と各着手の `moveDetails`：消費秒、両者の残り秒、サーバー確認日時。開始時に再送された着手は `initialReplay` で区別し、過去の確認日時を推測しません。
- `engine`：USI の名前・作者、設定された実行ファイルの SHA-256、安全な数値・真偽値オプション。省いたオプションの数も記録します。
- `decisions`：自分のエンジンの思考開始・終了日時、実測思考時間、`go` の時間条件、最善手、探索深さ、ノード数、NPS、評価値、詰み、評価の上下限、MultiPV と読み筋（エンジンが通知した項目のみ）。

`decisions.positionPly` は思考した局面の手数（初期局面を 0 とする）で、確定着手の `decisionId` と対応します。投了など、盤上に着手されなかった判断も保存します。各 MultiPV の最新情報を保存し、思考中の全更新履歴は保存しません。
評価値の視点は `scorePerspective: engine`、つまりその思考エンジン側です。先手視点のグラフにするなら後手の評価値を反転します。詰み・上下限付き評価は通常の確定評価値と区別してください。仕様は[USI プロトコル](https://shogidokoro2.stars.ne.jp/usi.html)を参照してください。

`initialSfen` に `moves` を順に適用すれば対局を再現できます。記事では対局条件・結果を冒頭に、局面図とその局面の評価・読み筋・消費時間を組み合わせて利用できます。相手エンジンの評価や通知されなかった情報は補完しません。
棋譜にはパスワード・起動引数・作業フォルダー・実行ファイルのパス・自由文の `info string` は含めません。通信ログは別の診断資料なので、そのまま記事に転載せず確認してください。

CSA のパスワードは平文で通信されます。他のサービスと共用しないでください。
`*.local.json` は個人設定で、リポジトリーと配布 ZIP に含めません。配布例のパスワードは空です。

## プラットフォームとの通信

`--connector-info` はマニフェストを JSON で返します。
`--stdio` は UTF-8 JSON Lines の `game-oasis.csa-stdio.v1` を提供します。
起動直後の `ready` 通知の後、次のようなリクエストを標準入力で受け付けます。

```json
{"version":1,"requestId":"check-1","method":"start","configPath":"C:/settings/floodgate.local.json","mode":"check"}
{"version":1,"requestId":"stop-1","method":"stop"}
{"version":1,"requestId":"exit-1","method":"goodbye"}
```

`start` の mode は `check`、`play`、`play-continuous`。同時実行は１つです。連続対局対応はマニフェストの `continuous-play` capability で判定します。
`initConfig` は configPath に新しい個人設定を作成します。既存ファイルは上書きしません。
出力は `version`, `connectorId`, `kind`, `requestId`, `data` を持ちます。
kind は `ready`, `response`, `status`, `state`, `gameCompleted`, `waiting`, `recordSaved`, `completed`, `error`, `closed`。`recordSaved.data.path` は保存済み棋譜の絶対パスです。連続対局の `completed` は全体を停止したときだけ通知し、各局終了は `gameCompleted`、次局待ちは `waiting` で通知します。
state は盤面81マス・持ち駒・手番・手数・対局者・結果のスナップショットです。
stop は実行中の操作を取り消し、goodbye と標準入力の EOF は操作を取り消して終了します。
`--parent-process-id` と `--parent-process-start-time`（UTC ticks）を両方指定すると親の終了時にも停止します。

## 外部 GUI モジュール

この開発版は connector.json の guiModule で OasisShogi.Connectors.Csa.Gui.dll の CsaConnectorGuiModule を宣言します。ゲームオアシス本体に将棋コードを含めず、コネクターパッケージ側から接続先選択・EngineSelector・接続・盤面表示を提供します。
API v1対応の本体と一式のpublish出力を使用してください。ロード済みGUIの更新はロビーの再起動後に反映します。旧本体はマニフェストの追加項目を無視して従来の画面を使用します。

### きふわらべのフィボナッチ・ジッター再接続

連続対局で通信が切れると、1、1、2、3、5、8…分に毎回 0～10% のジッターを加えて再接続します。通信エラーから30日を過ぎて実行する最初の再試行に失敗したら、自動再接続を終了します。認証拒否や設定・エンジンの異常では再接続せず、STOP は待機を取り消します。対局途中の切断では棋譜を保存し、再接続後は次の対局を待ちます。
