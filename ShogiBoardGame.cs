using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using ButtonState = Microsoft.Xna.Framework.Input.ButtonState;
using Keys = Microsoft.Xna.Framework.Input.Keys;
using Color = Microsoft.Xna.Framework.Color;
using Rectangle = Microsoft.Xna.Framework.Rectangle;
using Vector2 = Microsoft.Xna.Framework.Vector2;
using Point = Microsoft.Xna.Framework.Point;
using Drawing = System.Drawing;

internal sealed class ShogiBoardGame : Game
{
    private static readonly Color Background = new(25, 32, 30);
    private static readonly Color Ink = new(44, 34, 25);
    private static readonly Color Paper = new(251, 233, 200);
    private static readonly Color Accent = new(246, 192, 112);
    private readonly BoardRecord record;
    private readonly Action? ready;
    private readonly Dictionary<(string Text, int Size), Texture2D> labels = new();
    private readonly Dictionary<(string Text, int Width), string> fittedNames = new();
    private SpriteBatch batch = null!;
    private Texture2D pixel = null!;
    private Texture2D pieceFace = null!;
    private int frame;
    private ButtonState previousClick;
    private Rectangle[] navigation = [];

    public ShogiBoardGame(BoardRecord record, Action? ready = null)
    {
        this.record = record;
        this.ready = ready;
        frame = record.Frames.Count - 1;
        _ = new GraphicsDeviceManager(this) { PreferredBackBufferWidth = 1100, PreferredBackBufferHeight = 860 };
        Window.Title = "OasisShogi";
        Window.AllowUserResizing = true;
        IsMouseVisible = true;
        Window.KeyDown += OnKeyDown;
    }

    protected override void LoadContent()
    {
        batch = new SpriteBatch(GraphicsDevice);
        pixel = new Texture2D(GraphicsDevice, 1, 1);
        pixel.SetData([Color.White]);
        using var bitmap = new Drawing.Bitmap(80, 88);
        using (var graphics = Drawing.Graphics.FromImage(bitmap))
        {
            graphics.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;
            Drawing.Point[] points = [new(40, 2), new(68, 17), new(78, 85), new(2, 85), new(12, 17)];
            using var fill = new Drawing.SolidBrush(Drawing.Color.White);
            graphics.FillPolygon(fill, points);
        }
        pieceFace = Upload(bitmap);
        ready?.Invoke();
    }

    protected override void Update(GameTime time)
    {
        var mouse = Mouse.GetState();
        if (IsActive && mouse.LeftButton == ButtonState.Pressed && previousClick == ButtonState.Released)
        {
            var action = Array.FindIndex(navigation, bounds => bounds.Contains(mouse.Position));
            if (action >= 0) Seek(action switch { 0 => -frame, 1 => -1, 2 => 1, _ => record.Frames.Count - 1 - frame });
        }
        previousClick = mouse.LeftButton;
        base.Update(time);
    }

    private void OnKeyDown(object? sender, InputKeyEventArgs input)
    {
        if (input.Key == Keys.Escape) Exit();
        Seek(input.Key switch
        {
            Keys.Home => -frame, Keys.End => record.Frames.Count - 1 - frame,
            Keys.Left => -1, Keys.Right => 1, _ => 0,
        });
    }

    private void Seek(int amount) => frame = Math.Clamp(frame + amount, 0, record.Frames.Count - 1);

