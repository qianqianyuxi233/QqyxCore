using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using dnlib.DotNet;
using dnlib.DotNet.Emit;
using QqyxCore;
using QqyxCore.UI;
using QqyxCore.Reactions;
using Kingmaker.Blueprints;
using Kingmaker.UnitLogic.Abilities;
using System.Runtime.Serialization;
using Kingmaker.UnitLogic.Abilities.Blueprints;

internal static class Checks {
    static int passed;
    static void Check(bool ok, string name) {
        if (!ok)
            throw new Exception(name);
        passed++;
    }

    // Desktop CLR cannot JIT Unity's internal calls. Replace those declarations
    // in the test process only. They still throw if code tries to run the engine.
    static Assembly LoadUnity(string path) {
        using var module = ModuleDefMD.Load(path);
        foreach (var m in module.GetTypes().SelectMany(t => t.Methods).Where(m => m.IsInternalCall)) {
            m.ImplAttributes = dnlib.DotNet.MethodImplAttributes.IL;
            m.Body = new CilBody();
            m.Body.Instructions.Add(Instruction.Create(OpCodes.Newobj, module.Import(typeof(NotSupportedException).GetConstructor(Type.EmptyTypes))));
            m.Body.Instructions.Add(Instruction.Create(OpCodes.Throw));
        }
        using var memory = new MemoryStream();
        module.Write(memory);
        return Assembly.Load(memory.ToArray());
    }

