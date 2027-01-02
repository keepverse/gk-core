namespace Keepverse.Rpg;

/// <summary>What something costs in goods, whoever asks for them.</summary>
public static class Stock
{
    /// <summary>Why it cannot be paid; null when it can.</summary>
    public static string? Short(RpgContent c, RunState run, IReadOnlyDictionary<string, int> price) =>
        price.FirstOrDefault(p => run.Goods.GetValueOrDefault(p.Key) < p.Value) is { Key: { } good } p ? $"Needs {p.Value - run.Goods.GetValueOrDefault(good)} more {c.Goods[good].Name}." : null;

    public static RunState Pays(RunState run, IReadOnlyDictionary<string, int> price) => run with
    {
        Goods = new SortedDictionary<string, int>(run.Goods.Select(g => (g.Key, Value: g.Value - price.GetValueOrDefault(g.Key))).Where(g => g.Value > 0).ToDictionary(g => g.Key, g => g.Value), StringComparer.Ordinal),
    };

    public static IReadOnlyList<RecipeNeed> Needs(RpgContent c, RunState run, IReadOnlyDictionary<string, int> price) => price.Select(p => new RecipeNeed(p.Key, c.Goods[p.Key].Name, p.Value, run.Goods.GetValueOrDefault(p.Key))).ToArray();
}
