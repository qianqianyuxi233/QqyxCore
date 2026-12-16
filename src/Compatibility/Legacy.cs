using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Kingmaker.Blueprints;
using Kingmaker.EntitySystem;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using Kingmaker.UnitLogic.Commands;
using Kingmaker.UnitLogic.Commands.Base;
using Kingmaker.Utility;
using QqyxCore.Reactions;
using QqyxCore.UI;
using TurnBased.Controllers;
using UnityEngine;
using TMPro;

namespace QqyxCore;

// Adapter for the released 3R binary. No reference to its assembly at build time.
// Keep existing saved UnitParts, blueprint GUIDs, costs and spell effects in their owning mod.
internal static class Legacy {
    private const string R = "Reactions.", P = "Psionics.";
    private static Assembly source;
    internal static bool Active { get; private set; }
    private static Type TypeOf(string name) => source.GetType("Qqyx3RExpansion." + name, true);
    private static MethodInfo Method(string name, string member) =>
        AccessTools.Method(TypeOf(name), member) ?? throw new MissingMethodException(name, member);
    private static FieldInfo Field(string name, string member) =>
        AccessTools.Field(TypeOf(name), member) ?? throw new MissingFieldException(name, member);
    private static T Bind<T>(string name, string member) where T : Delegate =>
        (T)Delegate.CreateDelegate(typeof(T), Method(name, member));
    private static MethodInfo Part(string method, string type) =>
        typeof(EntityPartsManager).GetMethods().Single(m => m.Name == method && m.IsGenericMethod &&
            m.GetParameters().Length == 0).MakeGenericMethod(TypeOf(R + type));

    internal static Func<AbilityData, bool> HasResources;
    internal static Func<UnitEntityData, bool> Commit;
    private static Func<TurnController, bool> privateTurn;
    private static Func<BlueprintBuff> perception;
    private static Action<UnitUseAbility, AbilityExecutionContext> settle;
    private static MethodInfo getDebt, ensureDaze, tryPlan, tryGetPlan, filter, refresh;
    private static PropertyInfo reserved, cost, power, baseCost, totalCost;
    private static FieldInfo daze, aftermath, powerId;
    private static Type ruleType, filterType, triggerType, psionicMark;
    private static (FieldInfo From, FieldInfo To)[] fields;
    private static readonly ConditionalWeakTable<BlueprintComponent, ReactionAbilityProfile> profiles = new();
    private const string Hud = P + "PsionHud";
    private static readonly Dictionary<string, FieldInfo> hud = new();

