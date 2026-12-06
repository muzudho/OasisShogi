internal readonly record struct BoardPiece(char Symbol, bool Promoted)
{
    public bool IsBlack => char.IsUpper(Symbol);
    public string Glyph => (char.ToUpperInvariant(Symbol), Promoted) switch
    {
        ('P', true) => "と", ('L', true) => "杏", ('N', true) => "圭", ('S', true) => "全",
        ('B', true) => "馬", ('R', true) => "龍", ('P', _) => "歩", ('L', _) => "香",
        ('N', _) => "桂", ('S', _) => "銀", ('G', _) => "金", ('B', _) => "角",
        ('R', _) => "飛", ('K', _) => IsBlack ? "玉" : "王", _ => "",
    };
}

internal sealed record BoardFrame(BoardPiece[] Pieces, int? LastMove, bool BlackToPlay,
    IReadOnlyDictionary<char, int> Hands);
internal sealed record BoardRecord(IReadOnlyList<BoardFrame> Frames)
{
    public PlayerDisplay BlackPlayer { get; init; } = new("先手プレイヤー");
    public PlayerDisplay WhitePlayer { get; init; } = new("後手プレイヤー");
    public GameResult? Result { get; init; }
    private const string StartSfen = "lnsgkgsnl/1r5b1/ppppppppp/9/9/9/PPPPPPPPP/1B5R1/LNSGKGSNL b - 1";

    public static BoardRecord Create(string? sfen, IReadOnlyList<string> moves)
    {
        var position = (sfen ?? StartSfen).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (position.Length != 4 || position[1] is not ("b" or "w"))
            throw new FormatException("Expected the four fields of SFEN.");
        var board = ReadPlacement(position[0]);
        var hands = ReadHands(position[2]);
        var black = position[1] == "b";
        var frames = new List<BoardFrame> { new(board, null, black, hands) };
        foreach (var move in moves)
        {
            if (string.IsNullOrWhiteSpace(move) || move.Length is not (4 or 5) || move.Length == 5 && move[4] != '+')
                throw new FormatException("Invalid USI record move.");
            board = (BoardPiece[])board.Clone();
            hands = new Dictionary<char, int>(hands);
            var to = ReadSquare(move[2], move[3]);
            if (move[1] == '*')
            {
                if (move.Length != 4 || !"PLNSGBR".Contains(move[0]) || board[to].Symbol != '\0')
                    throw new FormatException($"Invalid drop: {move}");
                board[to] = new(black ? move[0] : char.ToLowerInvariant(move[0]), false);
                var symbol = board[to].Symbol;
                if (hands.GetValueOrDefault(symbol) == 0)
                    throw new FormatException($"No piece in hand for drop: {move}");
                hands[symbol]--;
            }
            else
            {
                var from = ReadSquare(move[0], move[1]);
                var piece = board[from];
                var target = board[to];
                if (piece.Symbol == '\0' || piece.IsBlack != black ||
                    target.Symbol != '\0' && (target.IsBlack == black || char.ToUpperInvariant(target.Symbol) == 'K') ||
                    move.Length == 5 && (piece.Promoted || !"PLNSBR".Contains(char.ToUpperInvariant(piece.Symbol))))
                    throw new FormatException($"Invalid board update: {move}");
                board[to] = move.Length == 5 ? piece with { Promoted = true } : piece;
                board[from] = default;
                if (target.Symbol != '\0')
                {
                    var captured = black ? char.ToUpperInvariant(target.Symbol) : char.ToLowerInvariant(target.Symbol);
                    hands[captured] = hands.GetValueOrDefault(captured) + 1;
                }
            }
            black = !black;
            frames.Add(new(board, to, black, hands));
        }
        return new(frames.AsReadOnly());
    }

    private static Dictionary<char, int> ReadHands(string field)
    {
        var hands = new Dictionary<char, int>();
        if (field == "-") return hands;
        var count = 0;
        foreach (var symbol in field)
        {
            if (symbol is >= '0' and <= '9')
            {
                if (count == 0 && symbol == '0' || count > 100)
                    throw new FormatException("Invalid SFEN hand count.");
                count = count * 10 + symbol - '0';
                continue;
            }
            if (!"PLNSGBRplnsgbr".Contains(symbol) || hands.ContainsKey(symbol))
                throw new FormatException("Invalid SFEN hand piece.");
            hands[symbol] = count == 0 ? 1 : count;
            count = 0;
        }
        if (count != 0) throw new FormatException("Missing SFEN hand piece.");
        return hands;
    }

    private static BoardPiece[] ReadPlacement(string placement)
    {
        var ranks = placement.Split('/');
        var board = new BoardPiece[81];
        if (ranks.Length != 9) throw new FormatException("SFEN requires nine ranks.");
        for (var row = 0; row < ranks.Length; row++)
        {
            var column = 0;
            var promoted = false;
            foreach (var symbol in ranks[row])
            {
                if (!promoted && symbol is >= '1' and <= '9')
                {
                    column += symbol - '0';
                    continue;
                }
                if (!promoted && symbol == '+')
                {
                    promoted = true;
                    continue;
                }
                var kind = char.ToUpperInvariant(symbol);
                if (column >= 9 || !"PLNSGBRK".Contains(kind) || promoted && !"PLNSBR".Contains(kind))
                    throw new FormatException("Invalid SFEN piece placement.");
                board[9 * row + column++] = new(symbol, promoted);
                promoted = false;
            }
            if (column != 9 || promoted) throw new FormatException("Invalid SFEN rank width.");
        }
        return board;
    }

    private static int ReadSquare(char file, char rank)
    {
        if (file is < '1' or > '9' || rank is < 'a' or > 'i') throw new FormatException("Invalid USI square.");
        return (rank - 'a') * 9 + ('9' - file);
    }
}

internal sealed record PlayerDisplay(string Name, double? MainTimeSeconds = null, double? RemainingSeconds = null)
{
    public double? RemainingRatio => MainTimeSeconds is > 0 && RemainingSeconds is >= 0 &&
        double.IsFinite(MainTimeSeconds.Value) && double.IsFinite(RemainingSeconds.Value)
        ? Math.Clamp(RemainingSeconds.Value / MainTimeSeconds.Value, 0, 1) : null;
}

internal sealed record GameResult(string Code)
{
    public string Caption => Code switch
    {
        "black-win" => "先手の勝ち",
        "white-win" => "後手の勝ち",
        "repetition" => "千日手",
        "move-limit" => "引き分け（手数上限）",
        "black-time-loss" => "先手の時間切れ負け",
        "white-time-loss" => "後手の時間切れ負け",
        "draw" => "引き分け",
        "interrupted" => "対局中断",
        "pairing-rejected" => "対局成立取り消し（開始前）",
        "black-illegal-loss" => "先手の反則負け",
        "white-illegal-loss" => "後手の反則負け",
        "error" => "何らかのエラー",
        _ => throw new FormatException($"Unknown game result: {Code}"),
    };

    public static GameResult? Parse(string? code)
    {
        if (code is null) return null;
        var result = new GameResult(code);
        _ = result.Caption;
        return result;
    }
}
