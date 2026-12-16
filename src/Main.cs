using HarmonyLib;
using Kingmaker.Blueprints.JsonSystem;
using Kingmaker.Localization;
using Kingmaker.Localization.Shared;
using QqyxCore.UI;
using QqyxCore.Reactions;
using UnityModManagerNet;

namespace QqyxCore;

public sealed class Settings : UnityModManager.ModSettings {
    public bool ShowIndependentUi = true;
    public int IndependentUiTransparencyPercent;
    public override void Save(UnityModManager.ModEntry entry) => Save(this, entry);
}

public static class Main {
    internal static UnityModManager.ModEntry.ModLogger Log;
    internal static Settings ModSettings;
    internal static bool Ready { get; private set; }
    internal static string L(string en, string zh) => LocalizationManager.CurrentLocale == Locale.zhCN ? zh : en;
    private static UnityModManager.ModEntry entry;

    /// <summary>True after the panel and optional 3R bridge have initialized.</summary>
    public static bool IsReady => Ready;

    public static bool Load(UnityModManager.ModEntry mod) {
        entry = mod;
        Log = mod.Logger;
        ModSettings = UnityModManager.ModSettings.Load<Settings>(mod);
        mod.OnGUI = _ => IndependentUiPreferences.DrawSettings(ModSettings);
        mod.OnSaveGUI = e => ModSettings.Save(e);
        var harmony = new Harmony(mod.Info.Id);
        try {
            harmony.PatchAll(typeof(Main).Assembly);
            PanelPages.Register("QqyxCore.reactions", "反应", page => {
                void Update() => ReactionHud.SetSettingsPage(page.Root, page.Skin, page.Unit, true);
                page.Refresh += Update;
                page.Closed += () => ReactionHud.SetSettingsPage(null, null, null, false);
            }, 100);
            return true;
        } catch {
            harmony.UnpatchAll(harmony.Id);
            throw;
        }
    }

    // All UMM entry points have run before the game builds its blueprint cache.
    // Resolve the optional provider here so neither mod needs a load-order constraint.
    [HarmonyPatch(typeof(BlueprintsCache), nameof(BlueprintsCache.Init))]
    private static class Bootstrap {
        [HarmonyPrefix, HarmonyPriority(Priority.First)]
        private static void Prefix() {
            if (Ready)
                return;
            var old = UnityModManager.FindMod("Qqyx3RExpansion");
            if (old?.Active == true && old.Assembly != null &&
                old.Assembly.GetType("Qqyx3RExpansion.Psionics.PsionHud") != null) {
                try {
                    Legacy.Connect(old.Assembly, !File.Exists(Path.Combine(entry.Path, "Settings.xml")));
                } catch (Exception e) {
                    Log.Error("3R 兼容接口不匹配，已保留原面板并停用 Core 的战斗入口。\n" + e);
                    return;
                }
            }
            PanelHost.Install();
            Ready = true;
            Log.Log(Legacy.Active ? "Core 已接管 3R 面板与反应。" : "Core 已独立加载。");
        }
    }
}
