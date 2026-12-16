using System;
using QqyxCore.UI;
using QqyxCore.Reactions;
using UnityModManagerNet;

namespace Example;

// Separate consumer. No Harmony patches, private APIs, blueprint edits or 3R dependency.
public static class Entry {
    private const string Shield = "ef768022b0785eb43a18969903c537c4";
    private static IDisposable page, reaction;

    public static bool Load(UnityModManager.ModEntry mod) {
        page = PanelPages.Register("QqyxCore.Example.shield", "应变示例", Open);
        return true;
    }

    private static void Open(PageContext context) {
        context.Skin.SectionBar(context.Root, "护盾术 · " + context.Unit.CharacterName, 20, 16, 674);
        context.Label("启用后，拥有可用护盾术法术位的角色在自己即将受到攻击时可施放护盾术。", 20, 56, 674);
        context.Label("使用原有法术位，占用下轮迅捷动作。常规施法不变。", 20, 90, 674);
        context.Label("此开关对本次游戏会话的全队生效。可到「反应」页为单个角色关闭提示。", 20, 124, 674);
        var state = context.Skin.Text(context.Root, "", 20, 180, 270, 36, 16, PanelSkin.Gold);
        context.Refresh += () => state.text = reaction == null ? "当前未启用" : "已启用护盾术反应";
        context.Button("启用", 20, 230, 120, 34, () => {
            if (reaction != null)
                return;
            var rules = ReactionApi.Immediate(ReactionTrigger.TargetedAttack);
            rules.RequiresSpellbook = true;
            reaction = ReactionApi.Register(Shield, rules);
        });
        context.Button("停用", 150, 230, 120, 34, () => {
            reaction?.Dispose();
            reaction = null;
        });
    }
}
