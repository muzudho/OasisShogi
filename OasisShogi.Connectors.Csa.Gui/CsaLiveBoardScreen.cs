namespace OasisShogi.Connectors.Csa.Gui;

using Microsoft.Xna.Framework;
using StationeryUI.MonoGame;
using StationeryUI.MonoGame.Controls.Button;
using System.Text.Json;

public static class CsaLiveBoardScreen
{
    public static Button Back { get; } = new(new(1210, 128, 240, 58), "CONNECTION", .32f);
    public static Button Lobby { get; } = new(new(1480, 128, 210, 58), "LOBBY", .38f);
    public static void Draw(StationeryDrawingTools draw, Point mousePosition, JsonElement? snapshot, string status, Action? background = null)
    {
        var mouse = draw.ToVirtualPoint(mousePosition); draw.Begin(); if(background is not null)background();else draw.FillRectangle(new(0,0,1920,1080),new Color(235,239,242));
        draw.FillRectangle(new(100, 76, 1720, 932), new Color(21, 25, 32));
        void Text(string text, int x, int y, int width, int height, float scale = .4f, Color? color = null) =>
            draw.DrawDynamicText(text.Length > 90 ? text[..87] + "..." : text, new(x, y, width, height), color ?? Color.White, scale);
        Text("CSA 対局", 180, 128, 1000, 70, .7f); Back.Draw(mouse, draw); Lobby.Draw(mouse, draw);
        if (snapshot is { ValueKind: JsonValueKind.Object } state && state.TryGetProperty("pieces", out var pieces) && pieces.ValueKind == JsonValueKind.Array && pieces.GetArrayLength() == 81)
        {
            string Name(string key) => state.TryGetProperty(key, out var player) && player.ValueKind == JsonValueKind.Object &&
                player.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String ? name.GetString()! : "--";
            Text("▽後手  " + Name("whitePlayer"), 180, 216, 1450, 44, .4f);
            Text("▲先手  " + Name("blackPlayer"), 180, 264, 1450, 44, .4f);
            const int left = 560, top = 330, cell = 60;
            draw.FillRectangle(new(left, top, cell * 9, cell * 9), new Color(217, 177, 112));
            for (var row = 0; row < 9; row++)
            for (var column = 0; column < 9; column++)
            {
                var x = left + column * cell; var y = top + row * cell;
                draw.FillRectangle(new(x, y, 1, cell), new Color(75, 54, 29)); draw.FillRectangle(new(x, y, cell, 1), new Color(75, 54, 29));
                var piece = pieces[row * 9 + column]; var symbol = piece.ValueKind == JsonValueKind.String ? piece.GetString() ?? "" : "";
                if (symbol.Length > 0)
                {
                    var isWhite = char.IsLower(symbol[^1]);
                    Text(Piece(symbol), x + 13, y + 14, 42, 44, .48f, isWhite ? new Color(125, 40, 27) : new Color(35, 29, 21));
                    Text(isWhite ? "▽" : "▲", x + 38, y + 2, 19, 18, .18f, new Color(75, 54, 29));
                }
            }
            draw.FillRectangle(new(left + cell * 9, top, 1, cell * 9), new Color(75, 54, 29));
            draw.FillRectangle(new(left, top + cell * 9, cell * 9, 1), new Color(75, 54, 29));
            for (var i = 0; i < 9; i++) Text((9 - i).ToString(), left + i * cell + 24, top - 28, 30, 24, .25f);
            if (state.TryGetProperty("hands", out var hands) && hands.ValueKind == JsonValueKind.Object)
            {
                Text("▽後手の持ち駒", 180, 390, 340, 42, .35f);
                Text(FormatHands(hands, false), 180, 445, 340, 250, .4f);
                Text("▲先手の持ち駒", 1160, 620, 480, 42, .35f);
                Text(FormatHands(hands, true), 1160, 680, 480, 170, .4f);
            }
            var move = state.TryGetProperty("moveNumber", out var number) && number.ValueKind == JsonValueKind.Number && number.TryGetInt32(out var value) ? value : 0;
            var turn = state.TryGetProperty("blackToPlay", out var black) && black.ValueKind is JsonValueKind.True or JsonValueKind.False ? black.GetBoolean() ? "▲先手の手番" : "▽後手の手番" : "";
            var result = state.TryGetProperty("result", out var outcome) && outcome.ValueKind == JsonValueKind.Object && outcome.TryGetProperty("caption", out var caption) && caption.ValueKind == JsonValueKind.String ? caption.GetString() ?? "" : "";
            Text($"{move} 手目  " + (result.Length > 0 ? result : turn), 180, 910, 1450, 44, .43f);
        }
        else Text("対局データを待っています。接続画面から状態を確認できます。", 180, 350, 1450, 100, .45f);
        Text(status, 180, 963, 1500, 30, .28f, new Color(255, 210, 145)); draw.End();
    }
    public static string FormatHands(JsonElement hand, bool black)
    {
        if (hand.ValueKind != JsonValueKind.Object) return "なし";
        string[] symbols = ["P", "L", "N", "S", "G", "B", "R"];
        string[] names = ["歩", "香", "桂", "銀", "金", "角", "飛"];
        var values = new List<string>();
        for (var i = 0; i < symbols.Length; i++)
            if (hand.TryGetProperty(black ? symbols[i] : symbols[i].ToLowerInvariant(), out var item) && item.ValueKind == JsonValueKind.Number && item.TryGetInt32(out var count) && count > 0)
                values.Add(names[i] + count);
        return values.Count == 0 ? "なし" : string.Join("  ", values);
    }
    private static string Piece(string symbol) => symbol.ToUpperInvariant() switch
    { "P" => "歩", "L" => "香", "N" => "桂", "S" => "銀", "G" => "金", "B" => "角", "R" => "飛", "K" => "玉", "+P" => "と", "+L" => "杏", "+N" => "圭", "+S" => "全", "+B" => "馬", "+R" => "龍", _ => "?" };
}