    protected override void Draw(GameTime time)
    {
        GraphicsDevice.Clear(Background);
        var width = GraphicsDevice.Viewport.Width;
        var height = GraphicsDevice.Viewport.Height;
        var cell = Math.Min((width - 80) / 14, (height - 330) / 9);
        if (cell < 12)
        {
            navigation = [];
            return;
        }
        var edge = cell * 9;
        var left = (width - edge) / 2;
        var top = 243 + Math.Max(0, (height - 330 - edge) / 2);
        var board = record.Frames[frame];

        batch.Begin(samplerState: SamplerState.LinearClamp);
        Write("OasisShogi", new(width / 2, 36), 29, Paper);
        var panelWidth = width - 40;
        Fill(new(20, 65, panelWidth, 136), new(79, 98, 83));
        Fill(new(22, 67, panelWidth - 4, 132), new(49, 65, 57));
        DrawPlayer(record.WhitePlayer, false, !board.BlackToPlay, new(30, 75, panelWidth - 20, 40));
        DrawPlayer(record.BlackPlayer, true, board.BlackToPlay, new(30, 115, panelWidth - 20, 40));
        Write(frame == 0 ? "初期局面（0手目）" : $"{frame}手目",
            new(width / 2, 178), 20, Paper);
        var standWidth = cell * 2;
        var standHeight = cell * 4;
        DrawHand(board, false, new(left - standWidth - cell / 2, top, standWidth, standHeight), cell);
        DrawHand(board, true, new(left + edge + cell / 2, top + edge - standHeight, standWidth, standHeight), cell);
        Fill(new(left - 8, top - 8, edge + 16, edge + 16), Ink);
        Fill(new(left, top, edge, edge), new(224, 182, 118));
        if (board.LastMove is int last)
            Fill(new(left + last % 9 * cell, top + last / 9 * cell, cell, cell), Accent);
        for (var index = 0; index <= 9; index++)
        {
            Fill(new(left + index * cell, top, 1, edge), Ink);
            Fill(new(left, top + index * cell, edge, 1), Ink);
            if (index == 9) continue;
            Write((9 - index).ToString(), new(left + index * cell + cell / 2, top - 21), 13, Paper);
            Write("一二三四五六七八九"[index].ToString(), new(left + edge + 21, top + index * cell + cell / 2), 13, Paper);
        }
        for (var index = 0; index < board.Pieces.Length; index++)
        {
            var piece = board.Pieces[index];
            if (piece.Symbol == '\0') continue;
            var center = new Vector2(left + index % 9 * cell + cell / 2f, top + index / 9 * cell + cell / 2f);
            var angle = piece.IsBlack ? 0f : MathHelper.Pi;
            var scale = cell * 0.80f / pieceFace.Height;
            var origin = new Vector2(pieceFace.Width / 2f, pieceFace.Height / 2f);
            batch.Draw(pieceFace, center + new Vector2(1, 2), null, new Color(106, 72, 37), angle, origin, scale, SpriteEffects.None, 0);
            batch.Draw(pieceFace, center, null, Paper, angle, origin, scale, SpriteEffects.None, 0);
            Write(piece.Glyph, center + new Vector2(0, piece.IsBlack ? cell * 0.05f : -cell * 0.05f),
                Math.Max(12, cell / 2), piece.Promoted ? new Color(156, 42, 34) : Ink, angle);
        }
        DrawNavigation(width, top + edge + 42);
        batch.End();
        base.Draw(time);
    }

    private void DrawHand(BoardFrame board, bool black, Rectangle bounds, int cell)
    {
        Fill(new(bounds.X - 4, bounds.Y - 4, bounds.Width + 8, bounds.Height + 8), Ink);
        Fill(bounds, new(199, 157, 98));
        var fontSize = Math.Max(10, cell / 4);
        Write(black ? "先手 持ち駒" : "後手 持ち駒",
            new(bounds.Center.X, bounds.Y + cell / 3f), fontSize, Ink);
        const string order = "RBGSNLP";
        for (var index = 0; index < order.Length; index++)
        {
            var symbol = black ? order[index] : char.ToLowerInvariant(order[index]);
            var count = board.Hands.GetValueOrDefault(symbol);
            if (count == 0) continue;
            var center = new Vector2(bounds.X + cell * (index % 2 + 0.38f),
                bounds.Y + cell * (index / 2 * 0.78f + 1.05f));
            var angle = black ? 0f : MathHelper.Pi;
            batch.Draw(pieceFace, center, null, Paper, angle,
                new(pieceFace.Width / 2f, pieceFace.Height / 2f), cell * 0.60f / pieceFace.Height,
                SpriteEffects.None, 0);
            Write(new BoardPiece(symbol, false).Glyph, center, Math.Max(10, cell / 3), Ink, angle);
            Write(count.ToString(), center + new Vector2(cell * 0.37f, cell * 0.18f), fontSize, Ink);
        }
        if (!board.Hands.Any(pair => char.IsUpper(pair.Key) == black && pair.Value > 0))
            Write("なし", new(bounds.Center.X, bounds.Center.Y), fontSize, Ink);
    }

    private void DrawPlayer(PlayerDisplay player, bool black, bool active, Rectangle bounds)
    {
        var centerY = bounds.Center.Y;
        if (active) Write("★", new(bounds.X + 12, centerY), 22, Accent);
        Write(black ? "▲先手" : "▽後手", new(bounds.X + 68, centerY), 18, Paper);
        var nameWidth = Math.Max(0, (bounds.Width - 130) * 45 / 100);
        Write(FitName(player.Name ?? "", nameWidth),
            new(bounds.X + 120 + nameWidth / 2f, centerY), 18, Paper);
        var clockLeft = bounds.X + 130 + nameWidth;
        Write(player.RemainingRatio is not null
                ? $"残り {FormatClock(player.RemainingSeconds!.Value)}" : "残り --:--",
            new(clockLeft + 65, centerY), 18, Paper);
        var barLeft = clockLeft + 140;
        var bar = new Rectangle(barLeft, centerY - 6, Math.Max(0, bounds.Right - barLeft - 8), 12);
        Fill(bar, new(20, 27, 25));
        if (player.RemainingRatio is double ratio)
            Fill(new(bar.Right - (int)Math.Round(bar.Width * ratio), bar.Y,
                (int)Math.Round(bar.Width * ratio), bar.Height),
                ratio <= 0.1 ? new Color(239, 113, 99) : new Color(135, 224, 238));
    }

