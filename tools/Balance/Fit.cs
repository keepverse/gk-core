namespace Keepverse.Balance;

/// <summary>A straight-line fit of many things at once: what is left when everything else is taken into account.</summary>
sealed class Fit
{
    readonly Dictionary<string, int> _at;
    readonly double[] _value;
    readonly double[,] _spread;

    /// <param name="rows">What was there, by name, and what came of it.</param>
    /// <param name="calm">Pulls what was rarely seen towards nothing, so that luck is not taken for worth.</param>
    public Fit(IReadOnlyList<(IReadOnlyDictionary<string, double> There, double Came)> rows, double calm = 2)
    {
        _at = rows.SelectMany(r => r.There.Keys).Distinct().OrderBy(k => k, StringComparer.Ordinal).Select((k, i) => (k, i)).ToDictionary(x => x.k, x => x.i);
        var p = _at.Count;
        var (normal, right) = (new double[p, p], new double[p]);
        var sparse = rows.Select(r => (There: r.There.Select(x => (At: _at[x.Key], x.Value)).ToArray(), r.Came)).ToArray();
        foreach (var (there, came) in sparse)
            foreach (var (i, a) in there)
            {
                right[i] += a * came;
                foreach (var (j, b) in there) normal[i, j] += a * b;
            }
        for (var i = 0; i < p; i++) normal[i, i] += calm;
        _spread = Inverse(normal);
        _value = Enumerable.Range(0, p).Select(i => Enumerable.Range(0, p).Sum(j => _spread[i, j] * right[j])).ToArray();
        Noise = Math.Sqrt(sparse.Sum(r => Math.Pow(r.Came - r.There.Sum(x => x.Value * _value[x.At]), 2)) / Math.Max(1, rows.Count - p));
        for (var i = 0; i < p; i++) for (var j = 0; j < p; j++) _spread[i, j] *= Noise * Noise;
    }

    /// <summary>What no part explains: the luck of one fight.</summary>
    public double Noise { get; }

    public double this[string name] => _value[_at[name]];
    public bool Has(string name) => _at.ContainsKey(name);

    /// <summary>A weighted sum of parts, and how far off it may be (one standard error).</summary>
    public (double Value, double Error) Of(IReadOnlyCollection<(string Name, double Weight)> sum) => (sum.Sum(x => x.Weight * this[x.Name]),
        Math.Sqrt(Math.Max(0, sum.Sum(a => sum.Sum(b => a.Weight * b.Weight * _spread[_at[a.Name], _at[b.Name]])))));

    static double[,] Inverse(double[,] m)
    {
        var n = m.GetLength(0);
        var (a, x) = ((double[,])m.Clone(), new double[n, n]);
        for (var i = 0; i < n; i++) x[i, i] = 1;
        for (var c = 0; c < n; c++)
        {
            var best = c;
            for (var r = c + 1; r < n; r++) if (Math.Abs(a[r, c]) > Math.Abs(a[best, c])) best = r;
            for (var k = 0; k < n; k++) ((a[c, k], a[best, k]), (x[c, k], x[best, k])) = ((a[best, k], a[c, k]), (x[best, k], x[c, k]));
            var d = a[c, c];
            for (var k = 0; k < n; k++) (a[c, k], x[c, k]) = (a[c, k] / d, x[c, k] / d);
            for (var r = 0; r < n; r++)
                if (r != c && a[r, c] is not 0 and var f)
                    for (var k = 0; k < n; k++) (a[r, k], x[r, k]) = (a[r, k] - f * a[c, k], x[r, k] - f * x[c, k]);
        }
        return x;
    }
}