    static int Main(string[] args) {
        var root = args[0];
        var managed = Path.Combine(root, "Wrath_Data", "Managed");
        var dirs = new[] { Path.Combine(managed, "UnityModManager"), managed,
            Path.Combine(root, "Mods", "TabletopTweaks-Core") };
        var loaded = new System.Collections.Generic.Dictionary<string, Assembly>();
        AppDomain.CurrentDomain.AssemblyResolve += (_, e) => {
            var path = dirs.Select(d => Path.Combine(d, new AssemblyName(e.Name).Name + ".dll")).FirstOrDefault(File.Exists);
            if (path == null)
                return null;
            lock (loaded) {
                if (!loaded.TryGetValue(path, out var result))
                    loaded[path] = result = Path.GetFileName(path).StartsWith("UnityEngine", StringComparison.Ordinal)
                        ? LoadUnity(path) : Assembly.Load(File.ReadAllBytes(path));
                return result;
            }
        };
        try {
            Run(args.Length > 1 ? args[1] : null, args.Length > 2);
            Console.WriteLine($"{passed} checks passed");
            return 0;
        } catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Run(string legacyPath, bool reverse) {
        var asm = typeof(ReactionApi).Assembly;
        Check(!asm.GetReferencedAssemblies().Any(a => a.Name.Contains("Qqyx3R") ||
            a.Name.Contains("BlueprintCore") || a.Name.Contains("TabletopTweaks")), "standalone references");
        Check(ReactionTriggerRules.AttackFor(true, true) == ReactionTrigger.TargetedAttack, "self priority");
        Check(ReactionTriggerRules.AttackFor(false, true) == ReactionTrigger.AllyTargetedAttack, "ally");
        Check(ReactionTriggerRules.AttackFor(false, false) == ReactionTrigger.None, "no attack");
        Check(ReactionTriggerRules.IsEnemyMagic(AbilityType.Spell, false), "spell");
        Check(ReactionTriggerRules.IsEnemyMagic(AbilityType.SpellLike, false), "SLA");
        Check(ReactionTriggerRules.IsEnemyMagic(AbilityType.Supernatural, false), "supernatural");
        Check(!ReactionTriggerRules.IsEnemyMagic(AbilityType.Spell, true), "item exemption");
        Check(ReactionTriggerRules.EffectiveMask(ReactionTrigger.EnemySpell, ReactionTrigger.TargetedAttack, false) == 0, "mask");
        Check(ReactionTriggerRules.EffectiveMask(ReactionTrigger.EnemySpell, 0, true) == ReactionTrigger.EnemySpell, "fixed");
        var prefs = new ReactionPreferences();
        prefs.SetFixedPrompt("one", false);
        Check(!prefs.IsFixedPromptEnabled("one") && prefs.IsFixedPromptEnabled("two"), "mute group");
        prefs.SetFixedPrompt("one", true);
        Check(prefs.IsFixedPromptEnabled("one"), "unmute");
        Check(ReactionRuntime.DispelBonus(30, 10, 2) == 14, "capped dispel");
        Check(ReactionRuntime.DispelBonus(30, int.MaxValue, 2) == 34, "uncapped dispel");
        Check(ReactionRuntime.DispelDc(17) == 28 && ReactionRuntime.CounterSucceeds(13, 15, 28) &&
            !ReactionRuntime.CounterSucceeds(12, 15, 28), "DC boundary");
        Check(ReactionHud.ShouldDeclineHiddenPrompt(ReactionRuntime.Stage.Prompt) &&
            !ReactionHud.ShouldDeclineHiddenPrompt(ReactionRuntime.Stage.Running), "hide during cast");
        Check(IndependentUiPreferences.OpacityFromTransparency(200) == .25f, "opacity");
        using var a = PanelPages.Register("b", "B", p => { });
        using var b = PanelPages.Register("a", "A", p => { });
        using var c = PanelPages.Register("c", "C", p => { }, -1);
        using var d = PanelPages.Register("d", "D", p => { }, 0, u => false);
        using var e = PanelPages.Register("e", "E", p => { }, 0, u => throw new Exception("bad page"));
        Check(string.Join("", PanelPages.VisibleTo(null).Select(p => p.Id)) == "cab", "sort, visibility, fault isolation");
        bool duplicate = false;
        try { PanelPages.Register("a", "A", p => { }); } catch (ArgumentException) { duplicate = true; }
        Check(duplicate, "duplicate");
        b.Dispose();
        using var b2 = PanelPages.Register("a", "A2", p => { });
        b.Dispose();
        Check(PanelPages.VisibleTo(null)[1].Title == "A2", "stale registration");
        int closed = 0;
        var page = new PageContext("test", null, null, null);
        page.Closed += () => throw new Exception("bad cleanup");
        page.Closed += () => closed++;
        page.Close();
        page.Close();
        Check(closed == 1, "close handlers");
        var immediate = ReactionApi.Immediate(ReactionTrigger.TargetedAttack, true);
        Check(immediate.UsesSwiftDebt && immediate.AllowOnOwnTurn && immediate.FixedTriggers &&
            immediate.Budget == ReactionActionBudget.Invoke, "immediate defaults");
        bool invalid = false;
        try { ReactionApi.Immediate(0); } catch (ArgumentOutOfRangeException) { invalid = true; }
        Check(invalid, "invalid trigger");
        TestRegistrations();
        Console.WriteLine($"Core {asm.GetName().Version}, Harmony {typeof(Harmony).Assembly.GetName().Version}");
        void InstallCore() {
            var core = new Harmony("QqyxCore");
            core.PatchAll(asm);
            Check(core.GetPatchedMethods().Count() >= 20, "Core patch set");
            Console.WriteLine("Core patch targets " + core.GetPatchedMethods().Count());
        }
        if (!reverse)
            InstallCore();
        if (legacyPath == null) {
            Check(!Legacy.Active, "standalone");
            return;
        }
        var old = Assembly.Load(File.ReadAllBytes(legacyPath));
        Console.WriteLine("3R " + old.ManifestModule.ModuleVersionId);
        var h = new Harmony("Qqyx3RExpansion");
        foreach (var type in old.GetTypes().Where(t => t.FullName.StartsWith("Qqyx3RExpansion.Reactions.") ||
                     t.FullName.StartsWith("Qqyx3RExpansion.Psionics.PsionHud") ||
                     t.FullName.StartsWith("Qqyx3RExpansion.Psionics.PsionNative"))) {
            if (type.IsDefined(typeof(HarmonyPatch), false))
                h.CreateClassProcessor(type).Patch();
        }
        Console.WriteLine("3R patch targets " + h.GetPatchedMethods().Count());
        Check(h.GetPatchedMethods().Count() >= 20, "3R patch set");
        if (reverse)
            InstallCore();
        Legacy.Connect(old, false);
        Check(Legacy.Active && !PanelPages.VisibleTo(null).Any(p => p.Id.StartsWith("Qqyx3R")), "hide legacy page until renderer installed");
        var t = old.GetType("Qqyx3RExpansion.Reactions.ReactionAbilityProfile", true);
        var rule = (BlueprintComponent)Activator.CreateInstance(t);
        t.GetField("DazeAfterUse").SetValue(rule, true);
        t.GetField("Budget").SetValue(rule, Enum.ToObject(t.GetField("Budget").FieldType, 2));
        var translated = (ReactionAbilityProfile)AccessTools.Method(typeof(Legacy), "ConvertProfile").Invoke(null, new object[] { rule });
        Check(translated.Budget == ReactionActionBudget.Move && translated.DazeAfterUse &&
            translated.SupportedTriggers == ReactionTriggerRules.Common, "legacy profile translation");
        Check(Harmony.GetAllPatchedMethods().Count(m => Harmony.GetPatchInfo(m).Owners.Contains("QqyxCore.3R")) == 11, "bridge redirects");
        Check(!(bool)t.GetMethod("IsAbilityRestrictionPassed").Invoke(rule, new object[] { null }), "restriction redirect");
        Check(!Legacy.IsPrivate(null), "private turn binding");
        Check(!LegacyRing.IsCounter(null), "ring binding");
        Check(!Counters.IsImmediate(null), "independent counter binding");
        TestRegistrations(rule);
        Check((bool)AccessTools.Method(old.GetType("Qqyx3RExpansion.IndependentUiPreferences"),
            "get_Visible").Invoke(null, null), "share Core visibility");
        var oldHud = old.GetType("Qqyx3RExpansion.Reactions.ReactionHud");
        Check(Harmony.GetPatchInfo(AccessTools.Method(oldHud, "Attach")).Prefixes.Any(x => x.owner == "QqyxCore.3R"), "disable legacy prompt mount");
        Check(Harmony.GetPatchInfo(AccessTools.Method(old.GetType("Qqyx3RExpansion.Psionics.PsionHud"), "Mount")).Postfixes.Any(x => x.owner == "QqyxCore.3R"), "hide old canvas");
        Check(!(bool)AccessTools.Method(oldHud, "get_CanPrompt").Invoke(null, null), "no second prompt");
    }

    static void TestRegistrations(BlueprintComponent old = null) {
        const string shield = "ef768022b0785eb43a18969903c537c4";
        var bp = (BlueprintAbility)FormatterServices.GetUninitializedObject(typeof(BlueprintAbility));
        bp.AssetGuid = BlueprintGuid.Parse(shield);
        var ability = (AbilityData)FormatterServices.GetUninitializedObject(typeof(AbilityData));
        typeof(AbilityData).GetField("Blueprint").SetValue(ability, bp);
        var profile = ReactionApi.Immediate(ReactionTrigger.TargetedAttack);
        var other = ReactionApi.Immediate(ReactionTrigger.EnemySpell);
        using var first = ReactionApi.Register(shield, profile, (_, _, observed) => observed == ReactionTrigger.TargetedAttack);
        Check(ReactionCatalog.Profile(ability) == profile && bp.ComponentsArray.Length == 0, "nonmutating registration");
        var option = new ReactionOption(ability, profile);
        Check(ReactionCatalog.MatchesContext(option, null, null, ReactionTrigger.TargetedAttack), "accept filter");
        Check(!ReactionCatalog.MatchesContext(option, null, null, ReactionTrigger.EnemySpell), "reject filter");
        bool duplicate = false;
        try { ReactionApi.Register(shield.ToUpperInvariant(), other); } catch (ArgumentException) { duplicate = true; }
        Check(duplicate, "duplicate reaction GUID");
        bp.ComponentsArray = new BlueprintComponent[] { other };
        Check(ReactionCatalog.Profile(ability) == other, "intrinsic before runtime");
        if (old != null) {
            bp.ComponentsArray = new[] { old };
            Check(ReactionCatalog.Profile(ability).DazeAfterUse, "legacy before runtime");
        }
        bp.ComponentsArray = Array.Empty<BlueprintComponent>();
        first.Dispose();
        Check(ReactionCatalog.Profile(ability) == null, "remove registration");
        using var second = ReactionApi.Register(shield, other, (_, _, _) => throw new Exception("filter"));
        first.Dispose();
        Check(ReactionCatalog.Profile(ability) == other, "stale handle");
        Check(!ReactionCatalog.MatchesContext(new ReactionOption(ability, other), null, null, ReactionTrigger.EnemySpell), "faulty filter");
        bp.ComponentsArray = new BlueprintComponent[] { new QqyxCounterspellOnly { CasterLevelCap = 21 } };
        Check(Counters.IsImmediate(ability) && Counters.TryGetDispelCap(bp, out int cap) && cap == 21, "custom counter");
    }
}
