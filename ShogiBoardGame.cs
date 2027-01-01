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

internal sealed partial class ShogiBoardGame : Game
{
    private static readonly string[] ThemeNames = ["木のぬくもり", "夜景ガラス", "空と雲", "石造りの城", "大海原", "お花畑", "ジャングル", "雨", "流氷"];
    private int theme = Random.Shared.Next(ThemeNames.Length);
    private Rectangle themeButton;
    private Color Background => theme switch { 1 => new(9, 15, 38), 2 => new(92, 155, 198), 3 => new(43, 47, 60), 4 => new(22, 114, 160), 5 => new(114, 164, 107), 6 => new(19, 58, 39), 7 => new(47, 64, 85), 8 => new(84, 146, 173), _ => new(25, 32, 30) };
    private Color BoardColor => theme switch { 1 => new(30, 66, 89), 2 => new(207, 231, 237), 3 => new(185, 185, 179), 4 => new(175, 223, 226), 5 => new(242, 222, 211), 6 => new(177, 195, 138), 7 => new(179, 198, 209), 8 => new(224, 242, 247), _ => new(224, 182, 118) };
    private Color GridColor => theme == 1 ? new(136, 220, 244) : Ink;
    private Color CoordinateColor => theme is 2 or 4 or 5 or 8 ? new(28, 57, 72) : Paper;
    private Color PanelColor => theme switch { 1 => new(19, 36, 61), 2 => new(37, 78, 109), 3 => new(53, 52, 65), 4 => new(16, 66, 93), 5 => new(55, 83, 54), 6 => new(27, 61, 40), 7 => new(36, 51, 72), 8 => new(39, 75, 97), _ => new(49, 65, 57) };
    private Color StandColor => theme switch { 1 => new(84, 150, 175), 2 => new(185, 217, 231), 3 => new(164, 166, 162), 4 => new(142, 202, 213), 5 => new(228, 201, 188), 6 => new(149, 173, 115), 7 => new(152, 177, 192), 8 => new(196, 226, 238), _ => new(199, 157, 98) };
    private static readonly Color Ink = new(44, 34, 25);
    private static readonly Color Paper = new(251, 233, 200);
    private static readonly Color Accent = new(246, 192, 112);
    private BoardRecord record;
    private readonly System.Collections.Concurrent.ConcurrentQueue<BoardRecord> pendingRecords = new();
    public void ShowRecord(BoardRecord value) => pendingRecords.Enqueue(value);
    private readonly Action? ready;
    private readonly Dictionary<(string Text, int Size), Texture2D> labels = new();
    private readonly Dictionary<(string Text, int Width), string> fittedNames = new();
    private SpriteBatch batch = null!;
    private Texture2D pixel = null!;
    private Texture2D pieceFace = null!;
    private Texture2D cloud = null!;
    private int frame;
    private ButtonState previousClick;
    private Rectangle[] navigation = [];

    public ShogiBoardGame(BoardRecord record, Action? ready = null,OasisShogi.LocalMatch.HumanMoveSession? humanMoves=null)
    {
        this.record = record;
        this.ready = ready;
        this.humanMoves=humanMoves;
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
        using var cloudBitmap = new Drawing.Bitmap(192, 80);
        using (var graphics = Drawing.Graphics.FromImage(cloudBitmap))
        {
            graphics.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;
            graphics.FillEllipse(Drawing.Brushes.White, 0, 30, 100, 48);
            graphics.FillEllipse(Drawing.Brushes.White, 45, 0, 90, 78);
            graphics.FillEllipse(Drawing.Brushes.White, 95, 20, 95, 58);
        }
        cloud = Upload(cloudBitmap);
        ready?.Invoke();
    }

    protected override void Update(GameTime time)
    {
        while (pendingRecords.TryDequeue(out var updated))
        {
            var follow = frame == record.Frames.Count - 1;
            record = updated;
            if (follow) frame = record.Frames.Count - 1;
        }
        SynchronizeHumanTurn();
        var mouse = Mouse.GetState();
        if (IsActive && mouse.LeftButton == ButtonState.Pressed && previousClick == ButtonState.Released)
        {
            if(!HandleHumanClick(mouse.Position))
            {
                if (themeButton.Contains(mouse.Position)) theme = (theme + 1) % ThemeNames.Length;
                var action = Array.FindIndex(navigation, bounds => bounds.Contains(mouse.Position));
                if (action >= 0) Seek(action switch { 0 => -frame, 1 => -1, 2 => 1, _ => record.Frames.Count - 1 - frame });
            }
        }
        previousClick = mouse.LeftButton;
        base.Update(time);
    }

