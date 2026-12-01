# CSA Connector

OasisShogi の CSA 通信・USI エンジン実行を独立したプロセスで提供します。
配布フォルダーの `OasisShogi.CsaConnector.exe` と `connector.json` は一緒に置いてください。
ゲームオアシスへの登録には CSA transport に対応したビルドが必要です。公開済み v4.3.0 は CGOS transport のみ対応しています。

## 単独実行

```powershell
.\OasisShogi.CsaConnector.exe --init-config .\floodgate.local.json
# 生成した JSON の接続先・ログイン名・エンジンを確認してから実行
.\OasisShogi.CsaConnector.exe --check --config .\floodgate.local.json
.\OasisShogi.CsaConnector.exe --play --config .\floodgate.local.json
```

`--check` はログイン・ログアウトだけを行い、対局待ちには入りません。
`--play` は１対局を行います。`engine` が `random` なら内蔵のランダム USI エンジン、パスなら外部 USI エンジンを起動します。
外部エンジンの相対パスは設定ファイルのあるフォルダーを基準に解決します。
Ctrl+C で終了します。棋譜・通信ログの既定保存先は `%LOCALAPPDATA%/OasisShogi/CsaConnector/Logs` です。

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

`start` の mode は `check` または `play`。同時実行は１つです。
`initConfig` は configPath に新しい個人設定を作成します。既存ファイルは上書きしません。
出力は `version`, `connectorId`, `kind`, `requestId`, `data` を持ちます。
kind は `ready`, `response`, `status`, `state`, `completed`, `error`, `closed`。
state は盤面81マス・持ち駒・手番・手数・対局者・結果のスナップショットです。
stop は実行中の操作を取り消し、goodbye と標準入力の EOF は操作を取り消して終了します。
`--parent-process-id` と `--parent-process-start-time`（UTC ticks）を両方指定すると親の終了時にも停止します。
