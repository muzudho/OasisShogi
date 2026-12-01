using System.Globalization;
using System.Text;
using OasisShogi.Rules;

internal static class CsaPosition
{
    private static readonly Dictionary<string, (char Symbol, bool Promoted)> Codes = new()
    {
        ["FU"] = ('P', false), ["KY"] = ('L', false), ["KE"] = ('N', false),
        ["GI"] = ('S', false), ["KI"] = ('G', false), ["KA"] = ('B', false),
        ["HI"] = ('R', false), ["OU"] = ('K', false), ["TO"] = ('P', true),
        ["NY"] = ('L', true), ["NK"] = ('N', true), ["NG"] = ('S', true),
        ["UM"] = ('B', true), ["RY"] = ('R', true),
    };

    public static string ToSfen(IReadOnlyList<string> lines)
    {
        var pieces = new BoardPiece[81];
        var seen = new HashSet<int>();
        var hands = new Dictionary<char, int>();
        string? turn = null;
        foreach (var line in lines)
        {
            if (line is "+" or "-") { turn = line == "+" ? "b" : "w"; continue; }
            if (line.Length >= 2 && line[0] == 'P' && line[1] is >= '1' and <= '9')
            {
                var rank = line[1] - '1';
                if (!seen.Add(rank) || line.Length != 29) throw new FormatException("Invalid CSA board row.");
                for (var file = 0; file < 9; file++)
                {
                    var cell = line.Substring(2 + file * 3, 3);
                    if (cell == " * ") continue;
                    if (cell[0] is not ('+' or '-') || !Codes.TryGetValue(cell[1..], out var kind))
                        throw new FormatException("Invalid CSA board piece.");
                    pieces[rank * 9 + file] = new(cell[0] == '+' ? kind.Symbol : char.ToLowerInvariant(kind.Symbol), kind.Promoted);
                }
            }
            else if (line.StartsWith("P+", StringComparison.Ordinal) || line.StartsWith("P-", StringComparison.Ordinal))
            {
                if ((line.Length - 2) % 4 != 0) throw new FormatException("Invalid CSA hand.");
                for (var i = 2; i < line.Length; i += 4)
                {
                    if (line.Substring(i, 2) != "00" || !Codes.TryGetValue(line.Substring(i + 2, 2), out var kind) ||
                        kind.Promoted || kind.Symbol == 'K') throw new FormatException("Unsupported CSA hand piece.");
                    var symbol = line[1] == '+' ? kind.Symbol : char.ToLowerInvariant(kind.Symbol);
                    hands[symbol] = hands.GetValueOrDefault(symbol) + 1;
                }
            }
        }
        if (seen.Count != 9 || turn is null) throw new FormatException("CSA summary requires nine board rows and starting side.");
        var placement = new StringBuilder();
        for (var rank = 0; rank < 9; rank++)
        {
            if (rank != 0) placement.Append('/');
            var empty = 0;
            for (var file = 0; file < 9; file++)
            {
                var piece = pieces[rank * 9 + file];
                if (piece.Symbol == '\0') { empty++; continue; }
                if (empty > 0) { placement.Append(empty); empty = 0; }
                if (piece.Promoted) placement.Append('+');
                placement.Append(piece.Symbol);
            }
            if (empty > 0) placement.Append(empty);
        }
        var inventory = new StringBuilder();
        foreach (var symbol in "RBGSNLPrbgsnlp")
        {
            var count = hands.GetValueOrDefault(symbol);
            if (count == 0) continue;
            if (count > 1) inventory.Append(count);
            inventory.Append(symbol);
        }
        return $"{placement} {turn} {(inventory.Length == 0 ? "-" : inventory)} 1";
    }

