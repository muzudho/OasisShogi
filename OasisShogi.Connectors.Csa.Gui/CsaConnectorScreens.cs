namespace OasisShogi.Connectors.Csa.Gui;

using Microsoft.Xna.Framework;
using StationeryUI.MonoGame;
using StationeryUI.MonoGame.Controls.Button;
using OasisShogi.Connectors.Csa.Application;

public enum CsaCommand { None, Back, Add, Edit, Duplicate, Delete, ConfirmDelete, CancelDelete, Import, Previous, Next, Connect, Save, Discard, SelectEngine, Identity, Check, Play, Stop, Lobby, Watch }

/// <summary>CSA destination management and connection screens, independent of the Game Oasis host.</summary>
public static class CsaConnectorScreens
{
    public static readonly string[] FieldLabels = OasisShogi.Connectors.Csa.Application.UniversalForms.CsaDestinationForm.Definition.Fields.Select(field => field.Label).ToArray();
    public static Rectangle Row(int slot) => new(180, 282 + slot * 96, 1500, 80);
    public static Rectangle Field(int index) => new(510, 240 + index * 77, 1120, 54);
    private static readonly Dictionary<CsaCommand, (Rectangle Bounds, string Label)> Buttons = new()
    {
        [CsaCommand.Back] = (new(1480, 128, 210, 58), "BACK"),
        [CsaCommand.Lobby] = (new(1210, 128, 240, 58), "LOBBY"),
        [CsaCommand.Watch] = (new(1340, 710, 340, 64), "WATCH GAME"),
        [CsaCommand.Add] = (new(180, 824, 155, 56), "ADD"),
        [CsaCommand.Edit] = (new(350, 824, 155, 56), "EDIT"),
        [CsaCommand.Duplicate] = (new(520, 824, 210, 56), "DUPLICATE"),
        [CsaCommand.Delete] = (new(745, 824, 155, 56), "DELETE"),
        [CsaCommand.Import] = (new(915, 824, 270, 56), "IMPORT JSON..."),
        [CsaCommand.Previous] = (new(180, 754, 140, 52), "PREV"),
        [CsaCommand.Next] = (new(335, 754, 140, 52), "NEXT"),
        [CsaCommand.Connect] = (new(1390, 824, 290, 56), "CONNECT..."),
        [CsaCommand.Save] = (new(1330, 910, 300, 58), "SAVE & CLOSE"),
        [CsaCommand.Discard] = (new(510, 910, 220, 58), "DISCARD"),
        [CsaCommand.SelectEngine] = (new(1330, 422, 350, 58), "SELECT ENGINE..."),
        [CsaCommand.Identity] = (new(1330, 566, 350, 56), "CHANGE IDENTITY"),
        [CsaCommand.Check] = (new(180, 710, 380, 64), "CHECK CONNECTION"),
        [CsaCommand.Play] = (new(600, 710, 380, 64), "START MATCH"),
        [CsaCommand.Stop] = (new(1020, 710, 290, 64), "STOP"),
        [CsaCommand.ConfirmDelete] = (new(980, 824, 300, 56), "DELETE THIS?"),
        [CsaCommand.CancelDelete] = (new(1300, 824, 230, 56), "CANCEL"),
    };
    private static IEnumerable<CsaCommand> Visible(CsaConnectionSession state, bool running, bool deleting)
    {
        if (state.IsEditing) return [CsaCommand.Save, CsaCommand.Discard];
        if (deleting) return [CsaCommand.ConfirmDelete, CsaCommand.CancelDelete];
        if (state.IsConnection) return running ? [CsaCommand.Back, CsaCommand.Lobby, CsaCommand.Watch, CsaCommand.Stop] :
            [CsaCommand.Back, CsaCommand.Lobby, CsaCommand.Watch, CsaCommand.SelectEngine, CsaCommand.Identity, CsaCommand.Check, CsaCommand.Play];
        return running ? [CsaCommand.Back, CsaCommand.Connect] :
            [CsaCommand.Back, CsaCommand.Add, CsaCommand.Edit, CsaCommand.Duplicate, CsaCommand.Delete, CsaCommand.Import, CsaCommand.Previous, CsaCommand.Next, CsaCommand.Connect];
    }
    public static CsaCommand Hit(Point point, CsaConnectionSession state, bool running, bool deleting) =>
        Visible(state, running, deleting).FirstOrDefault(command => Buttons[command].Bounds.Contains(point));

