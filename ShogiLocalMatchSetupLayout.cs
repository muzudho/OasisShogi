using Microsoft.Xna.Framework;
using Rectangle=Microsoft.Xna.Framework.Rectangle;

internal static class ShogiLocalMatchSetupLayout
{
    public static Rectangle BoardPanel=>new(110,190,830,800);
    public static Rectangle RulesPanel=>new(990,190,820,204);
    public static Rectangle PlayersPanel=>new(990,410,820,412);
    public static Rectangle Player(bool sente)=>new(1010,sente?636:448,780,166);
    public static Rectangle Entry(bool sente)=>new(1164,Player(sente).Y+10,600,40);
    public static Rectangle Engine(bool sente)=>new(1164,Player(sente).Y+57,600,36);
    public static Rectangle Handle(bool sente)=>new(1164,Player(sente).Y+112,600,38);
    public static Rectangle Board=>new(186,282,660,660);
}
