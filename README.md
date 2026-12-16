# 芊芊羽兮核心 · QqyxCore

《开拓者：正义之怒》的公共模组框架。各个模组可以把自己的页面放进同一个悬浮面板，也可以共用一套回合制反应窗口。

例如，给角色加一个「护盾术」反应。敌人准备攻击时，玩家可以选择立即施放，或让攻击照常进行。模组作者只需指定法术和触发条件，Core 负责显示选项、等待选择、提交施法指令和恢复敌方行动。

[开发接入指南](接入指南.md) · [护盾术示例源码](example/Entry.cs) · [示例模组配置](example/Info.json) · [MIT 许可](LICENSE)

## 可以接入什么

| 想做的事 | 使用的接口 |
| --- | --- |
| 增加资源、职业或法术管理页 | [`PanelPages.Register`](src/UI/PanelPages.cs) 支持页面排序、按角色显示和注销 |
| 给已有能力增加反应机会，保留原施放方式 | [`ReactionApi.Register`](src/Reactions/ReactionApi.cs) 按蓝图 GUID 注册 |
| 制作新的直觉动作法术或装备能力 | [`ReactionAbilityProfile`](src/Reactions/ReactionCatalog.cs) 配置触发条件、目标和动作消耗 |
| 只在特定攻击或施法时提示 | [`IReactionTriggerFilter`](src/Reactions/ReactionCatalog.cs) 检查即将执行的指令 |
| 反制正在施法的敌人 | [`QqyxCounterspellOnly`](src/Reactions/ReactionCounterspell.cs) 限制目标并设置施法者等级上限 |

目前支持 PC 键鼠界面。反应在回合制战斗中触发，时点包括自己或盟友即将受攻击，以及敌人即将使用法术、类法术或超自然能力。

## 接入示例

在你的模组 `Info.json` 的 `Requirements` 数组中加入 `"QqyxCore"`，并在工程中引用 `QqyxCore.dll`。将引用的 `Private` 设为 `false`，让所有模组共用玩家安装的那一份 Core。

下面两段代码可以分别放进模组的 `Load` 方法。保留返回的注册句柄，需要撤销时调用 `Dispose()`。

**添加页面**　引入 `QqyxCore.UI`，为页面取一个带有自己模组名的唯一 ID。

```csharp
var page = PanelPages.Register("MyMod.resources", "资源", context => {
    context.Label("当前角色 · " + context.Unit.CharacterName, 20, 20, 650);
});
```

**添加反应**　引入 `QqyxCore.Reactions`。下面的护盾术需要角色已有可用法术位。确认施放后会占用下个正常回合的迅捷动作。

```csharp
var rules = ReactionApi.Immediate(ReactionTrigger.TargetedAttack);
rules.RequiresSpellbook = true;
var reaction = ReactionApi.Register("ef768022b0785eb43a18969903c537c4", rules);
```

[完整示例](example/Entry.cs) 将两者放在一起。玩家在「应变示例」页面启用护盾术后，可以到「反应」页面单独关闭某个角色的提示。

## 构建与安装

在 Windows 上准备好游戏、Unity Mod Manager、.NET Framework 4.8.1 和支持 `.slnx` 的 .NET SDK。本项目使用 .NET SDK 9.0.318 验证。仓库不附带游戏程序集。

在仓库根目录打开 PowerShell，将路径替换为包含 `Wrath_Data` 的游戏根目录。

```powershell
.\Build.ps1 -WrathInstallDir "你的游戏根目录"
```

脚本会在 `artifacts` 生成两个可用 Unity Mod Manager 安装的压缩包。

- **QqyxCore** 是公共前置，可以独立运行。只装核心时，若角色没有反应来源，反应列表会是空的。
- **QqyxCore.Example** 是可选示例，依赖 Core。安装后从「应变示例」页面手动启用护盾术反应。

## 与 3R 联用

Core 可以独立于 [qqyx 的 3R 扩展](https://github.com/qianqianyuxi233/Qqyx3RExpansion) 和 TabletopTweaks-Core 使用。联用时请保留 3R 自己的前置。Core 接管悬浮面板和反应窗口，3R 提供灵能、灵皮及原有法术内容。新增页面直接向 Core 注册即可。

**当前验证范围**　v1.0.0.0 已通过独立构建和离线检查，并针对 3R v1.1.2.1 验证了两种补丁加载顺序。游戏内的界面、战斗结算和存读档仍待实测。详见[测试步骤](接入指南.md#构建和验收)。

## 使用与贡献

欢迎其他作者直接引用、修改或分发。项目采用 [MIT 许可](LICENSE)，复制或分发代码时请保留版权和许可声明。若你需要新的触发时点或页面接口，欢迎在 [Issues](https://github.com/qianqianyuxi233/QqyxCore/issues) 描述想实现的玩法。
