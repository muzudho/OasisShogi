using System.Net;
using System.Net.Sockets;
using System.Text;
using OasisShogi.Rules;

internal static class CsaChecks
{
    internal static readonly string[] StartRows =
    [
        "P1-KY-KE-GI-KI-OU-KI-GI-KE-KY",
        "P2 * -HI *  *  *  *  * -KA * ",
        "P3-FU-FU-FU-FU-FU-FU-FU-FU-FU",
        "P4 *  *  *  *  *  *  *  *  * ",
        "P5 *  *  *  *  *  *  *  *  * ",
        "P6 *  *  *  *  *  *  *  *  * ",
        "P7+FU+FU+FU+FU+FU+FU+FU+FU+FU",
        "P8 * +KA *  *  *  *  * +HI * ",
        "P9+KY+KE+GI+KI+OU+KI+GI+KE+KY", "P+", "P-", "+",
    ];

    public static async Task Run(Action<bool, string> check)
    {
        var frame = BoardRecord.Create(null, []).Frames[0];
        var position = Position.Start();
        var move = position.LegalMoves().Single(m => m.ToUsi() == "7g7f");
        check(CsaPosition.ToCsa(frame, move) == "+7776FU", "USI to CSA move");
        check(CsaPosition.ReadMove("+7776FU,T12", position, frame) == move, "CSA to legal USI move");
        check(CsaPosition.UsedTime("+7776FU,T12") == 12, "CSA elapsed time");
        var sfen = CsaPosition.ToSfen(StartRows);
        check(BoardRecord.Create(sfen, []).Frames[0].Pieces.SequenceEqual(frame.Pieces), "CSA summary board to SFEN");
        var captureSfen = "4k4/9/9/4+p4/4R4/9/9/9/4K4 b P 1";
        var capture = Position.FromCommand(("sfen " + captureSfen).Split(' '));
        var captureFrame = BoardRecord.Create(captureSfen, []).Frames[0];
        check(CsaPosition.ToCsa(captureFrame, capture.LegalMoves().Single(m => m.ToUsi() == "P*4e")) == "+0045FU", "CSA drop encoding");
        var promotionSfen = "k8/4P4/9/9/9/9/9/9/4K4 b - 1";
        var promotion = Position.FromCommand(("sfen " + promotionSfen).Split(' '));
        check(CsaPosition.ToCsa(BoardRecord.Create(promotionSfen, []).Frames[0], promotion.LegalMoves().Single(m => m.ToUsi() == "5b5a+")) == "+5251TO", "CSA promoted-piece encoding");

        await ProbeTest(check);
        await MatchTest(check, ourBlack: true);
        await MatchTest(check, ourBlack: false);
    }

    private static CsaSettings Settings(int port) => new()
    {
        Host = "127.0.0.1", Port = port, Username = "KifuwarabeMaple", Password = "test-only-password",
        ConnectTimeoutSeconds = 5, ResponseTimeoutSeconds = 5,
    };

    private static async Task ProbeTest(Action<bool, string> check)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var settings = Settings(((IPEndPoint)listener.LocalEndpoint).Port);
        var server = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            using var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII);
            using var writer = new StreamWriter(stream, Encoding.ASCII) { AutoFlush = true, NewLine = "\n" };
            check(await reader.ReadLineAsync() == "LOGIN KifuwarabeMaple test-only-password", "CSA login command");
            await writer.WriteLineAsync("LOGIN:KifuwarabeMaple OK");
            check(await reader.ReadLineAsync() == "LOGOUT", "CSA logout command");
            await writer.WriteLineAsync("LOGOUT:completed");
        });
        var log = new List<string>();
        await using (var connection = new CsaConnection(settings, log.Add))
        {
            await connection.Login(default);
            await connection.Logout(default);
        }
        await server.WaitAsync(TimeSpan.FromSeconds(10));
        check(log.All(line => !line.Contains(settings.Password)) && log.Any(line => line.Contains("[redacted]")), "CSA password absent from logs");
        var rejected = false;
        try { new CsaSettings { Password = "x\nLOGOUT" }.Validate(); } catch (FormatException) { rejected = true; }
        check(rejected, "reject CSA command injection in credentials");
    }

    private static async Task MatchTest(Action<bool, string> check, bool ourBlack)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var settings = Settings(((IPEndPoint)listener.LocalEndpoint).Port);
        var server = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            using var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII);
            using var writer = new StreamWriter(stream, Encoding.ASCII) { AutoFlush = true, NewLine = "\n" };
            await reader.ReadLineAsync();
            await writer.WriteLineAsync("LOGIN:KifuwarabeMaple OK");
            string[] summary =
            [
                "BEGIN Game_Summary", "Protocol_Version:1.2", "Format:Shogi 1.0", "Game_ID:local-check",
                "Name+:Black", "Name-:White", "Your_Turn:" + (ourBlack ? "+" : "-"), "To_Move:+", "Max_Moves:512",
                "BEGIN Time", "Time_Unit:1sec", "Total_Time:300", "Increment:10", "END Time", "BEGIN Position",
                ..StartRows, "END Position", "END Game_Summary",
            ];
            foreach (var line in summary) await writer.WriteLineAsync(line);
            check(await reader.ReadLineAsync() == "AGREE", "CSA agrees after parsing summary");
            await writer.WriteLineAsync("START:local-check");
            var position = Position.Start();
            var record = BoardRecord.Create(null, []);
            var moves = new List<string>();
            if (!ourBlack)
            {
                await writer.WriteLineAsync("+7776FU,T1");
                position = position.Apply(position.LegalMoves().Single(m => m.ToUsi() == "7g7f"));
                moves.Add("7g7f");
                record = BoardRecord.Create(null, moves);
            }
            var ours = await reader.ReadLineAsync() ?? throw new Exception("No remote move");
            var move = CsaPosition.ReadMove(ours, position, record.Frames[^1]);
            check((ours[0] == '+') == ourBlack, "CSA sends only our side's legal move");
            moves.Add(move.ToUsi());
            await writer.WriteLineAsync(ours + ",T2");
            // End the match immediately; the client must accept the server's adjudication.
            await writer.WriteLineAsync("#RESIGN");
            await writer.WriteLineAsync("#WIN");
            check(await reader.ReadLineAsync() == "LOGOUT", "CSA logs out after one game");
            await writer.WriteLineAsync("LOGOUT:completed");
        });
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var result = await CsaRemoteMatch.Run(settings, cancellation: deadline.Token);
        await server.WaitAsync(TimeSpan.FromSeconds(10));
        check(result.Result?.Code == (ourBlack ? "black-win" : "white-win"), "CSA server result maps to correct winner");
        check(result.Frames.Count == (ourBlack ? 2 : 3), "CSA self-echo is applied once");
        check((ourBlack ? result.BlackPlayer : result.WhitePlayer).RemainingSeconds == 308, "CSA elapsed time and Fischer increment");
    }
}
