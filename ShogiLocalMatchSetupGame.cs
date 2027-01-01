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
using StationeryUI.MonoGame.Controls;
using Color=Microsoft.Xna.Framework.Color;
using Point=Microsoft.Xna.Framework.Point;
using Rectangle=Microsoft.Xna.Framework.Rectangle;
using Keys=Microsoft.Xna.Framework.Input.Keys;
using Button=StationeryUI.MonoGame.Controls.Button.Button;
using ButtonState=Microsoft.Xna.Framework.Input.ButtonState;

/// <summary>Standalone host for the same shared selectors used by Game Oasis.</summary>
internal sealed class ShogiLocalMatchSetupGame:Game
{
    private readonly LocalMatchSetupState setup;
    private LocalMatchSettings settings=>setup.Settings;
    public LocalMatchSettings? Accepted {get;private set;}
    private readonly string rulesPath;
    private List<LocalEngine> engines=>setup.Candidates;
    private ScreenCanvas canvas=null!;
    private StationeryDrawingTools draw=null!;
    private SpriteFont font=null!;
    private Texture2D fontTexture=null!;
    private TournamentRuleController? tournament;
    private EngineSelectorController? selector;
    private KeyboardState previous;
    private ButtonState previousMouse;
    private string message="";
    private readonly Button rules=new(new(1530,218,250,46),"TOURNAMENT SELECT",.35f);
    private readonly Button start=new(new(1510,866,280,66),"START",.58f);
    private readonly Button close=new(new(1010,866,180,66),"CLOSE",.48f);
    private readonly Button browse=new(new(1208,866,280,66),"ADD ENGINE...",.4f);
    private readonly TextBoxController handleText=new(100000);
    private bool? activeHandle;
    private string originalHandle="";
    private string? originalHandleOverride;
    private bool draggingHandle;
    private readonly WindowsTextRasterizer textRasterizer=new();
    private readonly DesktopClipboard clipboard=new();
    private readonly string? smokeDirectory;
    private int smokeFrames;
    public ShogiLocalMatchSetupGame(LocalMatchSettings settings,string? rulesPath=null,string? smokeDirectory=null,IReadOnlyList<LocalEngine>? registeredEngines=null)
    {
        setup=new(settings,registeredEngines);this.rulesPath=rulesPath??ShogiTournamentRuleCatalog.DefaultPath;this.smokeDirectory=smokeDirectory;
        _=new GraphicsDeviceManager(this){PreferredBackBufferWidth=1280,PreferredBackBufferHeight=720};
        Window.Title="OasisShogi - 将棋ローカルマッチ";Window.AllowUserResizing=true;IsMouseVisible=true;
        Window.TextInput+=OnText;
    }
    protected override void LoadContent()
    {
        font=CreateFont();canvas=new ScreenCanvas(GraphicsDevice,font);draw=new StationeryDrawingTools(canvas,textRasterizer);
        if(OperatingSystem.IsWindows())SetWindowText(Window.Handle,"OasisShogi - 将棋ローカルマッチ");
    }
    private void OnText(object? sender,TextInputEventArgs e)
    {
        if(tournament is not null)tournament.InputCharacter(e.Character);
        else if(activeHandle is {} sente){handleText.TryInputCharacter(e.Character);setup.SetHandle(sente,handleText.Text);}
    }
    protected override void Update(GameTime time)
    {
        var keys=Keyboard.GetState();var mouse=Mouse.GetState();
        if(tournament is {} ruleUi)ruleUi.UpdateKeyboard(keys,time,clipboard,IsActive);
        else if(IsActive && activeHandle is {} handleSide)
        {
            var action=handleText.HandleKeyboard(keys,previous,time,clipboard);
            setup.SetHandle(handleSide,handleText.Text);
            if(action is TextBoxKeyboardAction.Commit or TextBoxKeyboardAction.Cancel)EndHandle(action==TextBoxKeyboardAction.Cancel);
            if(keys.IsKeyDown(Keys.Tab)&&previous.IsKeyUp(Keys.Tab))BeginHandle(!handleSide);
        }
        else if(IsActive && keys.IsKeyDown(Keys.Escape)&&previous.IsKeyUp(Keys.Escape))
        {if(selector is not null)selector=null;else Exit();}
        if(IsActive && mouse.LeftButton==ButtonState.Pressed && previousMouse==ButtonState.Released)
        {
            var point=draw.ToVirtualPoint(mouse.Position);
            try
            {
                if(tournament is null && selector is null && (ShogiLocalMatchSetupLayout.Handle(true).Contains(point)||ShogiLocalMatchSetupLayout.Handle(false).Contains(point)))
                {
                    var side=ShogiLocalMatchSetupLayout.Handle(true).Contains(point);BeginHandle(side);
                    handleText.BeginMouseSelection(HandleCaret(point,side),keys.IsKeyDown(Keys.LeftShift)||keys.IsKeyDown(Keys.RightShift));draggingHandle=true;
                }
                else if(tournament is {} ruleController)ruleController.Click(point,draw);
                else if(selector is {} engineController)engineController.Click(point);
                else
                {
                    EndHandle();
                    if(rules.IsHit(point))OpenRules();
                    else if(ShogiLocalMatchSetupLayout.Entry(true).Contains(point))OpenEngine(true,true);
                    else if(ShogiLocalMatchSetupLayout.Entry(false).Contains(point))OpenEngine(false,true);
                    else if(ShogiLocalMatchSetupLayout.Engine(true).Contains(point))OpenEngine(true,false);
                    else if(ShogiLocalMatchSetupLayout.Engine(false).Contains(point))OpenEngine(false,false);
                    else if(browse.IsHit(point))BrowseEngine();
                    else if(close.IsHit(point))Exit();
                    else if(start.IsHit(point)){Accepted=setup.Accept();Exit();}
                }
            }
            catch(Exception e)when(e is not OutOfMemoryException){message=e.Message;}
        }
        if(draggingHandle && activeHandle is {} draggingSide)
        {
            if(mouse.LeftButton==ButtonState.Pressed)handleText.UpdateMouseSelection(HandleCaret(draw.ToVirtualPoint(mouse.Position),draggingSide));
            else{handleText.EndMouseSelection();draggingHandle=false;}
        }
        previous=keys;previousMouse=mouse.LeftButton;base.Update(time);
    }
    private void OpenRules()
    {
        var catalog=new ShogiTournamentRuleCatalog(rulesPath);
        var controller=new TournamentRuleController(new TournamentRuleSession(catalog,settings.Rule.Id));
        controller.Accepted+=entry=>{setup.SetRules(ShogiTournamentRule.FromEntry(entry));tournament=null;};
        controller.Closed+=()=>
        {
            var rows=catalog.Load();var current=rows.FirstOrDefault(r=>r.Id==settings.Rule.Id)??rows[0];
            setup.SetRules(ShogiTournamentRule.FromEntry(current));tournament=null;
        };
        controller.StorageRequested+=path=>
        {
            if(File.Exists(path))System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path){UseShellExecute=true});
            else message="初期ルールはまだファイルに保存されていません。編集して保存すると作成されます。";
        };
        tournament=controller;
    }
    private void OpenEngine(bool sente,bool entriesOnly=false)
    {
        var properties=new FormDefinition(1,"local-engine",[new("Entry","ENTRY","string"),new("Engine","ENGINE","string"),new("Executable","EXECUTABLE","string"),new("Arguments","ARGUMENTS","string"),new("Directory","DIRECTORY","string"),new("Options","OPTIONS","string")]);
        var session=new EngineSelectorSession{Title=(sente?"SENTE":"GOTE")+(entriesOnly?" ENTRY":" ENGINE (USI)"),CanManage=false,InspectUnavailable=true};
        var entries=engines.Select((engine,i)=>(engine,i)).Where(item=>entriesOnly?item.engine.EntryId is not null||item.engine.IsHuman:item.engine.EntryId is null&&!item.engine.IsHuman)
            .Select(item=>new EngineSelectorEntry(item.i.ToString(),entriesOnly?item.engine.EntryName??item.engine.Name:item.engine.EngineName??item.engine.Name,item.engine.IsHuman?"HUMAN - move pieces on the board":item.engine.CanUseUsi?"USI: checked when starting":"USI unavailable (other protocol confirmed)",item.engine.CanSelect,properties,new Dictionary<string,string>{{"Entry",item.engine.EntryName??"-"},{"Engine",item.engine.IsHuman?"人間（盤上で操作）":item.engine.EngineName??item.engine.Name},{"Executable",item.engine.Executable},{"Arguments",item.engine.Arguments},{"Directory",item.engine.WorkingDirectory??""},{"Options",string.Join(", ",(item.engine.Options??new Dictionary<string,string>()).Select(o=>o.Key+"="+o.Value))}})).ToArray();
        if(entries.Length==0){message="登録エントリーがありません。ゲームオアシスでエントリーを登録するか、ENGINE 欄から直接選択してください。";return;}
        var current=Array.FindIndex(entries,e=>engines[int.Parse(e.Id)]==setup.Player(sente));
        session.InUseIndex=current;
        session.Synchronize(entries,current<0?0:current,Math.Max(0,current)/EngineSelectorSession.PageSize);
        var controller=new EngineSelectorController(session);
        controller.Accepted+=entry=>{setup.Select(sente,int.Parse(entry.Id));message="";selector=null;};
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
            if(selector is {} engineController)DrawSelector(engineController.Session,draw.ToVirtualPoint(mouse));
            else
            {
                Text("将棋ローカルマッチ",new(130,65,1420,90),.85f);
                var virtualMouse=draw.ToVirtualPoint(mouse);
                DrawBoardPreview();
                Panel(ShogiLocalMatchSetupLayout.RulesPanel,"TOURNAMENT RULES");
                Text(settings.Rule.DisplayName,new(1018,279,760,42),.52f);
                Text($"平手 / 持ち時間 {FormatTime(settings.Rule.MainTimeSeconds)} / 上限 {settings.Rule.MoveLimit}手",new(1018,331,760,28),.36f);
                Text(settings.Rule.IncrementSeconds>0?$"１手ごとに {settings.Rule.IncrementSeconds} 秒加算":$"秒読み {settings.Rule.ByoyomiSeconds} 秒",new(1018,362,760,25),.34f);
                Panel(ShogiLocalMatchSetupLayout.PlayersPanel,"PLAYERS");
                DrawPlayer(false,virtualMouse);DrawPlayer(true,virtualMouse);
                Text("エントリーを選び、対局で使うハンドルを入力してください。",new(1010,831,780,25),.33f);
                foreach(var button in new[]{rules,start,close,browse})button.Draw(virtualMouse,draw);
                Text(message,new(1010,950,780,80),.36f);
            }
            draw.End();
        }
        base.Draw(time);
        if(smokeDirectory is not null)
        {
            smokeFrames++;
            if(smokeFrames is 15 or 30 or 45 or 60)
            {
                Directory.CreateDirectory(smokeDirectory);
                var width=GraphicsDevice.Viewport.Width;var height=GraphicsDevice.Viewport.Height;
                var pixels=new Color[width*height];GraphicsDevice.GetBackBufferData(pixels);
                using var texture=new Texture2D(GraphicsDevice,width,height);texture.SetData(pixels);
                using(var file=File.Create(Path.Combine(smokeDirectory,smokeFrames+".png")))texture.SaveAsPng(file,width,height);
                if(smokeFrames==15)OpenRules();
                else if(smokeFrames==30){tournament=null;OpenEngine(true,engines.Any(e=>e.EntryId is not null));}
                else if(smokeFrames==45)
                {
                    selector?.Execute(EngineSelectorCommand.Use);selector=null;
                    setup.SetHandle(false,"たんたんたぬき");setup.SetHandle(true,"こんこんきつね");BeginHandle(true);
                }
                else Exit();
            }
        }
    }
    private void DrawSelector(EngineSelectorSession session,Point mouse)
    {
        EngineSelectorScreen.Draw(draw,session,mouse);
        // The standalone host's small SpriteFont covers ASCII. Rasterize registered Japanese names.
        for(var slot=0;slot<EngineSelectorSession.PageSize;slot++)
        {
            var index=session.Page*EngineSelectorSession.PageSize+slot;if(index>=session.Entries.Count)break;
            var item=session.Entries[index];var human=engines[int.Parse(item.Id)].IsHuman;
            var row=EngineSelectorScreen.Row(slot);var inUse=index==session.InUseIndex;
            var hovered=(item.CanSelect||session.InspectUnavailable)&&row.Contains(mouse);
            var bounds=new Rectangle(row.X+86,row.Y+6,row.Width-(inUse?196:106),30);
            var fill=inUse?new Color(38,103,86):hovered?new Color(43,52,62):item.CanSelect?new Color(24,31,37):new Color(27,28,31);
            if(item.DisplayName.Any(c=>c>127)){draw.FillRectangle(bounds,fill);draw.DrawDynamicText(item.DisplayName,bounds,item.CanSelect?Color.White:new Color(145,145,145),.5f);}
            if(human)
            {
                draw.FillRectangle(new(row.X+55,row.Y+7,29,31),fill);
                draw.DrawCircle(new(row.X+69,row.Y+15),5,new Color(177,225,211));
                draw.FillRoundedRectangle(new(row.X+61,row.Y+22,16,13),4,new Color(177,225,211));
            }
        }
    }
    private static string FormatTime(int seconds)=>$"{seconds/60:00}:{seconds%60:00}";
    private void Panel(Rectangle bounds,string title)
    {
        draw.FillRectangle(bounds,new Color(21,29,36));draw.DrawRectangle(bounds,1,new Color(65,85,95));
        Text(title,new(bounds.X+24,bounds.Y+16,bounds.Width-48,32),.43f);
    }
    private void DrawBoardPreview()
    {
        Panel(ShogiLocalMatchSetupLayout.BoardPanel,"BOARD PREVIEW");
        Text("平手・初期局面",new(625,210,275,34),.4f);
        var board=ShogiLocalMatchSetupLayout.Board;const int cell=73;
        draw.FillRectangle(new(board.X-12,board.Y-12,cell*9+24,cell*9+24),new Color(84,65,41));
        draw.FillRectangle(new(board.X,board.Y,cell*9,cell*9),new Color(223,185,124));
        for(var i=0;i<=9;i++)
        {
            draw.FillRectangle(new(board.X+i*cell,board.Y,1,cell*9),new Color(89,67,38));
            draw.FillRectangle(new(board.X,board.Y+i*cell,cell*9,1),new Color(89,67,38));
            if(i<9){Text((9-i).ToString(),new(board.X+i*cell,board.Y-35,cell,27),.36f);Text("一二三四五六七八九"[i].ToString(),new(board.Right+16,board.Y+i*cell+18,35,35),.4f);}
        }
        var pieces=BoardRecord.Create(null,[]).Frames[0].Pieces;
        for(var i=0;i<81;i++)
        {
            if(pieces[i].Symbol=='\0')continue;
            var x=board.X+i%9*cell;var y=board.Y+i/9*cell;
            draw.FillRoundedRectangle(new(x+10,y+8,cell-20,cell-16),5,new Color(247,220,166));
            draw.DrawDynamicText(pieces[i].Glyph,new(x+24,y+10,cell-30,cell-20),new Color(41,32,22),.72f);
            if(!pieces[i].IsBlack)draw.FillRectangle(new(x+26,y+9,21,2),new Color(130,101,58));
        }
    }
    private void DrawPlayer(bool sente,Point mouse)
    {
        var bounds=ShogiLocalMatchSetupLayout.Player(sente);var player=setup.Player(sente);
        draw.FillRectangle(bounds,new Color(28,38,46));
        Text(sente?"▲先手":"▽後手",new(bounds.X+18,bounds.Y+15,128,38),.49f);
        Text("ENGINE",new(bounds.X+18,bounds.Y+61,120,27),.28f);
        DrawChoice(ShogiLocalMatchSetupLayout.Entry(sente),player.EntryName??"未選択（エンジン直接指定）",mouse);
        DrawChoice(ShogiLocalMatchSetupLayout.Engine(sente),player.IsHuman?"人間（盤上で操作）":player.EngineName??player.Name,mouse);
        Text("HANDLE",new(bounds.X+18,bounds.Y+118,125,32),.36f);
        DrawHandle(sente,mouse);
    }
    private void DrawChoice(Rectangle bounds,string value,Point mouse)
    {
        var hovered=bounds.Contains(mouse);draw.FillRectangle(bounds,hovered?new Color(45,65,74):new Color(21,30,37));
        draw.FillRectangle(new(bounds.X,bounds.Bottom-2,bounds.Width,2),hovered?new Color(148,223,204):new Color(83,111,126));
        Text(value,new(bounds.X+12,bounds.Y+3,bounds.Width-102,bounds.Height-6),.42f);
        Text("選択",new(bounds.Right-70,bounds.Y+5,58,bounds.Height-10),.32f);
    }
    private void BeginHandle(bool sente)
    {
        if(activeHandle==sente)return;
        EndHandle();activeHandle=sente;originalHandle=setup.Handle(sente);originalHandleOverride=sente?settings.BlackHandle:settings.WhiteHandle;handleText.Begin(originalHandle);
    }
    private void EndHandle(bool cancel=false)
    {
        if(activeHandle is {} side)setup.SetHandle(side,cancel?originalHandleOverride:handleText.Text);
        handleText.EndMouseSelection();activeHandle=null;draggingHandle=false;
    }
    private readonly int[] handleStart=[0,0];
    private readonly Texture2D?[] handleTextures=new Texture2D?[2];
    private readonly string?[] handleRendered=new string?[2];
    private (int Start,int End) HandleRange(bool sente)
    {
        var text=setup.Handle(sente);var side=sente?0:1;
        var positions=System.Globalization.StringInfo.ParseCombiningCharacters(text).Append(text.Length).ToArray();
        var start=activeHandle==sente?Math.Max(Math.Min(handleStart[side],handleText.CaretIndex),handleText.CaretIndex-120):0;
        start=positions.Last(p=>p<=Math.Clamp(start,0,text.Length));
        if(activeHandle==sente)
            while(start<handleText.CaretIndex && Measure(text[start..handleText.CaretIndex])>550)start=positions.First(p=>p>start);
        var end=start;
        foreach(var p in positions.Where(p=>p>start)){if(Measure(text[start..p])>560)break;end=p;}
        handleStart[side]=start;return(start,end);
    }
    private readonly Dictionary<string,float> handleMeasurements=new(StringComparer.Ordinal);
    private float Measure(string text)
    {
        if(handleMeasurements.TryGetValue(text,out var width))return width;
        width=textRasterizer.MeasureTextWidth(text,26,false);
        if(handleMeasurements.Count>=1024)handleMeasurements.Clear();handleMeasurements[text]=width;return width;
    }
    private int HandleCaret(Point point,bool sente)
    {
        var (start,end)=HandleRange(sente);var text=setup.Handle(sente);var x=point.X-ShogiLocalMatchSetupLayout.Handle(sente).X-10;
        var positions=System.Globalization.StringInfo.ParseCombiningCharacters(text[start..end]).Select(p=>start+p).Append(end);
        return positions.MinBy(p=>Math.Abs(Measure(text[start..p])-x));
    }
    private void DrawHandle(bool sente,Point mouse)
    {
        var side=sente?0:1;var active=activeHandle==sente;var bounds=ShogiLocalMatchSetupLayout.Handle(sente);
        draw.FillRectangle(bounds,new Color(15,23,29));
        draw.FillRectangle(new(bounds.X,bounds.Bottom,bounds.Width,3),active?new Color(147,244,200):bounds.Contains(mouse)?new Color(185,196,255):new Color(85,107,128));
        var (start,end)=HandleRange(sente);var text=setup.Handle(sente);var visible=text[start..end];
        if(!active && end<text.Length)visible+="…";
        if(active && handleText.SelectionLength>0)
        {
            var a=Math.Clamp(handleText.SelectionStart,start,end);var b=Math.Clamp(handleText.SelectionStart+handleText.SelectionLength,start,end);
            draw.FillRectangle(new(bounds.X+10+(int)Measure(text[start..a]),bounds.Y+3,Math.Max(0,(int)Measure(text[a..b])),bounds.Height-6),new Color(50,108,139));
        }
        if(handleRendered[side]!=visible)
        {
            handleTextures[side]?.Dispose();handleTextures[side]=null;handleRendered[side]=visible;
            if(visible.Length>0)
            {
                using var png=new MemoryStream(textRasterizer.RasterizePng(visible,26,false));
                handleTextures[side]=Texture2D.FromStream(GraphicsDevice,png,rgba=>{for(var i=0;i<rgba.Length;i+=4){rgba[i]=(byte)(rgba[i]*rgba[i+3]/255);rgba[i+1]=(byte)(rgba[i+1]*rgba[i+3]/255);rgba[i+2]=(byte)(rgba[i+2]*rgba[i+3]/255);}});
            }
        }
        if(handleTextures[side] is {} texture)canvas.SpriteBatch.Draw(texture,new Rectangle(bounds.X+10,bounds.Y+(bounds.Height-texture.Height)/2,texture.Width,texture.Height),Color.White);
        if(active)draw.FillRectangle(new(bounds.X+10+(int)Measure(text[start..Math.Clamp(handleText.CaretIndex,start,end)]),bounds.Y+5,2,bounds.Height-10),new Color(147,244,200));
    }
    [System.Runtime.InteropServices.DllImport("user32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode,EntryPoint="SetWindowTextW")]
    private static extern bool SetWindowText(IntPtr window,string text);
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
    protected override void Dispose(bool disposing){if(disposing){Window.TextInput-=OnText;foreach(var texture in handleTextures)texture?.Dispose();draw?.Dispose();canvas?.Dispose();fontTexture?.Dispose();}base.Dispose(disposing);}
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
