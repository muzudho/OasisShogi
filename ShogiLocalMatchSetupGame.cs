using GameOasis.Shared.EngineSelector;
using GameOasis.Shared.Gui.EngineSelector;
using GameOasis.Shared.Gui.TournamentRules;
using GameOasis.Shared.TournamentRules;
using GameOasis.Shared.UniversalForms;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using OasisShogi.LocalMatch;
using OasisShogi.LocalMatch.TournamentRules;
using StationeryUI.MonoGame;
using StationeryUI.MonoGame.Controls.Button;
using StationeryUI.Windows;
using Color=Microsoft.Xna.Framework.Color;
using Point=Microsoft.Xna.Framework.Point;
using Rectangle=Microsoft.Xna.Framework.Rectangle;
using Keys=Microsoft.Xna.Framework.Input.Keys;
using Button=StationeryUI.MonoGame.Controls.Button.Button;
using ButtonState=Microsoft.Xna.Framework.Input.ButtonState;

/// <summary>Standalone host for the same shared selectors used by Game Oasis.</summary>
internal sealed class ShogiLocalMatchSetupGame:Game
{
    private LocalMatchSettings settings;
    public LocalMatchSettings? Accepted {get;private set;}
    private readonly string rulesPath;
    private readonly List<LocalEngine> engines;
    private ScreenCanvas canvas=null!;
    private StationeryDrawingTools draw=null!;
    private SpriteFont font=null!;
    private Texture2D fontTexture=null!;
    private TournamentRuleController? tournament;
    private EngineSelectorController? selector;
    private KeyboardState previous;
    private ButtonState previousMouse;
    private string message="";
    private readonly Button rules=new(new(360,260,1200,80),"TOURNAMENT RULES",.65f);
    private readonly Button black=new(new(360,420,1200,80),"SELECT SENTE ENGINE",.65f);
    private readonly Button white=new(new(360,580,1200,80),"SELECT GOTE ENGINE",.65f);
    private readonly Button start=new(new(1300,850,260,70),"START",.6f);
    private readonly Button close=new(new(360,850,220,70),"CLOSE",.6f);
    private readonly Button browse=new(new(1020,850,260,70),"ADD ENGINE...",.5f);
    private readonly DesktopClipboard clipboard=new();
    private readonly string? smokeDirectory;
    private int smokeFrames;
    public ShogiLocalMatchSetupGame(LocalMatchSettings settings,string? rulesPath=null,string? smokeDirectory=null,IReadOnlyList<LocalEngine>? registeredEngines=null)
    {
        settings.Validate();this.settings=settings;this.rulesPath=rulesPath??ShogiTournamentRuleCatalog.DefaultPath;this.smokeDirectory=smokeDirectory;
        engines=(registeredEngines??[]).Concat(new[]{new LocalEngine(),settings.Black,settings.White}).Distinct().ToList();
        _=new GraphicsDeviceManager(this){PreferredBackBufferWidth=1280,PreferredBackBufferHeight=720};
        Window.Title="OasisShogi - 将棋ローカルマッチ";Window.AllowUserResizing=true;IsMouseVisible=true;
        Window.TextInput+=OnText;
    }
    protected override void LoadContent()
    {
        font=CreateFont();canvas=new ScreenCanvas(GraphicsDevice,font);draw=new StationeryDrawingTools(canvas,new WindowsTextRasterizer());
    }
    private void OnText(object? sender,TextInputEventArgs e)=>tournament?.InputCharacter(e.Character);
    protected override void Update(GameTime time)
    {
        var keys=Keyboard.GetState();var mouse=Mouse.GetState();
        if(tournament is {} ruleUi)ruleUi.UpdateKeyboard(keys,time,clipboard,IsActive);
        else if(IsActive && keys.IsKeyDown(Keys.Escape)&&previous.IsKeyUp(Keys.Escape))
        {if(selector is not null)selector=null;else Exit();}
        if(IsActive && mouse.LeftButton==ButtonState.Pressed && previousMouse==ButtonState.Released)
        {
            var point=draw.ToVirtualPoint(mouse.Position);
            try
            {
                if(tournament is {} ruleController)ruleController.Click(point,draw);
                else if(selector is {} engineController)engineController.Click(point);
                else if(rules.IsHit(point))OpenRules();
                else if(black.IsHit(point))OpenEngine(true);
                else if(white.IsHit(point))OpenEngine(false);
                else if(browse.IsHit(point))BrowseEngine();
                else if(close.IsHit(point))Exit();
                else if(start.IsHit(point)){settings.Validate();Accepted=settings;Exit();}
            }
            catch(Exception e)when(e is not OutOfMemoryException){message=e.Message;}
        }
        previous=keys;previousMouse=mouse.LeftButton;base.Update(time);
    }
    private void OpenRules()
    {
        var catalog=new ShogiTournamentRuleCatalog(rulesPath);
        var controller=new TournamentRuleController(new TournamentRuleSession(catalog,settings.Rule.Id));
        controller.Accepted+=entry=>{settings=settings with{Rule=ShogiTournamentRule.FromEntry(entry)};tournament=null;};
        controller.Closed+=()=>
        {
            var rows=catalog.Load();var current=rows.FirstOrDefault(r=>r.Id==settings.Rule.Id)??rows[0];
            settings=settings with{Rule=ShogiTournamentRule.FromEntry(current)};tournament=null;
        };
        controller.StorageRequested+=path=>
        {
            if(File.Exists(path))System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path){UseShellExecute=true});
            else message="初期ルールはまだファイルに保存されていません。編集して保存すると作成されます。";
        };
        tournament=controller;
    }
    private void OpenEngine(bool sente)
    {
        var properties=new FormDefinition(1,"local-engine",[new("Executable","EXECUTABLE","string"),new("Arguments","ARGUMENTS","string"),new("Directory","DIRECTORY","string")]);
        var session=new EngineSelectorSession{Title=sente?"SENTE ENGINE (USI)":"GOTE ENGINE (USI)",CanManage=false};
        var entries=engines.Select((engine,i)=>new EngineSelectorEntry(i.ToString(),engine.Name,engine.CanUseUsi?"USI: checked when starting":"USI unavailable (other protocol confirmed)",engine.CanUseUsi,properties,new Dictionary<string,string>{{"Executable",engine.Executable},{"Arguments",engine.Arguments},{"Directory",engine.WorkingDirectory??""}})).ToArray();
        var current=engines.FindIndex(e=>e==(sente?settings.Black:settings.White));session.Synchronize(entries,Math.Max(0,current),Math.Max(0,current)/EngineSelectorSession.PageSize);
        var controller=new EngineSelectorController(session);
        controller.Accepted+=entry=>{var engine=engines[int.Parse(entry.Id)];settings=sente?settings with{Black=engine}:settings with{White=engine};selector=null;};
        controller.Closed+=()=>selector=null;selector=controller;
    }
    private void BrowseEngine()
    {
        var path=Sta(()=>
        {
            using var dialog=new System.Windows.Forms.OpenFileDialog{Title="USI engine",Filter="USI engines (*.exe;*.dll)|*.exe;*.dll",CheckFileExists=true};
            return dialog.ShowDialog()==System.Windows.Forms.DialogResult.OK?dialog.FileName:null;
        });
        if(path is null)return;
        engines.Add(new(Path.GetFileNameWithoutExtension(path),path,WorkingDirectory:Path.GetDirectoryName(path)));
        message="追加したエンジンを、先手または後手の選択画面で選んでください。";
    }
    protected override void Draw(GameTime time)
    {
        GraphicsDevice.Clear(new Color(11,13,18));var mouse=Mouse.GetState().Position;
        if(tournament is {} ruleController)ruleController.Draw(draw,mouse);
        else
        {
            draw.Begin();
            if(selector is {} engineController)EngineSelectorScreen.Draw(draw,engineController.Session,draw.ToVirtualPoint(mouse));
            else
            {
                Text("将棋ローカルマッチ",new(360,110,1200,90),.85f);
                var virtualMouse=draw.ToVirtualPoint(mouse);
                foreach(var button in new[]{rules,black,white,start,close,browse})button.Draw(virtualMouse,draw);
                Text(settings.Rule.DisplayName,new(380,345,1160,50));
                Text("▲先手  "+settings.Black.Name,new(380,505,1160,50));
                Text("▽後手  "+settings.White.Name,new(380,665,1160,50));
                Text($"平手 / 基本 {settings.Rule.MainTimeSeconds}秒 / 秒読み {settings.Rule.ByoyomiSeconds}秒 / 加算 {settings.Rule.IncrementSeconds}秒 / 上限 {settings.Rule.MoveLimit}手",new(360,735,1200,50),.4f);
                Text(message,new(360,950,1200,65),.38f);
            }
            draw.End();
        }
        base.Draw(time);
        if(smokeDirectory is not null)
        {
            smokeFrames++;
            if(smokeFrames is 15 or 30 or 45)
            {
                Directory.CreateDirectory(smokeDirectory);
                var width=GraphicsDevice.Viewport.Width;var height=GraphicsDevice.Viewport.Height;
                var pixels=new Color[width*height];GraphicsDevice.GetBackBufferData(pixels);
                using var texture=new Texture2D(GraphicsDevice,width,height);texture.SetData(pixels);
                using(var file=File.Create(Path.Combine(smokeDirectory,smokeFrames+".png")))texture.SaveAsPng(file,width,height);
                if(smokeFrames==15)OpenRules();
                else if(smokeFrames==30){tournament=null;OpenEngine(true);}
                else Exit();
            }
        }
    }
    private void Text(string text,Rectangle bounds,float scale=.55f)=>draw.DrawDynamicText(text,bounds,Color.White,scale);
    private SpriteFont CreateFont()
    {
        // ASCII atlas for StationeryUI's basic labels; dynamic text uses the Windows rasterizer.
        using var bitmap=new System.Drawing.Bitmap(1024,384);
        using var graphics=System.Drawing.Graphics.FromImage(bitmap);
        using var typeface=new System.Drawing.Font("Meiryo",38,System.Drawing.GraphicsUnit.Pixel);
        graphics.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        var bounds=new List<Rectangle>();var crop=new List<Rectangle>();var chars=new List<char>();var kern=new List<Vector3>();
        for(var code=32;code<=126;code++)
        {
            var i=code-32;var x=i%16*64;var y=i/16*64;var text=((char)code).ToString();
            var width=Math.Min(63,(int)Math.Ceiling(graphics.MeasureString(text,typeface).Width));
            graphics.DrawString(text,typeface,System.Drawing.Brushes.White,x,y);
            bounds.Add(new(x,y,width,64));crop.Add(new(0,0,width,64));chars.Add((char)code);kern.Add(new(0,width,0));
        }
        fontTexture=new Texture2D(GraphicsDevice,1024,384);var pixels=new Color[1024*384];
        for(var y=0;y<384;y++)for(var x=0;x<1024;x++){var p=bitmap.GetPixel(x,y);pixels[y*1024+x]=Color.FromNonPremultiplied(p.R,p.G,p.B,p.A);}
        fontTexture.SetData(pixels);return new(fontTexture,bounds,crop,chars,64,0,kern,'?');
    }
    protected override void Dispose(bool disposing){if(disposing){Window.TextInput-=OnText;draw?.Dispose();canvas?.Dispose();fontTexture?.Dispose();}base.Dispose(disposing);}
    private sealed class DesktopClipboard:StationeryUI.Platform.IClipboardService
    {
        public bool TrySetText(string text){try{return Sta(()=>{System.Windows.Forms.Clipboard.SetText(text);return true;});}catch{return false;}}
        public bool TryGetText(out string text){try{text=Sta(()=>System.Windows.Forms.Clipboard.GetText());return true;}catch{text="";return false;}}
    }
    private static T Sta<T>(Func<T> action)
    {
        var result=new TaskCompletionSource<T>();var thread=new Thread(()=>{try{result.SetResult(action());}catch(Exception e){result.SetException(e);}});
        thread.SetApartmentState(ApartmentState.STA);thread.Start();return result.Task.GetAwaiter().GetResult();
    }
}
