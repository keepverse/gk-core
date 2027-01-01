namespace FusionRpg.Core.Effects.Atoms;

/// <summary>
/// Source tags written on <c>effect_binding</c> rows by the unique-actor reconcilers
/// (`RpgStore.UniqueActors.cs`) and the actor-title equip path. One vocabulary shared by
/// writers and the Server attribution reader so the two can never drift (Q4/A1).
/// </summary>
public static class AtomBindingSources
{
    public const string UniqueEquip = "unique-equip";
    /// <summary>Item module 4's runtime projection tag (`ApplyEquipProjection`), the production
    /// binding source for a materialized rolled/stock-equipment assignment and its inserts/combos.</summary>
    public const string EquipAssign = "equip-assign";
    public const string CreatureTrait = "creature-trait";
    public const string CreatureMagnitude = "creature-magnitude";
    public const string TitlePrefix = "title:";
    public const string Aura = "aura";
}
