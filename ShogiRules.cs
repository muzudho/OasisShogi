// Legal move rules adapted from the sibling KifuwarabeShogiMaple project (muzudho).
namespace OasisShogi.Rules;

using System.Globalization;

internal enum PieceKind { Empty, Pawn, Lance, Knight, Silver, Gold, Bishop, Rook, King, Tokin, PromotedLance, PromotedKnight, PromotedSilver, Horse, Dragon }

internal readonly record struct Piece(PieceKind Kind, bool Black)
{
    public bool Exists => Kind != PieceKind.Empty;
}

internal readonly record struct Move(int From, int To, PieceKind Drop = PieceKind.Empty, bool Promote = false)
{
    private static string Square(int index) => $"{9 - index % 9}{(char)('a' + index / 9)}";

    public string ToUsi() => Drop == PieceKind.Empty
        ? Square(From) + Square(To) + (Promote ? "+" : "")
        : $"{Position.Symbols[(int)Drop]}*{Square(To)}";
}

internal sealed class Position
{
    private const string StartSfen = "lnsgkgsnl/1r5b1/ppppppppp/9/9/9/PPPPPPPPP/1B5R1/LNSGKGSNL";
    internal const string Symbols = " PLNSGBRK";
    private static readonly int[] PieceValues = [0, 100, 300, 320, 450, 550, 800, 1000, 0, 550, 550, 550, 550, 1000, 1200];
    private readonly Piece[] board;
    private readonly int[,] hands;
    private readonly bool black;

    private Position(Piece[] board, int[,] hands, bool black)
    {
        this.board = board;
        this.hands = hands;
        this.black = black;
    }

    public static Position Start() => ReadSfen(StartSfen, "b", "-");