    public static void Draw(StationeryDrawingTools draw, Point mousePosition, CsaConnectionSession state, bool running, string status, bool deleting, int caret, string? recordPath = null, Action? background = null)
    {
        var mouse = draw.ToVirtualPoint(mousePosition); draw.Begin(); if(background is not null)background();else draw.FillRectangle(new(0,0,1920,1080),new Color(235,239,242));
        draw.FillRectangle(new(100, 76, 1720, 932), new Color(21, 25, 32));
        void Text(string value, int x, int y, int width, int height, float scale = .4f, Color? color = null) =>
            draw.DrawDynamicText(Short(value, 120), new(x, y, width, height), color ?? Color.White, scale);
        Text(state.IsEditing ? "CSA 接続先の編集" : state.IsConnection ? "CSA 接続" : "CSA 接続先登録", 180, 128, 1200, 70, .7f);
        if (state.IsEditing)
        {
            global::GameOasis.Shared.Gui.UniversalForms.UniversalFormEditor.Draw(draw,
                OasisShogi.Connectors.Csa.Application.UniversalForms.CsaDestinationForm.Definition,i=>state.Draft[i],
                i=>new(new Rectangle(180,Field(i).Y+8,300,42),Field(i)),
                new(state.ActiveField,caret),mouse);
            Text(state.Message, 180, 867, 1450, 36, .32f, new Color(255, 195, 140));
        }
        else if (state.IsConnection)
        {
            var profile = state.Selected;
            Text(profile?.DisplayName ?? "未選択", 180, 258, 1450, 64, .6f);
            Text(profile is null ? "" : $"{profile.Host}:{profile.Port}", 180, 330, 1450, 48, .42f, new Color(150, 215, 210));
            Text("エントリー", 180, 382, 1200, 38, .32f, new Color(160, 185, 190));
            Text(state.EntryLabel, 180, 428, 1100, 46, .48f);
            Text("エンジン: " + state.EngineLabel, 370, 492, 1280, 42, .34f);
            Text(state.IdentityLabel, 180, 566, 1100, 48, .4f);
            Text("ログイン名: " + state.LoginLabel + "   パスワード: ********", 180, 636, 1450, 40, .35f);
            Text(string.IsNullOrEmpty(state.Message) ? status : state.Message + " / " + status, 180, 812, 1470, 80, .36f, new Color(255, 210, 140));
            Text("CHECK は接続確認。対応コネクターの START MATCH は STOP まで連続対局します。", 180, 916, 1500, 38, .34f);
            Text(recordPath is null ? "BACK で画面を離れても接続は続きます。STOP またはアプリ終了で切断します。" : "棋譜保存: " + recordPath, 180, 962, 1500, 30, .3f);
        }
        else
        {
            Text("接続先を登録し、選択して接続画面へ進みます。認証情報は個人設定に保存します。", 180, 220, 1500, 40, .36f, new Color(160, 185, 190));
            for (var slot = 0; slot < 5; slot++)
            {
                var index = state.Page * 5 + slot; if (index >= state.Catalog.Profiles.Count) break;
                var profile = state.Catalog.Profiles[index]; var row = Row(slot);
                global::GameOasis.Shared.Gui.UniversalForms.ServerDestinationList.DrawRow(draw,
                    new(profile.Id,profile.DisplayName,profile.Host,profile.Port),row,index,index==state.SelectedIndex,mouse);
            }
            if (state.Catalog.Profiles.Count == 0) Text("接続先がありません。ADD または IMPORT JSON... で追加してください。", 180, 310, 1450, 60, .4f);
            Text($"PAGE {state.Page + 1} / {Math.Max(1, (state.Catalog.Profiles.Count + 4) / 5)}", 510, 754, 800, 42, .35f);
            Text(deleting ? "選択した接続先を削除しますか？" : state.Message, 180, 900, 1470, 38, .34f, new Color(255, 210, 140));
            Text("保存先: " + state.Catalog.FilePath, 180, 956, 1500, 34, .25f, new Color(130, 150, 160));
        }
        foreach (var command in Visible(state, running, deleting))
        {
            var button = Buttons[command];
            new Button(button.Bounds, button.Label, command == CsaCommand.Check ? .32f : .36f).Draw(mouse, draw);
        }
        draw.End();
    }
    private static string Short(string value, int length) => value.Length <= length ? value : value[..(length - 3)] + "...";
}
