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
        _ = new GraphicsDeviceManager(this) { PreferredBackBufferWidth = 760, PreferredBackBufferHeight = 810 };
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
        var cell = Math.Min((width - 80) / 9, (height - 186) / 9);
        if (cell < 12)
        {
            navigation = [];
            return;
        }
        var edge = cell * 9;
        var left = (width - edge) / 2;
        var top = 99 + Math.Max(0, (height - 186 - edge) / 2);
        var board = record.Frames[frame];

        batch.Begin(samplerState: SamplerState.LinearClamp);
        Write("OasisShogi", new(width / 2, 36), 29, Paper);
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
        Write($"{frame} / {record.Frames.Count - 1} 手  ·  {(board.BlackToPlay ? "先手番" : "後手番")}",
            new(width / 2, top + edge + 24), 16, Paper);
        DrawNavigation(width, top + edge + 42);
        batch.End();
        base.Draw(time);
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
