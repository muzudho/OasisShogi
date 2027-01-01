namespace OasisShogi.LocalMatch;

/// <summary>Board/hand selections resolved only against the legal moves supplied by the match.</summary>
public sealed class HumanMovePicker(HumanMoveRequest request)
{
    public HumanMoveRequest Request {get;}=request;
    public int? Source {get;private set;}
    public char? Drop {get;private set;}
    public IReadOnlyList<string> PromotionChoices {get;private set;}=[];
    public string Message {get;private set;}="駒か持ち駒を選び、行き先をクリックしてください。";
    public IEnumerable<int> Targets=>ActiveMoves().Select(m=>Square(m[2],m[3])).Distinct();
    private IEnumerable<string> ActiveMoves()=>Request.LegalMoves.Where(m=>Drop is {} drop?m.StartsWith(drop+"*",StringComparison.Ordinal):Source is {} source && m[1]!='*' && Square(m[0],m[1])==source);
    public static int Square(char file,char rank)=>(rank-'a')*9+('9'-file);
    public static string Coordinate(int square)=>((char)('9'-square%9)).ToString()+(char)('a'+square/9);
    public void Clear(){Source=null;Drop=null;PromotionChoices=[];Message="駒か持ち駒を選び、行き先をクリックしてください。";}
    public bool SelectHand(char piece)
    {
        piece=char.ToUpperInvariant(piece);
        if(!Request.LegalMoves.Any(m=>m.StartsWith(piece+"*",StringComparison.Ordinal))){Message="この持ち駒は今は打てません。";return false;}
        Source=null;Drop=piece;PromotionChoices=[];Message="打つ場所をクリックしてください。";return true;
    }
    public string? ClickSquare(int square)
    {
        if(square<0||square>=81)return null;
        var matches=ActiveMoves().Where(m=>Square(m[2],m[3])==square).ToArray();
        if(matches.Length==1){PromotionChoices=[];return matches[0];}
        if(matches.Length>1){PromotionChoices=matches;Message="成る・成らないを選んでください。";return null;}
        if(Request.LegalMoves.Any(m=>m[1]!='*' && Square(m[0],m[1])==square))
        {Source=square;Drop=null;PromotionChoices=[];Message="行き先をクリックしてください。";}
        else Message="そこには指せません。駒や行き先を選び直してください。";
        return null;
    }
    public string? ChoosePromotion(bool promote)=>PromotionChoices.FirstOrDefault(m=>m.EndsWith('+')==promote);
}