    internal static void Connect(Assembly assembly, bool migrateSettings) {
        source = assembly;
        ruleType = TypeOf(R + "ReactionAbilityProfile");
        filterType = TypeOf(R + "IReactionTriggerFilter");
        triggerType = TypeOf(R + "ReactionTrigger");
        filter = Method(R + "IReactionTriggerFilter", "MatchesReactionTrigger");
        fields = ruleType.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
            .Select(f => (From: f, To: AccessTools.Field(typeof(ReactionAbilityProfile), f.Name)))
            .Where(pair => pair.To != null).ToArray();
        if (fields.Length < 11)
            throw new InvalidOperationException("3R reaction profile mismatch");
        HasResources = Bind<Func<AbilityData, bool>>(R + "ReactionCatalog", "HasResources");
        Commit = Bind<Func<UnitEntityData, bool>>(R + "ImmediateActionDebt", "Commit");
        privateTurn = Bind<Func<TurnController, bool>>(P + "PsionL6Temporal", "IsPrivate");
        perception = Bind<Func<BlueprintBuff>>("Counterspells.CounterspellContent", "get_BattlemagicPerceptionBuff");
        settle = Bind<Action<UnitUseAbility, AbilityExecutionContext>>(P + "PsionicHarmonyPatches", "SettleCountered");
        tryGetPlan = Method(P + "PsionicHarmonyPatches", "TryGetPlan");
        tryPlan = Method(P + "PsionicAbilityAdapter", "TryPlan");
        psionicMark = TypeOf(P + "PsionicAbilityComponent");
        powerId = Field(P + "PsionicAbilityComponent", "PowerId");
        var plan = TypeOf(P + "ManifestPlan");
        cost = AccessTools.Property(plan, "Cost");
        power = AccessTools.Property(plan, "Power");
        totalCost = AccessTools.Property(plan, "TotalCost");
        baseCost = AccessTools.Property(power.PropertyType, "BaseCost");
        getDebt = Part("Get", "QqyxImmediateDebtPart");
        reserved = AccessTools.Property(getDebt.ReturnType, "Reserved");
        ensureDaze = Part("Ensure", "QqyxCelerityAftermath");
        aftermath = Field(R + "QqyxCelerityAftermath", "Active");
        daze = Field(R + "ReactionSpells", "Dazed");
        LegacyRing.CasterLevel = (int)Field(R + "ReactionSpellBattleRing", "CasterLevel").GetRawConstantValue();
        PerceptionGuid = (string)Field("Counterspells.CounterspellContent", "BattlemagicPerceptionGuid").GetRawConstantValue();
        LegacyRing.TrySpend = Bind<Func<AbilityData, bool>>(R + "ReactionSpellBattleRing", "TrySpend");
        LegacyRing.Test = Bind<Func<AbilityData, bool>>(R + "ReactionSpellBattleRing", "IsCounter");
        Counters.LegacyCap = Bind<Counters.ReadCap>("Counterspells.CounterspellContent", "TryGetDispelCap");
        Counters.LegacyVariant = Bind<Func<Kingmaker.UnitLogic.Abilities.Blueprints.BlueprintAbility, bool>>(
            "Counterspells.CounterspellContent", "IsDispelCounterVariant");
        Counters.LegacyImmediate = Bind<Func<AbilityData, bool>>(P + "PsionL10LegendaryDispel", "IsCounter");
        foreach (var member in new[] { "instance", "canvasRect", "unit", "expanded", "ledgerPage", "panel",
                     "detailOwner", "badgeLabel", "smlText", "mlText", "pool" })
            hud[member] = Field(Hud, member);
        refresh = Method(Hud, "Refresh");
        var settings = Field("Main", "ModSettings").GetValue(null);
        if (migrateSettings && settings != null) {
            Main.ModSettings.ShowIndependentUi = (bool)Field("Settings", "ShowIndependentUi").GetValue(settings);
            Main.ModSettings.IndependentUiTransparencyPercent = (int)Field("Settings", "IndependentUiTransparencyPercent").GetValue(settings);
        }

        var harmony = new Harmony("QqyxCore.3R");
        void Redirect(string type, string method, string patch, bool after = false) {
            var target = Method(type, method);
            var replacement = new HarmonyMethod(typeof(Legacy), patch);
            try {
                if (after)
                    harmony.Patch(target, postfix: replacement);
                else
                    harmony.Patch(target, prefix: replacement);
            } catch (Exception ex) {
                throw new InvalidOperationException($"Cannot redirect {type}.{method}", ex);
            }
        }
        try {
            // Suppress only the original prompt. Without its instance the original
            // BeforeStart guard is false, so the legacy turn controller remains idle.
            Redirect(R + "ReactionHud", "Attach", nameof(Skip));
            // Leave spell observation (ring and perception log messages) in 3R.
            Redirect(R + "ReactionRuntime", "IsControlTurn", nameof(ControlTurn));
            Redirect(R + "ReactionRuntime", "ImmediateContext", nameof(Context));
            Redirect(R + "ReactionAbilityProfile", "IsAbilityRestrictionPassed", nameof(Restriction));
            Redirect(R + "QqyxCounterspellOnly", "IsAbilityRestrictionPassed", nameof(CounterAllowed));
            Redirect(R + "QqyxCounterspellOnly", "IsTargetRestrictionPassed", nameof(CounterTarget));
            Redirect(R + "QqyxCounterspellOnly", "GetAbilityTargetRestrictionUIText", nameof(CounterError));
            Redirect(Hud, "Mount", nameof(HideOldCanvas), true);
            Redirect(Hud, "BlocksWorldPointer", nameof(Pointer));
            Redirect("IndependentUiPreferences", "get_Visible", nameof(Visible));
            Redirect("IndependentUiPreferences", "DrawSettings", nameof(SettingsNotice));
            PanelPages.Register("Qqyx3RExpansion.psionics", "灵能", OpenLedger, 0, _ => Renderer != null);
            Active = true;
        } catch {
            try { harmony.UnpatchAll(harmony.Id); } catch (Exception e) { Main.Log?.Error(e.ToString()); }
            throw;
        }
    }

    private static bool Skip() => false;
    private static bool ControlTurn(TurnController __0, ref bool __result) {
        __result = ReactionRuntime.IsControlTurn(__0);
        return false;
    }
    private static bool Context(UnitEntityData __0, ref TurnController __result) {
        __result = ReactionRuntime.ImmediateContext(__0);
        return false;
    }
    private static bool Restriction(object __instance, AbilityData __0, ref bool __result) {
        __result = ConvertProfile((BlueprintComponent)__instance).IsAbilityRestrictionPassed(__0);
        return false;
    }
    private static bool CounterAllowed(AbilityData __0, ref bool __result) {
        __result = ReactionRuntime.CanUseCounterVariant(__0);
        return false;
    }
    private static bool CounterTarget(UnitEntityData __0, TargetWrapper __1, ref bool __result) {
        __result = ReactionRuntime.IsCounterTarget(__0, __1?.Unit);
        return false;
    }
    private static bool CounterError(UnitEntityData __0, TargetWrapper __1, ref string __result) {
        __result = ReactionRuntime.CounterTargetError(__0, __1?.Unit);
        return false;
    }
    private static bool Visible(ref bool __result) { __result = IndependentUiPreferences.Visible; return false; }
    private static bool SettingsNotice() {
        GUILayout.Label("独立 UI 的显示与透明度请在「芊芊羽兮核心」中设置。");
        return false;
    }
    private static bool Pointer(ref bool __result) { __result = PanelHost.BlocksWorldPointer(); return false; }