    private void OnKeyDown(object? sender, InputKeyEventArgs input)
    {
        if (input.Key == Keys.Escape)
        {
            if(humanMoves?.Pending is not null){humanPicker?.Clear();confirmHumanResign=false;return;}
            Exit();
        }
        if (input.Key == Keys.T) theme = (theme + 1) % ThemeNames.Length;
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
            themeButton = Rectangle.Empty;
            return;
        }
        var edge = cell * 9;
        var left = (width - edge) / 2;
        var top = 243 + Math.Max(0, (height - 330 - edge) / 2);
        var board = record.Frames[frame];
        humanBoardBounds=new(left,top,edge,edge);humanCell=cell;humanHands.Clear();

        batch.Begin(samplerState: SamplerState.LinearClamp);
        DrawScenery(width, height);
        themeButton = new(20, 10, width - 40, 40);
        Fill(themeButton, PanelColor);
        Write($"OasisShogi  ·  {ThemeNames[theme]}  [Tで切替]",
            new(themeButton.Center.X, themeButton.Center.Y), Math.Clamp((width - 60) / 28, 10, 22), Paper);
        var panelWidth = width - 40;
        Fill(new(20, 65, panelWidth, 136), new(79, 98, 83));
        Fill(new(22, 67, panelWidth - 4, 132), PanelColor);
        var ended = record.Result is not null && frame == record.Frames.Count - 1;
        DrawPlayer(record.WhitePlayer, false, !ended && !board.BlackToPlay, new(30, 75, panelWidth - 20, 40));
        DrawPlayer(record.BlackPlayer, true, !ended && board.BlackToPlay, new(30, 115, panelWidth - 20, 40));
        var moveCaption = frame == 0 ? "初期局面（0手目）" : $"{frame}手目";
        if (record.Result is { } result)
        {
            var resultColor = result.Code is "error" or "black-illegal-loss" or "white-illegal-loss"
                ? new Color(255, 163, 145) : Accent;
            Write($"{moveCaption}　｜　対局結果：{result.Caption}",
                new(width / 2, 178), Math.Clamp((panelWidth - 24) / 30, 10, 20), resultColor);
        }
        else Write(moveCaption, new(width / 2, 178), 20, Paper);
        var standWidth = cell * 2;
        var standHeight = cell * 4;
        DrawHand(board, false, new(left - standWidth - cell / 2, top, standWidth, standHeight), cell);
        DrawHand(board, true, new(left + edge + cell / 2, top + edge - standHeight, standWidth, standHeight), cell);
        DrawBoardSurface(new(left, top, edge, edge));
        if (board.LastMove is int last)
            Fill(new(left + last % 9 * cell, top + last / 9 * cell, cell, cell), Accent);
        DrawHumanTargets();
        for (var index = 0; index <= 9; index++)
        {
            Fill(new(left + index * cell, top, 1, edge), GridColor);
            Fill(new(left, top + index * cell, edge, 1), GridColor);
            if (index == 9) continue;
            Write((9 - index).ToString(), new(left + index * cell + cell / 2, top - 21), 13, CoordinateColor);
            Write("一二三四五六七八九"[index].ToString(), new(left + edge + 21, top + index * cell + cell / 2), 13, CoordinateColor);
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
        DrawHumanControls(width);
        batch.End();
        base.Draw(time);
        DrawHumanSmoke();
    }

