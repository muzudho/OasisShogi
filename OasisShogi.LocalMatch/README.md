# 将棋ローカルマッチ

`OasisShogi.LocalMatch` は将棋用のトーナメントルール、Universal Forms 定義、カタログ、起動設定、時計を提供します。
画面そのものは GameOasis.Shared.Gui の TournamentRules / EngineSelector を使い、囲碁の設定・型を参照しません。

## 起動

リポジトリーのルートから `dotnet run --project OasisShogi.csproj -- --local-match` を実行します。
初期値は両者ランダムです。TOURNAMENT RULES でルールを選び、SELECT SENTE / GOTE ENGINE で先後のエンジンを選択します。
ADD ENGINE... で exe / dll を選べます。USI の確認とオプション適用は START 後のエンジン初期化時に行います。
単独起動ではアプリが選択一覧を用意します。ロビーから起動した場合はゲームオアシスが渡した登録済みエンジンとコンピューターのエントリーを表示します。
エントリーを選ぶと名前・実行ファイル・引数・作業フォルダー・オプションを引き継ぎます。別プロトコルのみ確認済みのエンジンは選べません。未確認のエンジンは対局開始時に USI を確認します。
引数、作業フォルダー、エンジンオプション、表示名を指定する場合は `--config <JSON>` を使います。
設定例は `examples/local-match.example.json`。実行ファイルや作業フォルダーの相対パスは設定ファイル基準です。

`--local-match --config <JSON> --headless` では準備画面・盤を開かず対局します。
盤を閉じると対局を中断・保存して準備画面に戻ります。終局後も盤は閉じず、棋譜を閲覧できます。
準備画面の CLOSE / Escape でアプリを終了します。

## トーナメントルール

平手、基本持ち時間、秒読み、１手ごとの加算時間、手数上限に対応します。
秒読みと加算は排他的です。基本持ち時間または秒読みが必要です。
手数上限は先後の着手を合わせて 1～512 手で、初期値512。上限局面が詰みなら勝敗を優先します。
秒読み型では `go btime ... wtime ... byoyomi ...`、加算型では `binc` / `winc` を送ります。
初期化中は対局時計を進めません。着手待ちには対局時計による期限を設け、超過は時間切れ負けです。
盤の残り時間バーには基本持ち時間を表示します。基本時間が尽きたあとの秒読み残秒は独立したバーには表示しません。

ルールの保存先は `%LOCALAPPDATA%/OasisShogi/LocalMatch/tournament-rules.local.json`。
既定の３件は読み込み時に提供し、保存操作まではファイルを作りません。
ID・順序を維持し、入力検証と古いスナップショットによる保存の拒否を行います。個人設定は Git 管理外です。

## 記録と対応範囲

記録先は既定で `%LOCALAPPDATA%/OasisShogi/LocalMatch/Records/<日時-ID>/`。
`recordDirectory` で変更できます。

- `review.json`：既存の `--launch-request` で再生できる棋譜。
- `record.json`：トーナメントルール、対局者、エンジン名・作者・オプション、着手、消費時間、USI の解析情報、結果、エラー。
- `usi.log`：両エンジンの通信ログ。

投了、合法手なし、反則手、時間切れ、四回同一局面の千日手、連続王手の千日手、手数上限、中断を扱います。
駒落ち・任意初期局面・人間の着手・入玉宣言判定・ponder は未対応です。`bestmove win` は現在は反則扱いです。
従来の `--engine-match` は疎通確認用の100ミリ秒指定を維持します。新しい時間設定を使う入口は `--local-match` です。

## ゲームオアシスのロビーから起動

外部ローカルアプリに対応したゲームオアシス本体が必要です。CSA コネクターとは別に登録します。

1. `scripts/Publish-LocalMatch.ps1` で配置用フォルダーを作ります（.NET 8 Desktop Runtime が必要）。
2. ロビーの［ローカルアプリ登録］から、そのフォルダーの `local-app.json` を選びます。
3. ロビーに現れる［将棋ローカルマッチ］を開きます。

`scripts/Publish-LocalMatch.ps1 -Register` または配置済み `OasisShogi.exe --register-with-game-oasis` でも登録できます。
別設定のロビーは `--register-with-game-oasis --data-directory <設定フォルダー>` で指定できます。同じ ID を再登録すると配置先が更新されます。
登録は `%LOCALAPPDATA%/KifuwarabeGo2026/local-applications.local.json` に保存されます。

ゲームオアシスは `local-app.json` の表示名と実行ファイルだけを解釈し、`--game-oasis-launch <非公開JSON>` で起動します。
起動情報はエンジンとコンピューターのエントリーだけで、CSA/CGOS のログイン名・パスワードを含めません。
ロビーを閉じても独立した対局ウィンドウは続行します。同じロビーからの重複起動は抑止します。
将棋の設定・画面・ルール・USI 処理は引き続き OasisShogi が所有し、プラットフォームへ将棋 DLL を追加しません。

## 検証

`dotnet run --project tests/OasisShogi.Checks.csproj -- --local-checks` でルール保存・時計・実エンジン二プロセス・終局・中断保存を検証します。
`--local-ui-smoke <出力フォルダー>` は対局を起動せず、準備・共通ルール選択・共通エンジン選択を描画して PNG を保存します。