    public static string ToCsa(BoardFrame frame, Move move)
    {
        var piece = move.Drop != PieceKind.Empty
            ? new BoardPiece(Position.Symbols[(int)move.Drop], false) : frame.Pieces[move.From];
        var kind = Codes.Single(pair => pair.Value.Symbol == char.ToUpperInvariant(piece.Symbol) &&
            pair.Value.Promoted == (piece.Promoted || move.Promote)).Key;
        static string Square(int index) => $"{9 - index % 9}{index / 9 + 1}";
        return (frame.BlackToPlay ? "+" : "-") + (move.Drop == PieceKind.Empty ? Square(move.From) : "00") + Square(move.To) + kind;
    }

    public static Move ReadMove(string line, Position position, BoardFrame frame)
    {
        var body = line.Split(',')[0];
        var candidates = position.LegalMoves().Where(move => ToCsa(frame, move) == body).ToArray();
        return candidates.Length == 1 ? candidates[0] : throw new FormatException("Invalid CSA move in the current position.");
    }

    public static double UsedTime(string line)
    {
        var time = line.Split(',').Skip(1).FirstOrDefault(part => part.StartsWith('T'));
        if (time is null) return 0;
        if (!double.TryParse(time.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var used) || !double.IsFinite(used))
            throw new FormatException("Invalid CSA elapsed time.");
        return used;
    }
}

internal sealed class CsaSummary
{
    public Dictionary<string, string> Fields { get; } = new(StringComparer.Ordinal);
    public List<string> PositionLines { get; } = [];
    public string Sfen => CsaPosition.ToSfen(PositionLines);
    public bool OurBlack => Fields.GetValueOrDefault("Your_Turn") switch
    {
        "+" => true, "-" => false, _ => throw new FormatException("CSA Your_Turn is missing."),
    };

    public static async Task<CsaSummary> Read(CsaConnection connection, CancellationToken cancellation)
    {
        var summary = new CsaSummary();
        var section = "";
        while (await connection.Read(cancellation) is { } line && line != "END Game_Summary")
        {
            if (line.StartsWith("BEGIN ", StringComparison.Ordinal)) { section = line[6..]; continue; }
            if (line.StartsWith("END ", StringComparison.Ordinal)) { section = ""; continue; }
            if (section == "Position") { summary.PositionLines.Add(line); continue; }
            var colon = line.IndexOf(':');
            if (colon >= 0) summary.Fields[(section == "" ? "" : section + "/") + line[..colon]] = line[(colon + 1)..];
        }
        if (summary.Fields.GetValueOrDefault("Protocol_Mode", "Server") != "Server" ||
            summary.Fields.GetValueOrDefault("Format") != "Shogi 1.0")
            throw new FormatException("Unsupported CSA summary format.");
        return summary;
    }

    public double TimeValue(bool black, string field, double fallback = 0)
    {
        var side = black ? "Time+/" : "Time-/";
        var raw = Fields.GetValueOrDefault(side + field) ?? Fields.GetValueOrDefault("Time/" + field);
        if (raw is null) return fallback;
        if (!double.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var value) || !double.IsFinite(value))
            throw new FormatException("Invalid CSA time settings.");
        return value;
    }

    public double UnitSeconds(bool black)
    {
        var side = black ? "Time+/" : "Time-/";
        var raw = Fields.GetValueOrDefault(side + "Time_Unit") ?? Fields.GetValueOrDefault("Time/Time_Unit", "1sec");
        if (!System.Text.RegularExpressions.Regex.IsMatch(raw, "\\A[0-9]+(?:msec|sec|min)\\z"))
            throw new FormatException("Unsupported CSA time unit.");
        var multiplier = raw.EndsWith("msec", StringComparison.Ordinal) ? 0.001 : raw.EndsWith("min", StringComparison.Ordinal) ? 60 : 1;
        var digits = new string(raw.TakeWhile(char.IsAsciiDigit).ToArray());
        if (digits.Length == 0 || !double.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var units) || units <= 0)
            throw new FormatException("Invalid CSA time unit.");
        return units * multiplier;
    }
}