    private void DrawHand(BoardFrame board, bool black, Rectangle bounds, int cell)
    {
        Fill(new(bounds.X - 4, bounds.Y - 4, bounds.Width + 8, bounds.Height + 8), GridColor);
        Fill(bounds, StandColor);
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
            if(CanHumanMove && humanPicker!.Request.Sente==black)
            {
                var hit=new Rectangle((int)(center.X-cell*.36f),(int)(center.Y-cell*.36f),(int)(cell*.72f),(int)(cell*.72f));
                humanHands[order[index]]=hit;
                if(humanPicker.Drop==order[index])Fill(hit,Accent);
            }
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

    private void DrawScenery(int width, int height)
    {
        if (theme == 0) return;
        if (theme >= 3)
        {
            DrawExtraScenery(width, height);
            return;
        }
        var horizon = theme == 1 ? new Color(52, 39, 81) : new Color(189, 222, 238);
        for (var y = 0; y < height; y += 4)
            Fill(new(0, y, width, 4), Color.Lerp(Background, horizon, y / (float)height));
        if (theme == 2)
        {
            for (var i = 0; i < 7; i++)
            {
                var x = (i * 277 + 31) % Math.Max(1, width) - 70;
                var y = height / 4 + (i * 139) % Math.Max(1, height * 2 / 3);
                batch.Draw(cloud, new Rectangle(x, y, 180 + i % 3 * 50, 75 + i % 3 * 20), Color.White * 0.55f);
            }
            return;
        }
        for (var i = 0; i < 65; i++)
            Fill(new((i * 193 + 47) % width, (i * 97 + 13) % Math.Max(1, height * 2 / 3), 2, 2),
                new Color(159, 190, 226) * 0.6f);
        for (var i = 0; i * 48 < width; i++)
        {
            var buildingHeight = 90 + (i * 71) % 190;
            var x = i * 48;
            var roof = height - buildingHeight;
            Fill(new(x, roof, 43, buildingHeight), new(12, 22, 43));
            for (var row = 0; row < buildingHeight / 15; row++)
            for (var column = 0; column < 4; column++)
                if ((i + row * 3 + column * 7) % 5 < 2)
                    Fill(new(x + 6 + column * 9, roof + 10 + row * 15, 3, 5),
                        (i + column) % 2 == 0 ? new Color(235, 188, 111) : new Color(95, 192, 225));
        }
    }

    private void DrawExtraScenery(int width, int height)
    {
        if (theme >= 6)
        {
            DrawNatureScenery(width, height);
        }
        else if (theme == 3)
        {
            Fill(new(0, height / 3, width, height), new(75, 78, 87));
            for (var y = height / 3; y < height; y += 35)
            for (var x = -45; x < width; x += 90)
                Fill(new(x + (y / 35 % 2) * 45, y, 86, 31), new Color(96, 98, 105));
            foreach (var x in new[] { 20, width - 130 })
            {
                Fill(new(x, height / 4, 110, height), new(120, 121, 126));
                for (var i = 0; i < 4; i++) Fill(new(x + i * 30, height / 4 - 30, 20, 35), new(140, 140, 143));
                Fill(new(x + 42, height / 4 + 55, 25, 65), new(32, 37, 48));
            }
        }
        else if (theme == 4)
        {
            Fill(new(0, 0, width, height / 2), new(96, 174, 206));
            for (var y = height / 2; y < height; y += 5)
                Fill(new(0, y, width, 5), Color.Lerp(new(47, 158, 183), new(13, 59, 111), (y - height / 2f) / (height / 2f)));
            for (var i = 0; i < 130; i++)
                Fill(new((i * 137) % width, height / 2 + (i * 73) % Math.Max(1, height / 2), 18 + i % 6 * 12, 2), new Color(183, 235, 238) * 0.4f);
        }
        else
        {
            Fill(new(0, 0, width, height / 2), new(155, 199, 212));
            for (var i = 0; i < 180; i++)
            {
                var x = (i * 137 + 31) % width;
                var y = height / 2 + (i * 79) % Math.Max(1, height / 2);
                Fill(new(x, y, 2, 15), new(50, 112, 61));
                var petal = (i % 3) switch { 0 => new Color(255, 190, 213), 1 => new Color(246, 224, 122), _ => new Color(224, 212, 255) };
                Fill(new(x - 5, y - 2, 12, 5), petal);
                Fill(new(x - 2, y - 5, 5, 12), petal);
                Fill(new(x - 1, y - 1, 3, 3), new(245, 172, 54));
            }
        }
    }

    private void DrawNatureScenery(int width, int height)
    {
        if (theme == 6)
        {
            for (var i = 0; i < 18; i++)
            {
                var x = (i * 181) % width;
                Fill(new(x, 0, 14 + i % 4 * 7, height), new Color(36, 69, 48));
                for (var j = 0; j < 5; j++)
                {
                    var center = new Vector2(x + (j % 2 == 0 ? -26 : 36), 35 + (i * 97 + j * 137) % height);
                    batch.Draw(cloud, center, null, new Color(44 + j * 5, 106 + j * 9, 59),
                        (j % 2 == 0 ? -0.5f : 0.5f), new(96, 40), new Vector2(0.7f, 0.6f), SpriteEffects.None, 0);
                }
                Fill(new((x + 65) % width, 0, 2, height / 2 + i * 13), new(78, 119, 56));
            }
        }
        else if (theme == 7)
        {
            for (var y = 0; y < height; y += 6)
                Fill(new(0, y, width, 6), Color.Lerp(Background, new Color(23, 38, 57), y / (float)height));
            for (var i = 0; i < 160; i++)
            {
                var x = (i * 137 + 31) % width;
                var y = (i * 83 + 19) % height;
                batch.Draw(pixel, new Vector2(x, y), null, new Color(167, 202, 223) * 0.45f,
                    0.2f, Vector2.Zero, new Vector2(1, 14 + i % 4 * 5), SpriteEffects.None, 0);
                if (i % 6 == 0)
                {
                    Fill(new(x - 8, height - 20 - i % 55, 20, 1), new Color(138, 177, 204) * 0.4f);
                    Fill(new(x - 4, height - 17 - i % 55, 12, 1), new Color(138, 177, 204) * 0.3f);
                }
            }
        }
        else
        {
            Fill(new(0, 0, width, height / 2), new(166, 205, 223));
            for (var y = height / 2; y < height; y += 6)
                Fill(new(0, y, width, 6), Color.Lerp(new Color(78, 151, 183), new Color(27, 69, 105), (y - height / 2f) / (height / 2f)));
            for (var i = 0; i < 28; i++)
            {
                var x = (i * 173 + 31) % width - 40;
                var y = height / 2 + (i * 97) % Math.Max(1, height / 2);
                var size = 35 + i % 4 * 14;
                Fill(new(x + 5, y + 6, size, 18), new(111, 179, 205));
                Fill(new(x, y, size, 12), new(225, 244, 249));
                Fill(new(x + 8, y - 5, Math.Max(1, size - 18), 5), new(244, 251, 253));
            }
        }
    }

    private void DrawBoardSurface(Rectangle board)
    {
        if (theme == 1)
        {
            // Layered light around the raised glass edge, with the city visible through the surface.
            for (var spread = 24; spread >= 4; spread -= 4)
                Fill(new(board.X - spread, board.Y - spread, board.Width + spread * 2, board.Height + spread * 2),
                    new Color(55, 184, 226) * 0.045f);
            Fill(new(board.X + 8, board.Bottom + 8, board.Width, 12), new Color(3, 9, 24) * 0.7f);
            Fill(new(board.X - 7, board.Y - 7, board.Width + 14, board.Height + 14), GridColor * 0.8f);
            Fill(board, BoardColor * 0.94f);
            Fill(new(board.X + 8, board.Y + 8, board.Width - 16, 3), Color.White * 0.7f);
            for (var y = 0; y < board.Height; y += 3)
            {
                var x = board.X + board.Width / 5 + y / 3;
                Fill(new(x, board.Y + y, Math.Max(1, board.Width / 10), 3), Color.White * 0.04f);
            }
        }
        else
        {
            Fill(new(board.X + 6, board.Y + 10, board.Width + 8, board.Height + 8), Color.Black * 0.25f);
            Fill(new(board.X - 8, board.Y - 8, board.Width + 16, board.Height + 16), theme == 0 ? Ink : new Color(122, 180, 204));
            Fill(board, BoardColor);
            if (theme == 0)
                for (var x = 8; x < board.Width; x += 13)
                    Fill(new(board.X + x, board.Y, 1, board.Height), new Color(135, 90, 40) * 0.09f);
        }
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
            Fill(bounds, bounds.Contains(cursor) ? new Color(79, 98, 83) : PanelColor);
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
            cloud?.Dispose();
        }
        base.Dispose(disposing);
    }
}