    private static string FormatClock(double seconds)
    {
        var whole = Math.Floor(seconds);
        return $"{Math.Floor(whole / 60):0}:{whole % 60:00}";
    }

    private string FitName(string name, int width)
    {
        var key = (name, width);
        if (fittedNames.TryGetValue(key, out var fitted)) return fitted;
        using var font = new Drawing.Font("Meiryo", 18, Drawing.FontStyle.Regular, Drawing.GraphicsUnit.Pixel);
        using var bitmap = new Drawing.Bitmap(1, 1);
        using var graphics = Drawing.Graphics.FromImage(bitmap);
        bool Fits(string value) => graphics.MeasureString(value, font).Width <= width;
        if (Fits(name)) fitted = name;
        else
        {
            var starts = System.Globalization.StringInfo.ParseCombiningCharacters(name);
            var low = 0;
            var high = starts.Length;
            while (low < high)
            {
                var middle = (low + high + 1) / 2;
                var end = middle == starts.Length ? name.Length : starts[middle];
                if (Fits(name[..end] + "...")) low = middle;
                else high = middle - 1;
            }
            fitted = Fits("...") ? name[..(low == starts.Length ? name.Length : starts[low])] + "..." : "";
        }
        // Resizing should not retain every intermediate layout indefinitely.
        if (fittedNames.Count > 256) fittedNames.Clear();
        fittedNames[key] = fitted;
        return fitted;
    }

    private void DrawNavigation(int width, int top)
    {
        const int buttonWidth = 66;
        const int gap = 8;
        var left = (width - 4 * buttonWidth - 3 * gap) / 2;
        if (left < 0 || record.Frames.Count == 1)
        {
            navigation = [];
            return;
        }
        navigation = [
            new(left, top, buttonWidth, 30),
            new(left + buttonWidth + gap, top, buttonWidth, 30),
            new(left + 2 * (buttonWidth + gap), top, buttonWidth, 30),
            new(left + 3 * (buttonWidth + gap), top, buttonWidth, 30),
        ];
        var cursor = Mouse.GetState().Position;
        var captions = new[] { "最初", "前へ", "次へ", "最後" };
        for (var index = 0; index < navigation.Length; index++)
        {
            var bounds = navigation[index];
            Fill(bounds, bounds.Contains(cursor) ? new Color(79, 98, 83) : new Color(49, 65, 57));
            Write(captions[index], new(bounds.Center.X, bounds.Center.Y), 14, Paper);
        }
    }

    private void Fill(Rectangle area, Color color) => batch.Draw(pixel, area, color);

    private void Write(string text, Vector2 center, int size, Color color, float angle = 0)
    {
        var key = (text, size);
        if (!labels.TryGetValue(key, out var texture))
        {
            using var font = new Drawing.Font("Meiryo", size, Drawing.FontStyle.Regular, Drawing.GraphicsUnit.Pixel);
            using var scratch = new Drawing.Bitmap(1, 1);
            using var measure = Drawing.Graphics.FromImage(scratch);
            var dimensions = measure.MeasureString(text, font);
            using var bitmap = new Drawing.Bitmap((int)Math.Ceiling(dimensions.Width), (int)Math.Ceiling(dimensions.Height));
            using var draw = Drawing.Graphics.FromImage(bitmap);
            draw.TextRenderingHint = Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            draw.DrawString(text, font, Drawing.Brushes.White, 0, 0);
            labels[key] = texture = Upload(bitmap);
        }
        batch.Draw(texture, center, null, color, angle, new(texture.Width / 2f, texture.Height / 2f), 1, SpriteEffects.None, 0);
    }

    private Texture2D Upload(Drawing.Bitmap bitmap)
    {
        var rgba = new Color[bitmap.Width * bitmap.Height];
        for (var y = 0; y < bitmap.Height; y++)
        for (var x = 0; x < bitmap.Width; x++)
        {
            var input = bitmap.GetPixel(x, y);
            rgba[y * bitmap.Width + x] = Color.FromNonPremultiplied(input.R, input.G, input.B, input.A);
        }
        var texture = new Texture2D(GraphicsDevice, bitmap.Width, bitmap.Height);
        texture.SetData(rgba);
        return texture;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Window.KeyDown -= OnKeyDown;
            foreach (var texture in labels.Values) texture.Dispose();
            batch?.Dispose();
            pixel?.Dispose();
            pieceFace?.Dispose();
        }
        base.Dispose(disposing);
    }
}
