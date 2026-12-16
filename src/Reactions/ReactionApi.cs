using Kingmaker.Blueprints;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.Commands.Base;
using TurnBased.Controllers;

namespace QqyxCore.Reactions;

/// <summary>Queries for content mods. Only Core holds and releases the original command.</summary>
public static class ReactionApi {
    public static bool InProgress => ReactionRuntime.Current != null;
    public static UnitCommand PendingCommand => ReactionRuntime.Current?.Original;
    public static UnitEntityData Reactor => ReactionRuntime.Current?.Selected?.Reactor;
    public static bool IsControlTurn(TurnController turn) => ReactionRuntime.IsControlTurn(turn);
    public static bool IsExecuting(AbilityData ability) => ReactionRuntime.IsExecutingSource(ability);
    public static bool HasSwiftDebt(UnitEntityData unit) => unit != null && ImmediateActionDebt.Reserved(unit);
    public static bool CanPrepare(AbilityData ability) => ReactionRuntime.CanPrepare(ability);

    /// <summary>Call from the preparation ability's effect after native payment.</summary>
    public static bool Prepare(AbilityData ability) => ReactionRuntime.Prepare(ability);

    /// <summary>Offer an existing ability as an extra reaction, preserving its ordinary action.
    /// An intrinsic profile on the blueprint always takes precedence. Register on the game thread.</summary>
    public static IDisposable Register(string abilityGuid, ReactionAbilityProfile profile,
        Func<UnitCommand, UnitEntityData, ReactionTrigger, bool> filter = null) {
        if (!Guid.TryParse(abilityGuid, out var value) || value == Guid.Empty)
            throw new ArgumentException("Expected a non-empty ability GUID.", nameof(abilityGuid));
        if (profile == null)
            throw new ArgumentNullException(nameof(profile));
        if (profile.SupportedTriggers == 0 || (profile.SupportedTriggers & ~ReactionTriggerRules.Common) != 0 ||
            profile.Budget != ReactionActionBudget.Invoke || profile.RequiresPreparation)
            throw new ArgumentException("Use a direct cast profile with supported triggers.", nameof(profile));
        var key = new BlueprintGuid(value);
        if (registrations.ContainsKey(key))
            throw new ArgumentException("Already registered: " + abilityGuid, nameof(abilityGuid));
        var registration = new Registration(key, profile, filter);
        registrations.Add(key, registration);
        return registration;
    }

    private sealed record Registration(BlueprintGuid Id, ReactionAbilityProfile Rules,
        Func<UnitCommand, UnitEntityData, ReactionTrigger, bool> Filter) : IDisposable {
        public void Dispose() {
            if (registrations.TryGetValue(Id, out var current) && ReferenceEquals(current, this))
                registrations.Remove(Id);
        }
    }
    private static readonly Dictionary<BlueprintGuid, Registration> registrations = new();
    internal static ReactionAbilityProfile Registered(BlueprintGuid id) =>
        registrations.TryGetValue(id, out var entry) ? entry.Rules : null;
    internal static bool Matches(ReactionOption option, UnitCommand command, UnitEntityData unit, ReactionTrigger trigger) =>
        !registrations.TryGetValue(option.Ability.Blueprint.AssetGuid, out var entry) ||
        !ReferenceEquals(entry.Rules, option.Rules) || entry.Filter == null || entry.Filter(command, unit, trigger);

    /// <summary>A profile for a fixed immediate cast. Add it to a new ability before configuration.</summary>
    public static ReactionAbilityProfile Immediate(ReactionTrigger trigger, bool allowOnOwnTurn = false) {
        if (trigger == ReactionTrigger.None || (trigger & ~ReactionTriggerRules.Common) != 0)
            throw new ArgumentOutOfRangeException(nameof(trigger));
        return new ReactionAbilityProfile {
            FixedTriggers = true,
            SupportedTriggers = trigger,
            AllowOnOwnTurn = allowOnOwnTurn
        };
    }
}

internal static class Counters {
    internal delegate bool ReadCap(BlueprintAbility ability, out int cap);
    internal static ReadCap LegacyCap;
    internal static Func<BlueprintAbility, bool> LegacyVariant;
    internal static Func<AbilityData, bool> LegacyImmediate;

    internal static bool IsImmediate(AbilityData a) =>
        a?.Blueprint?.GetComponent<QqyxCounterspellOnly>() != null && ReactionCatalog.Profile(a) != null ||
        Legacy.Active && LegacyImmediate(a);
    internal static bool IsDispelCounterVariant(BlueprintAbility bp) =>
        bp?.GetComponent<QqyxCounterspellOnly>() != null || Legacy.Active && LegacyVariant(bp);
    internal static bool TryGetDispelCap(BlueprintAbility bp, out int cap) {
        if (bp?.GetComponent<QqyxCounterspellOnly>() is { } rules) {
            cap = Math.Max(0, rules.CasterLevelCap);
            return true;
        }
        cap = 0;
        return Legacy.Active && LegacyCap(bp, out cap);
    }
}
