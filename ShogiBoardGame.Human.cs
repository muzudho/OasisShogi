using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using OasisShogi.LocalMatch;
using Color=Microsoft.Xna.Framework.Color;
using Rectangle=Microsoft.Xna.Framework.Rectangle;
using Point=Microsoft.Xna.Framework.Point;

internal sealed partial class ShogiBoardGame
{
    private readonly HumanMoveSession? humanMoves;
    private HumanMovePicker? humanPicker;
    private Rectangle humanBoardBounds;
    private int humanCell;
    private readonly Dictionary<char,Rectangle> humanHands=new();
    private bool confirmHumanResign;
    private Rectangle promoteButton,plainButton,resignButton;
    private bool CanHumanMove=>humanPicker is not null && humanMoves?.Pending?.Id==humanPicker.Request.Id && record.Result is null && frame==record.Frames.Count-1 && frame==humanPicker.Request.Ply;
    private void SynchronizeHumanTurn()
    {
        var request=humanMoves?.Pending;
        if(request is null){humanPicker=null;confirmHumanResign=false;return;}
        if(humanPicker?.Request.Id!=request.Id)
        {humanPicker=new(request);confirmHumanResign=false;frame=record.Frames.Count-1;}
    }
    private bool HandleHumanClick(Point point)
    {
        if(!CanHumanMove)return false;
        if(resignButton.Contains(point))
        {
            if(confirmHumanResign)SubmitHuman("resign");else confirmHumanResign=true;
            return true;
        }
        if(confirmHumanResign)
        {if(plainButton.Contains(point))confirmHumanResign=false;return point.Y is >=206 and <=239;}
        if(humanPicker!.PromotionChoices.Count>0)
        {
            if(promoteButton.Contains(point))SubmitHuman(humanPicker.ChoosePromotion(true));
            else if(plainButton.Contains(point))SubmitHuman(humanPicker.ChoosePromotion(false));
            else if(humanBoardBounds.Contains(point))humanPicker.Clear();
            return true;
        }
        foreach(var hand in humanHands)if(hand.Value.Contains(point)){humanPicker.SelectHand(hand.Key);return true;}
        if(humanCell>0 && humanBoardBounds.Contains(point))
        {
            var square=(point.Y-humanBoardBounds.Y)/humanCell*9+(point.X-humanBoardBounds.X)/humanCell;
            SubmitHuman(humanPicker.ClickSquare(square));return true;
        }
        return false;
    }
    private void SubmitHuman(string? move)
    {
        if(move is not null && humanPicker is {} picker && humanMoves!.TrySubmit(picker.Request.Id,move))
        {humanPicker=null;confirmHumanResign=false;}
    }
    private void DrawHumanTargets()
    {
        if(!CanHumanMove || humanCell<=0)return;
        if(humanPicker!.Source is {} from)Fill(SquareBounds(from),new Color(105,196,176)*.6f);
        foreach(var target in humanPicker.Targets)
        {
            var bounds=SquareBounds(target);
            Fill(new(bounds.X+humanCell/3,bounds.Y+humanCell/3,humanCell/3,humanCell/3),new Color(72,145,123)*.7f);
        }
    }
    private Rectangle SquareBounds(int square)=>new(humanBoardBounds.X+square%9*humanCell,humanBoardBounds.Y+square/9*humanCell,humanCell,humanCell);
    private void DrawHumanControls(int width)
    {
        if(humanMoves is null || record.Result is not null)return;
        Fill(new(20,205,width-40,33),PanelColor);
        var text=!CanHumanMove?humanMoves.Pending is null?"相手の準備・思考を待っています。":"着手するときは「最後」で現在の局面へ戻ってください。"
            :confirmHumanResign?"投了しますか？":humanPicker!.Message;
        var hasChoice=CanHumanMove&&(confirmHumanResign||humanPicker!.PromotionChoices.Count>0);
        var textWidth=Math.Max(80,width-(hasChoice?370:150));
        var size=Math.Clamp(textWidth/Math.Max(1,text.Length),10,15);
        Write(text,new(28+textWidth/2f,221),size,Paper);
        promoteButton=new(width-342,207,100,29);plainButton=new(width-234,207,100,29);resignButton=new(width-122,207,96,29);
        void Button(Rectangle bounds,string label)
        {Fill(bounds,bounds.Contains(Mouse.GetState().Position)?new Color(99,119,106):new Color(67,84,74));Write(label,new(bounds.Center.X,bounds.Center.Y),13,Paper);}
        if(!CanHumanMove)return;
        if(confirmHumanResign){Button(plainButton,"戻る");Button(resignButton,"投了する");}
        else
        {
            if(humanPicker!.PromotionChoices.Count>0){Button(promoteButton,"成る");Button(plainButton,"成らない");}
            Button(resignButton,"投了");
        }
    }
    internal string? HumanSmokeDirectory {get;init;}
    private int humanSmokeFrame;
    private void DrawHumanSmoke()
    {
        if(HumanSmokeDirectory is null)return;
        humanSmokeFrame++;
        if(humanSmokeFrame is not (15 or 30 or 45))return;
        Directory.CreateDirectory(HumanSmokeDirectory);
        var width=GraphicsDevice.Viewport.Width;var height=GraphicsDevice.Viewport.Height;
        var data=new Color[width*height];GraphicsDevice.GetBackBufferData(data);
        using var texture=new Microsoft.Xna.Framework.Graphics.Texture2D(GraphicsDevice,width,height);texture.SetData(data);
        using(var file=File.Create(Path.Combine(HumanSmokeDirectory,humanSmokeFrame+".png")))texture.SaveAsPng(file,width,height);
        if(!CanHumanMove)throw new InvalidOperationException("Human smoke has no active human turn.");
        if(humanSmokeFrame==15)
        {
            HandleHumanClick(SquareBounds(HumanMovePicker.Square('5','c')).Center);
            HandleHumanClick(SquareBounds(HumanMovePicker.Square('5','b')).Center);
            if(humanPicker!.PromotionChoices.Count!=2)throw new InvalidOperationException("Promotion controls did not open.");
        }
        else if(humanSmokeFrame==30)
        {
            humanPicker!.Clear();
            HandleHumanClick(humanHands['R'].Center);
            if(humanPicker.Drop!='R')throw new InvalidOperationException("Hand piece could not be selected.");
        }
        else
        {
            HandleHumanClick(SquareBounds(HumanMovePicker.Square('5','e')).Center);
            if(humanMoves!.Pending is not null)throw new InvalidOperationException("Drop click did not submit the human move.");
            Exit();
        }
    }
}
