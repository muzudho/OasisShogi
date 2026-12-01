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

internal sealed record BoardFrame(BoardPiece[] Pieces, int? LastMove, bool BlackToPlay);
internal sealed record BoardRecord(IReadOnlyList<BoardFrame> Frames)
{
    private const string StartSfen = "lnsgkgsnl/1r5b1/ppppppppp/9/9/9/PPPPPPPPP/1B5R1/LNSGKGSNL b - 1";

    public static BoardRecord Create(string? sfen, IReadOnlyList<string> moves)
    {
        var position = (sfen ?? StartSfen).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (position.Length != 4 || position[1] is not ("b" or "w"))
            throw new FormatException("Expected the four fields of SFEN.");
        var board = ReadPlacement(position[0]);
        var black = position[1] == "b";
        var frames = new List<BoardFrame> { new(board, null, black) };
        foreach (var move in moves)
        {
            if (string.IsNullOrWhiteSpace(move) || move.Length is not (4 or 5) || move.Length == 5 && move[4] != '+')
                throw new FormatException("Invalid USI record move.");
            board = (BoardPiece[])board.Clone();
            var to = ReadSquare(move[2], move[3]);
            if (move[1] == '*')
            {
                if (move.Length != 4 || !"PLNSGBR".Contains(move[0]) || board[to].Symbol != '\0')
                    throw new FormatException($"Invalid drop: {move}");
                board[to] = new(black ? move[0] : char.ToLowerInvariant(move[0]), false);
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
            }
            black = !black;
            frames.Add(new(board, to, black));
        }
        return new(frames.AsReadOnly());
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