    public static Position FromCommand(string[] words)
    {
        Position state;
        int cursor;
        if (words is ["startpos", ..])
        {
            state = Start();
            cursor = 1;
        }
        else if (words is ["sfen", var board, var turn, var hands, var moveNumber, ..] &&
                 int.TryParse(moveNumber, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number >= 1)
        {
            state = ReadSfen(board, turn, hands);
            cursor = 5;
        }
        else throw new FormatException("Expected position startpos or position sfen.");

        if (cursor == words.Length) return state;
        if (words[cursor++] != "moves") throw new FormatException("Expected moves after the position.");
        for (; cursor < words.Length; cursor++)
        {
            var found = false;
            foreach (var move in state.LegalMoves())
            {
                if (move.ToUsi() != words[cursor]) continue;
                state = state.Apply(move);
                found = true;
                break;
            }
            if (!found) throw new FormatException($"Illegal move: {words[cursor]}");
        }
        return state;
    }

    private static Position ReadSfen(string placement, string turn, string inventory)
    {
        var ranks = placement.Split('/');
        if (ranks.Length != 9 || turn is not ("b" or "w"))
            throw new FormatException("SFEN requires nine ranks and side b or w.");
        var board = new Piece[81];
        var hands = new int[2, 8];
        for (var rank = 0; rank < ranks.Length; rank++)
        {
            var file = 0;
            var promote = false;
            foreach (var symbol in ranks[rank])
            {
                if (!promote && symbol is >= '1' and <= '9')
                {
                    file += symbol - '0';
                    continue;
                }
                if (!promote && symbol == '+')
                {
                    promote = true;
                    continue;
                }
                var kind = ReadPiece(symbol);
                if (promote) kind = Promoted(kind);
                if (kind == PieceKind.Empty || file >= 9) throw new FormatException("Invalid SFEN rank.");
                board[rank * 9 + file++] = new(kind, char.IsUpper(symbol));
                promote = false;
            }
            if (file != 9 || promote) throw new FormatException("Invalid SFEN rank width.");
        }
        if (board.Count(p => p.Kind == PieceKind.King && p.Black) != 1 ||
            board.Count(p => p.Kind == PieceKind.King && !p.Black) != 1)
            throw new FormatException("SFEN requires one king per side.");
        if (inventory != "-")
        {
            var count = 0;
            foreach (var symbol in inventory)
            {
                if (symbol is >= '0' and <= '9')
                {
                    count = count * 10 + symbol - '0';
                    if (count is < 1 or > 18) throw new FormatException("Invalid SFEN hand count.");
                    continue;
                }
                var kind = ReadPiece(symbol);
                if (kind is PieceKind.Empty or PieceKind.King) throw new FormatException("Invalid piece in hand.");
                ref var quantity = ref hands[Side(char.IsUpper(symbol)), (int)kind];
                if (quantity != 0) throw new FormatException("Duplicate SFEN hand piece.");
                quantity = Math.Max(1, count);
                count = 0;
            }
            if (count != 0) throw new FormatException("SFEN hand count needs a piece.");
        }
        return new(board, hands, turn == "b");
    }

    public Move? BestMove()
    {
        Move? best = null;
        var bestScore = int.MinValue;
        foreach (var move in LegalMoves())
        {
            var next = Apply(move);
            var score = next.Material(black) + (next.InCheck(!black) ? 20 : 0);
            if (score <= bestScore) continue;
            best = move;
            bestScore = score;
        }
        return best;
    }

    public IEnumerable<Move> LegalMoves(bool allowDrops = true)
    {
        for (var from = 0; from < board.Length; from++)
        {
            var piece = board[from];
            if (!piece.Exists || piece.Black != black) continue;
            for (var to = 0; to < board.Length; to++)
            {
                var target = board[to];
                if ((target.Exists && target.Black == black) || target.Kind == PieceKind.King || !CanReach(piece, from, to)) continue;
                var distance = FarRank(to);
                if (!DeadRank(piece.Kind, distance))
                {
                    var ordinary = new Move(from, to);
                    if (!Apply(ordinary).InCheck(black)) yield return ordinary;
                }
                if (Promoted(piece.Kind) != PieceKind.Empty && (FarRank(from) < 3 || distance < 3))
                {
                    var promotion = new Move(from, to, Promote: true);
                    if (!Apply(promotion).InCheck(black)) yield return promotion;
                }
            }
        }
        if (!allowDrops) yield break;
        for (var kind = PieceKind.Pawn; kind <= PieceKind.Rook; kind++)
        {
            if (hands[Side(black), (int)kind] == 0) continue;
            for (var to = 0; to < board.Length; to++)
            {
                if (board[to].Exists || DeadRank(kind, FarRank(to)) || kind == PieceKind.Pawn && PawnInFile(to % 9)) continue;
                var drop = new Move(-1, to, kind);
                var next = Apply(drop);
                if (next.InCheck(black)) continue;
                // An adjacent pawn check cannot be blocked by a defensive drop.
                var ahead = to + (black ? -9 : 9);
                if (kind == PieceKind.Pawn && next.board[ahead] == new Piece(PieceKind.King, !black) &&
                    !next.LegalMoves(allowDrops: false).Any()) continue;
                yield return drop;
            }
        }
    }

    private bool PawnInFile(int file)
    {
        for (var i = file; i < board.Length; i += 9)
            if (board[i] == new Piece(PieceKind.Pawn, black)) return true;
        return false;
    }

    public Position Apply(Move move)
    {
        var nextBoard = (Piece[])board.Clone();
        var nextHands = (int[,])hands.Clone();
        if (move.Drop != PieceKind.Empty)
        {
            nextHands[Side(black), (int)move.Drop]--;
            nextBoard[move.To] = new(move.Drop, black);
        }
        else
        {
            var target = board[move.To];
            if (target.Exists) nextHands[Side(black), (int)Unpromoted(target.Kind)]++;
            var piece = board[move.From];
            nextBoard[move.To] = move.Promote ? piece with { Kind = Promoted(piece.Kind) } : piece;
            nextBoard[move.From] = default;
        }
        return new(nextBoard, nextHands, !black);
    }

    private bool InCheck(bool side)
    {
        var king = Array.IndexOf(board, new Piece(PieceKind.King, side));
        for (var source = 0; source < board.Length; source++)
            if (board[source] is { Exists: true } piece && piece.Black != side && CanReach(piece, source, king)) return true;
        return false;
    }

    private bool CanReach(Piece piece, int from, int to)
    {
        if (from == to) return false;
        var dx = to % 9 - from % 9;
        var dy = to / 9 - from / 9;
        var forward = piece.Black ? -dy : dy;
        var x = Math.Abs(dx);
        var y = Math.Abs(dy);
        var kingStep = x <= 1 && y <= 1;
        var diagonal = x == y;
        var straight = x == 0 || y == 0;
        return piece.Kind switch
        {
            PieceKind.Pawn => x == 0 && forward == 1,
            PieceKind.Lance => x == 0 && forward > 0 && PathClear(from, to, dx, dy),
            PieceKind.Knight => x == 1 && forward == 2,
            PieceKind.Silver => x <= 1 && (forward == 1 || forward == -1 && x == 1),
            PieceKind.Gold or PieceKind.Tokin or PieceKind.PromotedLance or PieceKind.PromotedKnight or PieceKind.PromotedSilver
                => kingStep && (forward != -1 || x == 0),
            PieceKind.Bishop => diagonal && PathClear(from, to, dx, dy),
            PieceKind.Rook => straight && PathClear(from, to, dx, dy),
            PieceKind.King => kingStep,
            PieceKind.Horse => kingStep || diagonal && PathClear(from, to, dx, dy),
            PieceKind.Dragon => kingStep || straight && PathClear(from, to, dx, dy),
            _ => false,
        };
    }

    private bool PathClear(int from, int to, int dx, int dy)
    {
        var step = Math.Sign(dx) + 9 * Math.Sign(dy);
        for (var square = from + step; square != to; square += step)
            if (board[square].Exists) return false;
        return true;
    }

    private int Material(bool own)
    {
        var score = 0;
        foreach (var piece in board)
            score += PieceValues[(int)piece.Kind] * (piece.Black == own ? 1 : -1);
        for (var kind = PieceKind.Pawn; kind <= PieceKind.Rook; kind++)
            score += (hands[Side(own), (int)kind] - hands[Side(!own), (int)kind]) * PieceValues[(int)kind];
        return score;
    }

    private int FarRank(int square) => black ? square / 9 : 8 - square / 9;
    private static int Side(bool black) => black ? 0 : 1;
    private static bool DeadRank(PieceKind kind, int distance) =>
        kind == PieceKind.Knight ? distance < 2 : distance == 0 && kind is PieceKind.Pawn or PieceKind.Lance;
    private static PieceKind ReadPiece(char symbol) => (PieceKind)Math.Max(0, Symbols.IndexOf(char.ToUpperInvariant(symbol)));
    private static PieceKind Promoted(PieceKind kind) => kind switch
    {
        PieceKind.Pawn => PieceKind.Tokin, PieceKind.Lance => PieceKind.PromotedLance,
        PieceKind.Knight => PieceKind.PromotedKnight, PieceKind.Silver => PieceKind.PromotedSilver,
        PieceKind.Bishop => PieceKind.Horse, PieceKind.Rook => PieceKind.Dragon,
        _ => PieceKind.Empty,
    };
    private static PieceKind Unpromoted(PieceKind kind) => kind switch
    {
        PieceKind.Tokin => PieceKind.Pawn, PieceKind.PromotedLance => PieceKind.Lance,
        PieceKind.PromotedKnight => PieceKind.Knight, PieceKind.PromotedSilver => PieceKind.Silver,
        PieceKind.Horse => PieceKind.Bishop, PieceKind.Dragon => PieceKind.Rook,
        _ => kind,
    };
}