    private static ReactionAbilityProfile ConvertProfile(BlueprintComponent old) =>
        profiles.GetValue(old, component => {
            var result = new ReactionAbilityProfile();
            foreach (var pair in fields) {
                var value = pair.From.GetValue(component);
                pair.To.SetValue(result, pair.To.FieldType.IsEnum
                    ? Enum.ToObject(pair.To.FieldType, Convert.ToInt32(value)) : value);
            }
            return result;
        });

    internal static ReactionAbilityProfile Profile(Kingmaker.UnitLogic.Abilities.Blueprints.BlueprintAbility bp) {
        if (!Active || bp?.ComponentsArray == null)
            return null;
        foreach (var component in bp.ComponentsArray)
            if (ruleType.IsInstanceOfType(component))
                return ConvertProfile(component);
        return null;
    }

    internal static bool Matches(BlueprintComponent component, UnitCommand command, UnitEntityData unit, ReactionTrigger observed) =>
        !Active || !filterType.IsInstanceOfType(component) ||
        (bool)filter.Invoke(component, new object[] { command, unit, Enum.ToObject(triggerType, (int)observed) });

    internal static bool Reserved(UnitEntityData unit) => Active && getDebt.Invoke(unit.Parts, null) is { } part &&
        (bool)reserved.GetValue(part);
    internal static bool IsPrivate(TurnController turn) => Active && privateTurn(turn);
    internal static void ApplyDaze(UnitEntityData unit) {
        if (!Active || daze.GetValue(null) is not BlueprintBuff buff)
            return;
        unit.Descriptor.AddBuff(buff, null, TimeSpan.FromSeconds(18));
        aftermath.SetValue(ensureDaze.Invoke(unit.Parts, null), true);
    }
    private static BlueprintComponent Mark(AbilityData a) => Active ?
        a.Blueprint.ComponentsArray?.FirstOrDefault(c => psionicMark.IsInstanceOfType(c)) : null;
    internal static bool IsPsionic(AbilityData a) => Mark(a) != null;
    internal static bool IsTemporal(AbilityData a) => Mark(a) is { } mark &&
        (string)powerId.GetValue(mark) == "temporal-acceleration";
    internal static string PerceptionGuid { get; private set; }
    internal static BlueprintBuff PerceptionBuff => Active ? perception() : null;
    internal static void SettleCountered(UnitUseAbility cmd, AbilityExecutionContext context) {
        if (Active)
            settle(cmd, context);
    }
    internal static int Extra(AbilityExecutionContext context) {
        object[] args = { context, null };
        if (!Active || !(bool)tryGetPlan.Invoke(null, args))
            return 0;
        return (int)cost.GetValue(args[1]) - (int)baseCost.GetValue(power.GetValue(args[1]));
    }
    internal static int? Cost(AbilityData a) {
        object[] args = { a, null, null, null };
        return Active && (bool)tryPlan.Invoke(null, args) ? (int)totalCost.GetValue(args[1]) : null;
    }

    // Leave the original component alive as a renderer only. Its inactive canvas
    // can never receive input. Lend the ledger to Core for exactly one page mount.
    private static object Renderer => Active ? hud["instance"].GetValue(null) : null;
    private static void HideOldCanvas(object __instance) =>
        ((RectTransform)hud["canvasRect"].GetValue(__instance)).gameObject.SetActive(false);
    internal static bool DetailVisible => Renderer is { } renderer && hud["detailOwner"].GetValue(renderer) != null;
    internal static string Status(UnitEntityData unit) {
        if (Renderer is not { } renderer || !ReferenceEquals(hud["unit"].GetValue(renderer), unit) ||
            hud["pool"].GetValue(renderer) == null)
            return null;
        string Text(string field) => (hud[field].GetValue(renderer) as TMP_Text)?.text;
        return Text("smlText") + " · " + Text("mlText") + " · " + Text("badgeLabel");
    }
    private static void OpenLedger(PageContext page) {
        RectTransform ledger = null;
        object owner = null;
        page.Refresh += () => {
            var renderer = Renderer;
            if (renderer == null || !ReferenceEquals(hud["unit"].GetValue(renderer), page.Unit))
                return;
            var node = hud["ledgerPage"].GetValue(renderer) as RectTransform;
            if (!node || node == ledger)
                return;
            owner = renderer;
            ledger = node;
            ledger.SetParent(page.Root, false);
            PanelSkin.At(ledger, 0, 0, PageContext.Width, PageContext.Height);
            hud["expanded"].SetValue(owner, true);
            refresh.Invoke(owner, null);
        };
        page.Closed += () => {
            if (owner == null)
                return;
            hud["expanded"].SetValue(owner, false);
            if (!ledger)
                return;
            ledger.SetParent((RectTransform)hud["panel"].GetValue(owner), false);
            PanelSkin.At(ledger, 0, 50, PageContext.Width, PageContext.Height);
        };
    }
}

internal static class LegacyRing {
    internal static int CasterLevel;
    internal static Func<AbilityData, bool> Test, TrySpend;
    internal static bool IsCounter(AbilityData a) => Legacy.Active && Test(a);
}
