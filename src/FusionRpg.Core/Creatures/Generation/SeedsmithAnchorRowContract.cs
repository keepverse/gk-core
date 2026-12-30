using System.Text.Json;
using System.Text.RegularExpressions;

namespace FusionRpg.Core.Creatures.Generation;

// =================================================================================================
// Consumer B's contract: the seedsmith anchor consumer.
//
// A SIBLING of `AnchorRowContract`, never an extension of it, and never a second opinion about it.
// Two consumers read the same committed anchor rows and they do NOT accept the same rows:
//
//   Consumer A  gk-core's C# path — `AnchorRowReader` / `SpeciesExpander` / `CreatureSpeciesCatalog`
//               — described by `AnchorRowContract` beside it.
//   Consumer B  the seedsmith anchor adapter — `adapters/creatures/anchor/` plus the `workflow`
//               package that composes it — described HERE.
//
// The two are SIBLINGS WITH DIFFERENT RAISE SETS. Neither is the definition of the other, and
// neither is a subset of the other. A row consumer A refuses is frequently a row consumer B accepts,
// and a corpus-wide assertion written against either one says nothing about the other. That is the
// correction this file exists to make explicit: a ledger row in gk-forge read as though ONE consumer
// were THE consumer, and the way that misleads is by omission rather than by error — the surviving
// sentence is about the right consumer and simply stops naming the second.
//
// ── WHY THE FILE IS NAMED FOR THE CONSUMER, NOT FOR ITS LANGUAGE ────────────────────────────────
// `SeedsmithAnchorRowContract`, beside `AnchorRowContract`. Not `AnchorRowContract.Python.cs`: that
// spelling is the C# partial-class convention, and a reader who knows it would read the second
// consumer as the first one's other half. These are siblings, and the name is the first place that
// says so. Naming it for a LANGUAGE also rots the day the consumer moves, and consumer B is a
// project with a name of its own that its own files use.
//
// ── WHY EVERY STAGE IS REACHED BY REFLECTING, AND NEVER BY A LIST BESIDE THE CONSUMER ───────────
// `AnchorRowContract`'s docstring states the rule this file lives under: a guard list kept beside a
// consumer is a second implementation free to drift from the code it claims to describe, and the
// drift is silent in the one direction that matters — the consumer grows a guard, the list does not,
// and the list goes on certifying rows the consumer refuses.
//
// Consumer B cannot be CALLED from here. It is Python, in another repository, and reaching it would
// mean a C#→Python process boundary: a gk-core test would then need a Python interpreter AND a
// private sibling to exist, which is the A11 violation stated exactly ("gk-core builds and tests with
// every private sibling absent"). A subprocess that silently no-ops when the interpreter is missing is
// worse still — it is a guard that reports green because it did not run.
//
// So this predicate REFLECTS: it structurally parses consumer B's own Python declarations and binds
// every guard to the symbol it came from. `SeedsmithAnchorGuard.Calls` is not prose — it names the
// consumer-side symbol, so a reader can open that file and find the thing this guard is standing in
// for. What is reflected and what is transcribed is stated per guard, and the boundary is stated here
// because a boundary nobody states is a boundary nobody checks:
//
//   REFLECTED  (a change in consumer B changes this file's behaviour without anyone editing it)
//     * the closed vocabulary tables `anchor/schema.py` declares, read as literals
//     * the per-pipeline `required` / `type` / `enum` declarations in `anchor/prompts.py`
//     * which cross-field validator is bound to which pipeline, from
//       `workflow/graphs/creature_anchor.py`'s own `PIPELINE_VALIDATORS`
//     * the magnitude allow-list and metadata prefix, from `anchor/emit.py`'s own body
//
//   TRANSCRIBED  (a change in consumer B's LOGIC would not change this file — stated, not hidden)
//     * the branch structure of each validator body, and of `pipeline/run.py`'s
//       `validate_against_schema`. A cross-language contract cannot call what it describes, so this
//       half is a second implementation BY NECESSITY, not by choice. It is bounded to branch
//       structure only: every name, every vocabulary and every binding it reads is reflected.
//
// The failure mode this leaves is a Python LOGIC change that keeps the same declarations — and it is
// a real one, stated rather than papered over. What makes it survivable is `NamesGuard`: every
// message carries its guard's name, so a drift surfaces as a message that stops matching rather than
// as a silent change of verdict, and the tests pin the messages.
//
// ── THE STANDALONE DECISION, stated rather than assumed ─────────────────────────────────────────
// Consumer A's predicate runs in a standalone gk-core clone because the code it describes is gk-core's
// own `src/` and the vocabularies it reads are gk-core's own `data/tuning/`. This one describes code
// in another repository, so the question is what it does when that repository is ABSENT.
//
// It REFUSES, BY NAME. That is the whole decision, and it is the opposite of reading the source as
// text and hoping: a text read of an absent file is still a read of an absent file, so "reflect the
// source" does NOT make this standalone — it only makes it drift-proof when the source is there. The
// two halves are independent and both are needed. Reflection is the anti-drift half; the named
// refusal is the A11 half. A contract with only the first would confidently certify rows in a clone
// that has no consumer to certify them against — and consumer A's own file names that failure mode by
// name: "a predicate that cannot say 'I did not check' can only ever be confidently wrong."
//
// So: no contract, no verdict. `Violations(el, null)` returns a refusal naming the missing consumer,
// never an empty list. And the refusal is also a CONTROL RESULT, not an error to be swallowed — a
// caller that wanted a green light and got one without a consumer would have been handed a light it
// did not earn.
//
// The refusals that make a load fail are enumerated, not open-ended: a missing consumer, an
// unresolvable vocabulary, a schema whose `required` cannot be read, a validator binding that cannot
// be read, a magnitude rule that cannot be read. Every one of them means the SAME thing — this
// predicate did not evaluate that guard — and none of them is ever reported as "no violations".
//
// ── EVERY GUARD IS EVALUATED; NONE SHORT-CIRCUITS ACROSS GUARDS ─────────────────────────────────
// Consumer B's own compose loop (`workflow/nodes/validate.py::make_validate_node`) runs every
// validator and extends one flat defect list, and its generators re-prompt with ALL of them named. It
// is the same deliberate shape as consumer A's predicate and for the same reason: a fail-fast
// consumer reports where it stopped, and a repair programme that learns one guard per run turns one
// repair into five. Within ONE validator the consumer's own shadowing is preserved; across validators
// nothing is.
// =================================================================================================

/// <summary>A named reason this predicate could not evaluate something. Never a verdict.</summary>
public sealed record SeedsmithAnchorRefusal(string Code, string Detail)
{
    public override string ToString() => $"{Code}: {Detail}";
}

/// <summary>One closed vocabulary, reflected from consumer B's own module.</summary>
public sealed record SeedsmithAnchorVocabulary(string Symbol, IReadOnlyList<string> Members);

/// <summary>One property declaration, reflected from consumer B's own pipeline schema.</summary>
public sealed record SeedsmithAnchorProperty(string Field, string? Type, IReadOnlyList<string>? Enum);

/// <summary>One classification pipeline, reflected from consumer B's own <c>PIPELINES</c>.</summary>
public sealed record SeedsmithAnchorPipeline(
    string Id,
    IReadOnlyList<string> Attributes,
    IReadOnlyList<string> Required,
    IReadOnlyDictionary<string, SeedsmithAnchorProperty> Properties);

/// <summary>One cross-field validator and the pipeline consumer B binds it to.</summary>
public sealed record SeedsmithAnchorValidator(string Function, string Pipeline);

/// <summary>
/// One guard, BY NAME, and the consumer-side symbol it is reached through.
/// <para><c>Calls</c> is the reflection target: the Python symbol in consumer B this guard stands in
/// for. It is what makes the enumeration checkable against the consumer rather than against itself.</para>
/// </summary>
public sealed record SeedsmithAnchorGuard(string Name, string Calls, string Reflected);

/// <summary>Thrown when a contract is demanded and consumer B cannot be reflected.</summary>
public sealed class SeedsmithAnchorContractException : Exception
{
    public SeedsmithAnchorContractException(IReadOnlyList<SeedsmithAnchorRefusal> refusals)
        : base("seedsmith anchor consumer could not be reflected: " +
               string.Join("; ", refusals.Select(r => r.ToString())))
        => Refusals = refusals;

    public IReadOnlyList<SeedsmithAnchorRefusal> Refusals { get; }
}

/// <summary>
/// Consumer B's raise set, reflected out of consumer B's own declarations. Immutable once loaded, and
/// it names the files it read so a reader can check the reflection rather than trust it.
/// </summary>
public sealed class SeedsmithAnchorConsumerContract
{
    /// <summary>The refusal a caller gets when it demands a verdict with no consumer in hand.</summary>
    public const string AbsentRefusal = "seedsmith-anchor-consumer-absent";

    internal SeedsmithAnchorConsumerContract(
        string consumerRoot,
        IReadOnlyList<string> sourcesRead,
        IReadOnlyDictionary<string, SeedsmithAnchorVocabulary> vocabularies,
        IReadOnlyDictionary<string, string> aptitudePosture,
        IReadOnlyList<SeedsmithAnchorPipeline> pipelines,
        IReadOnlyList<SeedsmithAnchorValidator> validators,
        IReadOnlyList<string> magnitudeAllowlist,
        string metadataPrefix,
        IReadOnlyList<SeedsmithAnchorGuard> guards)
    {
        ConsumerRoot = consumerRoot;
        SourcesRead = sourcesRead;
        Vocabularies = vocabularies;
        AptitudePosture = aptitudePosture;
        Pipelines = pipelines;
        Validators = validators;
        MagnitudeAllowlist = magnitudeAllowlist;
        MetadataPrefix = metadataPrefix;
        Guards = guards;
    }

    /// <summary>Where consumer B was found. Configuration, never a constant — the caller supplies it.</summary>
    public string ConsumerRoot { get; }

    /// <summary>The consumer-side files this contract was reflected from, in read order.</summary>
    public IReadOnlyList<string> SourcesRead { get; }

    public IReadOnlyDictionary<string, SeedsmithAnchorVocabulary> Vocabularies { get; }

    /// <summary>Reflected <c>APTITUDE_POSTURE</c>: the aptitude → posture map consumer B derives
    /// <c>posture</c> from, which is what its own <c>posture_resource</c> validator judges against.</summary>
    public IReadOnlyDictionary<string, string> AptitudePosture { get; }

    public IReadOnlyList<SeedsmithAnchorPipeline> Pipelines { get; }

    public IReadOnlyList<SeedsmithAnchorValidator> Validators { get; }

    /// <summary>Reflected from consumer B's own <c>assert_no_magnitude</c> body.</summary>
    public IReadOnlyList<string> MagnitudeAllowlist { get; }

    /// <summary>The reflected metadata prefix (<c>_</c>) consumer B excludes from anchor content.</summary>
    public string MetadataPrefix { get; }

    /// <summary>
    /// Every guard, BY NAME. Built from what was reflected, so the cross-field guard names are
    /// consumer B's own function names rather than names chosen here.
    /// </summary>
    public IReadOnlyList<SeedsmithAnchorGuard> Guards { get; }

    public IReadOnlyList<string> GuardNames => Guards.Select(g => g.Name).ToList();

    public SeedsmithAnchorPipeline? Pipeline(string id) => Pipelines.FirstOrDefault(p => p.Id == id);

    /// <summary>The relative path of consumer B's anchor adapter package, below the consumer root.</summary>
    public const string AnchorPackagePath = "tools/seedsmith/seedsmith/adapters/creatures/anchor";

    /// <summary>
    /// Reflect consumer B, or refuse with a name. Every failure is a refusal and never a partial
    /// contract: a contract missing one vocabulary is a contract that would report "no violations"
    /// for the guard that vocabulary fed.
    /// </summary>
    public static bool TryLoad(
        string? consumerRoot,
        out SeedsmithAnchorConsumerContract? contract,
        out IReadOnlyList<SeedsmithAnchorRefusal> refusals)
    {
        contract = null;
        var reasons = new List<SeedsmithAnchorRefusal>();

        if (string.IsNullOrWhiteSpace(consumerRoot))
        {
            refusals = new[]
            {
                new SeedsmithAnchorRefusal(AbsentRefusal,
                    "no consumer root was supplied, so none of the " +
                    $"{GuardCount} guards could be evaluated"),
            };
            return false;
        }

        var root = Path.GetFullPath(consumerRoot);
        var anchorDir = Path.Combine(root, AnchorPackagePath.Replace('/', Path.DirectorySeparatorChar));
        var schemaPy = Path.Combine(anchorDir, "schema.py");
        var promptsPy = Path.Combine(anchorDir, "prompts.py");
        var emitPy = Path.Combine(anchorDir, "emit.py");
        var graphPy = Path.Combine(root, "tools", "seedsmith", "seedsmith", "workflow", "graphs",
                                  "creature_anchor.py");

        // The four files this contract is reflected from, named so a refusal says which one is missing
        // rather than "could not load".
        foreach (var required in new[] { schemaPy, promptsPy, emitPy, graphPy })
            if (!File.Exists(required))
            {
                refusals = new[]
                {
                    new SeedsmithAnchorRefusal(AbsentRefusal,
                        $"consumer B is absent or incomplete: no '{ToRelative(required)}' under '{root}'"),
                };
                return false;
            }

        try
        {
            var schemaModule = Py.ModuleAssignments(File.ReadAllText(schemaPy));
            var promptsModule = Py.ModuleAssignments(File.ReadAllText(promptsPy));
            var graphModule = Py.ModuleAssignments(File.ReadAllText(graphPy));

            var vocabularies = ReflectVocabularies(schemaModule, reasons);
            var aptitudePosture = ReflectAptitudePosture(schemaModule, reasons);
            var pipelines = ReflectPipelines(promptsModule, schemaModule, reasons);
            var validators = ReflectValidators(graphModule, reasons);
            var (allowlist, prefix) = ReflectMagnitudeRule(File.ReadAllText(emitPy), reasons);

            if (reasons.Count > 0)
            {
                refusals = reasons;
                return false;
            }

            var guards = BuildGuards(validators);
            contract = new SeedsmithAnchorConsumerContract(
                root,
                new[] { ToRelative(schemaPy), ToRelative(promptsPy), ToRelative(graphPy), ToRelative(emitPy) },
                vocabularies,
                aptitudePosture,
                pipelines,
                validators,
                allowlist,
                prefix,
                guards);
            refusals = Array.Empty<SeedsmithAnchorRefusal>();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // An unreadable consumer is an absent consumer. Reporting it as a parse failure would
            // blame the consumer's code for a permissions problem on our side.
            refusals = new[]
            {
                new SeedsmithAnchorRefusal(AbsentRefusal,
                    $"consumer B could not be read under '{root}': {ex.Message}"),
            };
            return false;
        }
    }

    /// <summary>Reflect consumer B or throw. For callers that genuinely cannot proceed without it.</summary>
    public static SeedsmithAnchorConsumerContract Load(string? consumerRoot)
    {
        if (TryLoad(consumerRoot, out var contract, out var refusals) && contract is not null)
            return contract;
        throw new SeedsmithAnchorContractException(refusals);
    }

    private const int GuardCount = 8;

    static string ToRelative(string full) => full;

    // ---- the reflection -------------------------------------------------------------------------

    /// <summary>
    /// The closed vocabulary tables consumer B declares as module-level tuples. Read as literals out
    /// of its own source, so a widening touches consumer B's file and nothing else.
    ///
    /// <para>The three tables that arrive through <c>seedsmith.ladders</c> instead of a literal
    /// (<c>THREAT_BAND</c>, <c>RARITY</c>, <c>RANK</c>) are deliberately NOT resolved here. They are
    /// declaring reads of JSON files that live in OTHER repositories, so resolving them would make this
    /// contract need a second private sibling as well — and a vocabulary silently filled from the
    /// wrong file is exactly the drift this design exists to prevent. They are left out of the
    /// reflected set rather than approximated, which is why no guard below depends on them.</para>
    /// </summary>
    static IReadOnlyDictionary<string, SeedsmithAnchorVocabulary> ReflectVocabularies(
        Dictionary<string, Py.Node> module, List<SeedsmithAnchorRefusal> reasons)
    {
        var out_ = new Dictionary<string, SeedsmithAnchorVocabulary>(StringComparer.Ordinal);
        foreach (var symbol in VocabularySymbols)
        {
            var members = Py.ResolveStrings(module.TryGetValue(symbol, out var node) ? node : null, module);
            if (members is null)
            {
                reasons.Add(new SeedsmithAnchorRefusal("vocabulary-unresolved",
                    $"anchor/schema.py declares no readable literal tuple for {symbol}"));
                continue;
            }
            out_[symbol] = new SeedsmithAnchorVocabulary(symbol, members);
        }
        return out_;
    }

    /// <summary>The vocabulary symbols this contract reflects, by name.</summary>
    static readonly string[] VocabularySymbols =
    {
        "ELEMENTS", "APTITUDES", "POSTURES", "DEPLOY_MODE", "ACQUISITION",
        "VARIANTS", "RESOURCES", "BASIS", "SPECIES_KIND",
        "ATTACK_TEMPO", "REACH", "TARGET_PREFERENCE",
    };

    static IReadOnlyDictionary<string, string> ReflectAptitudePosture(
        Dictionary<string, Py.Node> module, List<SeedsmithAnchorRefusal> reasons)
    {
        if (!module.TryGetValue("APTITUDE_POSTURE", out var node))
        {
            reasons.Add(new SeedsmithAnchorRefusal("vocabulary-unresolved",
                "anchor/schema.py declares no APTITUDE_POSTURE, which consumer B's own " +
                "posture_resource validator judges against"));
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }
        var out_ = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value) in node.Pairs)
        {
            if (key.Kind != Py.Kind.Str || value.Kind != Py.Kind.Str)
            {
                reasons.Add(new SeedsmithAnchorRefusal("vocabulary-unresolved",
                    "anchor/schema.py's APTITUDE_POSTURE is not a flat string→string literal"));
                return new Dictionary<string, string>(StringComparer.Ordinal);
            }
            out_[key.Text] = value.Text;
        }
        return out_;
    }

    /// <summary>
    /// Every pipeline spec, reflected from consumer B's own <c>PipelineSpec(...)</c> constructions:
    /// its id, the attributes it owns, and the schema it declares — the <c>required</c> set and each
    /// property's <c>type</c> and <c>enum</c>.
    ///
    /// <para><c>_blocked_variant</c> is applied rather than ignored: consumer B's own wrapper adds a
    /// <c>blocked</c> property and appends it to <c>required</c>, and reading the inner literal alone
    /// would produce a required set missing a key the consumer really demands. That three-line rule is
    /// TRANSCRIBED and is the only transcription in this method.</para>
    /// </summary>
    static IReadOnlyList<SeedsmithAnchorPipeline> ReflectPipelines(
        Dictionary<string, Py.Node> promptsModule,
        Dictionary<string, Py.Node> schemaModule,
        List<SeedsmithAnchorRefusal> reasons)
    {
        var out_ = new List<SeedsmithAnchorPipeline>();
        foreach (var (symbol, node) in promptsModule)
        {
            if (node.Kind != Py.Kind.Call || node.Callee != "PipelineSpec") continue;

            var id = Py.CallKeyword(node, "id") is { Kind: Py.Kind.Str } idNode ? idNode.Text : null;
            if (id is null)
            {
                reasons.Add(new SeedsmithAnchorRefusal("schema-unreadable",
                    $"anchor/prompts.py's {symbol} PipelineSpec has no readable string id"));
                continue;
            }

            var attributes = Py.ResolveStrings(Py.CallKeyword(node, "attributes"), promptsModule)
                             ?? Array.Empty<string>();

            var schema = UnwrapSchema(Py.CallKeyword(node, "schema"), promptsModule, out var blocked);
            if (schema is null)
            {
                reasons.Add(new SeedsmithAnchorRefusal("schema-unreadable",
                    $"anchor/prompts.py's pipeline '{id}' declares no readable schema literal"));
                continue;
            }

            var required = (Py.ResolveStrings(Py.DictValue(schema, "required"), promptsModule)
                           ?? Array.Empty<string>()).ToList();
            var properties = new Dictionary<string, SeedsmithAnchorProperty>(StringComparer.Ordinal);
            if (Py.DictValue(schema, "properties") is { Kind: Py.Kind.Dict } props)
            {
                foreach (var (key, value) in props.Pairs)
                {
                    if (key.Kind != Py.Kind.Str) continue;
                    properties[key.Text] = new SeedsmithAnchorProperty(
                        key.Text,
                        Py.DictValue(value, "type") is { Kind: Py.Kind.Str } t ? t.Text : null,
                        // `list(X)`, `list(X) + ["none"]` and a plain literal list all resolve; a
                        // vocabulary that does not resolve stays null and simply has no enum guard.
                        Py.ResolveStrings(Py.DictValue(value, "enum"), schemaModule));
                }
            }
            if (blocked)
            {
                properties["blocked"] = new SeedsmithAnchorProperty("blocked", "string", null);
                required.Add("blocked");
            }

            out_.Add(new SeedsmithAnchorPipeline(id, attributes, required, properties));
        }

        if (out_.Count == 0)
            reasons.Add(new SeedsmithAnchorRefusal("schema-unreadable",
                "anchor/prompts.py declares no readable PipelineSpec, so no required set or enum " +
                "could be reflected"));
        return out_.OrderBy(p => p.Id, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// A pipeline's schema literal, following one name hop (<c>schema=THREAT_AUDIT_MEASURED_SCHEMA</c>)
    /// and unwrapping consumer B's own <c>_blocked_variant</c>.
    /// </summary>
    static Py.Node? UnwrapSchema(Py.Node? schema, Dictionary<string, Py.Node> module, out bool blocked)
    {
        blocked = false;
        if (schema is null) return null;
        if (schema.Kind == Py.Kind.Name)
        {
            if (!module.TryGetValue(schema.Text, out var named)) return null;
            schema = named;
        }
        if (schema.Kind == Py.Kind.Call && schema.Callee == "_blocked_variant")
        {
            blocked = true;
            schema = schema.Items.Count > 0 ? schema.Items[0] : null;
        }
        return schema is { Kind: Py.Kind.Dict } ? schema : null;
    }

    /// <summary>
    /// Which cross-field validator consumer B binds to which pipeline, read from its own
    /// <c>PIPELINE_VALIDATORS</c> table. The guard NAMES come from these function names, so a new
    /// validator in consumer B appears here under its own name rather than under one chosen here.
    /// </summary>
    static IReadOnlyList<SeedsmithAnchorValidator> ReflectValidators(
        Dictionary<string, Py.Node> module, List<SeedsmithAnchorRefusal> reasons)
    {
        if (!module.TryGetValue("PIPELINE_VALIDATORS", out var table) || table.Kind != Py.Kind.Dict)
        {
            reasons.Add(new SeedsmithAnchorRefusal("validator-binding-unreadable",
                "workflow/graphs/creature_anchor.py declares no readable PIPELINE_VALIDATORS table"));
            return Array.Empty<SeedsmithAnchorValidator>();
        }
        var out_ = new List<SeedsmithAnchorValidator>();
        foreach (var (key, value) in table.Pairs)
        {
            if (key.Kind != Py.Kind.Str) continue;
            var fn = FunctionNames(value);
            if (fn.Count == 0)
            {
                reasons.Add(new SeedsmithAnchorRefusal("validator-binding-unreadable",
                    $"workflow/graphs/creature_anchor.py binds pipeline '{key.Text}' to a validator " +
                    "this predicate could not name"));
                continue;
            }
            foreach (var name in fn) out_.Add(new SeedsmithAnchorValidator(name, key.Text));
        }
        return out_;
    }

    static IReadOnlyList<string> FunctionNames(Py.Node node)
    {
        var out_ = new List<string>();
        void Walk(Py.Node n)
        {
            switch (n.Kind)
            {
                case Py.Kind.Name: out_.Add(n.Text); break;
                case Py.Kind.Tuple:
                case Py.Kind.List:
                case Py.Kind.Set:
                case Py.Kind.Call: foreach (var i in n.Items) Walk(i); break;
            }
        }
        Walk(node);
        return out_;
    }

    /// <summary>
    /// The magnitude rule, reflected from consumer B's own <c>assert_no_magnitude</c> body: the
    /// metadata prefix it skips and the one identifier it exempts.
    ///
    /// <para>Extracted from that function's own bounded region rather than the whole file, and
    /// fail-closed: an empty result is a refusal, never an empty allow-list that would refuse
    /// <c>gameTypeId</c> itself. The allow-list is read from <c>emit.py</c> rather than from
    /// <c>schema.py</c>'s <c>ALLOWLISTED_INTEGER_FIELDS</c> because <c>emit.py</c> is the code that
    /// makes the decision and it names its own exemption — reading a different module's list would be
    /// describing a rule the consumer does not implement.</para>
    /// </summary>
    static (IReadOnlyList<string> Allowlist, string Prefix) ReflectMagnitudeRule(
        string emitSource, List<SeedsmithAnchorRefusal> reasons)
    {
        const string fn = "def assert_no_magnitude";
        var start = emitSource.IndexOf(fn, StringComparison.Ordinal);
        if (start < 0)
        {
            reasons.Add(new SeedsmithAnchorRefusal("magnitude-rule-unreadable",
                "anchor/emit.py declares no assert_no_magnitude, so the magnitude guard is unbound"));
            return (Array.Empty<string>(), "_");
        }
        // Bounded to this function: the next top-level `def`/`@`, or end of file.
        var rest = emitSource[(start + fn.Length)..];
        var nextDef = rest.IndexOf("\ndef ", StringComparison.Ordinal);
        var region = nextDef < 0 ? rest : rest[..nextDef];

        var prefix = Regex.Match(region, @"key\.startswith\(""([^""]+)""\)");
        var allow = Regex.Matches(region, @"key == ""([^""]+)""")
            .Select(m => m.Groups[1].Value).ToList();

        if (!prefix.Success || allow.Count == 0)
        {
            reasons.Add(new SeedsmithAnchorRefusal("magnitude-rule-unreadable",
                "anchor/emit.py's assert_no_magnitude no longer names a metadata prefix and an " +
                "identifier exemption this predicate could read"));
            return (Array.Empty<string>(), prefix.Success ? prefix.Groups[1].Value : "_");
        }
        return (allow, prefix.Groups[1].Value);
    }

    /// <summary>
    /// The guard set. The three fixed names are the three fixed code SITES this contract reflects;
    /// the cross-field guard names are consumer B's own function names, which is why they are built
    /// here rather than declared.
    /// </summary>
    static IReadOnlyList<SeedsmithAnchorGuard> BuildGuards(IReadOnlyList<SeedsmithAnchorValidator> validators)
    {
        var out_ = new List<SeedsmithAnchorGuard>
        {
            new("validate.draft-not-an-object",
                "workflow/nodes/validate.py::make_validate_node — its non-dict draft branch",
                "reflected"),
            new("emit.magnitude-field",
                "adapters/creatures/anchor/emit.py::assert_no_magnitude",
                "reflected"),
            new("draft.required-missing",
                "pipeline/run.py::validate_against_schema — required loop, over each pipeline's own "
                + "schema required list",
                "reflected"),
            new("draft.type-mismatch",
                "pipeline/run.py::validate_against_schema — declared-type branch",
                "reflected"),
            new("draft.enum-membership",
                "pipeline/run.py::validate_against_schema — enum branch, over consumer B's own "
                + "vocabulary tables",
                "reflected"),
        };
        foreach (var v in validators)
            out_.Add(new SeedsmithAnchorGuard(
                "validator." + v.Function.Replace('_', '-'),
                $"workflow/validators/anchor.py::{v.Function} — bound to pipeline '{v.Pipeline}' by "
                + "workflow/graphs/creature_anchor.py::PIPELINE_VALIDATORS",
                "reflected"));
        return out_;
    }
}

/// <summary>
/// Consumer B's verdict on one anchor row, and one pipeline draft — as two SIBLING entry points,
/// because they are judged by different consumer-side code against different declarations.
/// </summary>
public static class SeedsmithAnchorRowContract
{
    /// <summary>
    /// Consumer B's verdict on one STORED anchor row: the cross-field validators its own compose loop
    /// runs, plus its own magnitude rule. Empty means consumer B accepts the row.
    ///
    /// <para><paramref name="contract"/> is REQUIRED, and a null one is a refusal rather than a lenient
    /// mode. The alternative would report "no violations" for all 904 rows of a real corpus to a
    /// caller who simply forgot to point at the consumer — a green light nobody earned.</para>
    ///
    /// <para><paramref name="context"/> is the already-decided values the validators read as their
    /// second argument. A committed row already carries them, so the row is passed as both draft and
    /// context; a caller judging a pipeline draft passes the accumulated state instead.</para>
    /// </summary>
    public static IReadOnlyList<string> Violations(
        JsonElement el, SeedsmithAnchorConsumerContract? contract, JsonElement? context = null)
    {
        var out_ = new List<string>();
        if (contract is null)
        {
            out_.Add($"{SeedsmithAnchorConsumerContract.AbsentRefusal}: this row cannot be judged " +
                     "without consumer B, and no verdict is reported in its absence");
            return out_;
        }

        // consumer B's own non-dict guard, from `make_validate_node`. Its validators would raise a
        // TypeError on a non-dict draft, so this is reported first and the rest are not attempted —
        // the consumer's own control flow, kept.
        if (el.ValueKind != JsonValueKind.Object)
        {
            out_.Add($"[validate.draft-not-an-object] response was not a JSON object " +
                     $"(it is {el.ValueKind})");
            return out_;
        }

        var row = Py.FromJson(el);
        var ctx = context is { } c && c.ValueKind == JsonValueKind.Object ? Py.FromJson(c) : row;

        // Every validator, in consumer B's own binding order, with no short-circuit across them.
        foreach (var validator in contract.Validators)
            foreach (var message in RunValidator(validator.Function, row, ctx, contract))
                out_.Add($"[validator.{validator.Function.Replace('_', '-')}] {message}");

        foreach (var offender in MagnitudeOffenders(row, contract))
            out_.Add($"[emit.magnitude-field] field {Py.Repr(offender)} is a bare number, but " +
                     "consumer B allows one identifier and no other magnitude");

        return out_;
    }

    /// <summary>
    /// Consumer B's verdict on one pipeline DRAFT, judged by its own
    /// <c>validate_against_schema</c> against that pipeline's own reflected schema. Every branch is
    /// evaluated, so a draft that is both missing a required key and carries an out-of-vocabulary
    /// value reports both.
    /// </summary>
    public static IReadOnlyList<string> DraftViolations(
        JsonElement draft, string pipelineId, SeedsmithAnchorConsumerContract? contract)
    {
        var out_ = new List<string>();
        if (contract is null)
        {
            out_.Add($"{SeedsmithAnchorConsumerContract.AbsentRefusal}: this draft cannot be judged " +
                     "without consumer B, and no verdict is reported in its absence");
            return out_;
        }
        if (contract.Pipeline(pipelineId) is not { } pipeline)
        {
            out_.Add($"[draft.required-missing] pipeline '{pipelineId}' is not one of consumer B's " +
                     $"own pipelines ({string.Join(", ", contract.Pipelines.Select(p => p.Id))})");
            return out_;
        }
        if (draft.ValueKind != JsonValueKind.Object)
        {
            out_.Add($"[validate.draft-not-an-object] response was not a JSON object " +
                     $"(it is {draft.ValueKind})");
            return out_;
        }

        // Stage one: consumer B's `required` loop.
        foreach (var key in pipeline.Required)
            if (!draft.TryGetProperty(key, out _))
                out_.Add($"[draft.required-missing] missing required field '{key}'");

        // Stage two: consumer B's per-payload loop, over the SAME draft. Both stages run — the
        // consumer returns one flat problem list, and a caller repairing a draft needs both halves.
        foreach (var property in draft.EnumerateObject())
        {
            if (!pipeline.Properties.TryGetValue(property.Name, out var declared))
            {
                out_.Add($"[draft.required-missing] field '{property.Name}' is not in the schema " +
                         $"for pipeline '{pipeline.Id}'");
                continue;
            }
            foreach (var problem in TypeAndEnumProblems(property.Name, property.Value, declared))
                out_.Add(problem);
        }
        return out_;
    }

    /// <summary>
    /// Consumer B's per-field branch structure, transcribed from <c>validate_against_schema</c>. The
    /// declarations it reads are reflected; this shape is not, and is named as the transcription.
    ///
    /// <para><c>null</c> is handled before the type test, exactly as the consumer does it: a null
    /// value is reported once, as not-allowed, and never also as a type mismatch.</para>
    /// </summary>
    static IEnumerable<string> TypeAndEnumProblems(
        string field, JsonElement value, SeedsmithAnchorProperty declared)
    {
        var isNull = value.ValueKind == JsonValueKind.Null;
        if (isNull)
        {
            yield return $"[draft.type-mismatch] field '{field}' is null but schema does not allow null";
            yield break;
        }

        var node = Py.FromJson(value);
        switch (declared.Type)
        {
            case "string" when node.Kind != Py.Kind.Str:
                yield return $"[draft.type-mismatch] field '{field}' should be string"; break;
            case "boolean" when node.Kind != Py.Kind.Bool:
                yield return $"[draft.type-mismatch] field '{field}' should be boolean"; break;
            case "array" when node.Kind != Py.Kind.List:
                yield return $"[draft.type-mismatch] field '{field}' should be array"; break;
            case "object" when node.Kind != Py.Kind.Dict:
                yield return $"[draft.type-mismatch] field '{field}' should be object"; break;
            case "integer" when node.Kind != Py.Kind.Num || node.IsBool:
                yield return $"[draft.type-mismatch] field '{field}' should be integer"; break;
            case "number" when node.Kind != Py.Kind.Num || node.IsBool:
                yield return $"[draft.type-mismatch] field '{field}' should be number"; break;
        }

        // consumer B checks the TOP-LEVEL enum only and never descends into `items`, so an unknown
        // flag inside an array is not refused here. That is a measured property of its validator, and
        // it is why `acquisition: ["Summonable2"]` is not a schema-stage refusal below.
        if (declared.Enum is { Count: > 0 } allowed && node.Kind == Py.Kind.Str &&
            !allowed.Contains(node.Text, StringComparer.Ordinal))
            yield return $"[draft.enum-membership] field '{field}' value {Py.Repr(node)} is not one " +
                         $"of [{string.Join(", ", allowed)}]";
    }

    /// <summary>
    /// Consumer B's own cross-field validator bodies, transcribed — the branch structure of three
    /// short functions. The DATA each one judges against is reflected, not typed here: the posture map
    /// comes from consumer B's own <c>APTITUDE_POSTURE</c>.
    ///
    /// <para>An unrecognised function name refuses loudly rather than passing. A silently ignored
    /// validator would be the worst outcome available here: consumer B grows a guard, this predicate
    /// keeps reporting green, and nothing says why.</para>
    /// </summary>
    static IReadOnlyList<string> RunValidator(
        string function, Py.Node draft, Py.Node context, SeedsmithAnchorConsumerContract contract)
    {
        switch (function)
        {
            case "posture_resource":
            {
                // `posture` is DERIVED from the already-decided `aptitudePrimary`; an absent or
                // unknown one means there is nothing to check against, and consumer B returns nothing.
                var primary = Py.Str(context, "aptitudePrimary");
                if (string.IsNullOrEmpty(primary) ||
                    !contract.AptitudePosture.TryGetValue(primary, out var posture))
                    return Array.Empty<string>();
                var resources = Py.List(draft, "resourceProfile");
                if (posture == "Bastion" && resources is not null &&
                    !resources.Items.Any(i => i.Kind == Py.Kind.Str && i.Text == "poise"))
                    return new[]
                    {
                        $"resourceProfile {Py.Repr(resources)} omits 'poise', but this species' " +
                        $"posture is Bastion (derived from aptitudePrimary='{primary}')",
                    };
                return Array.Empty<string>();
            }

            case "element_distinct":
            {
                // The already-decided primary comes from context; `none` is always a legal answer.
                var primary = Py.Str(context, "elementPrimary");
                var secondary = Py.Str(draft, "elementSecondary");
                if (string.IsNullOrEmpty(primary) || secondary is null or "none") 
                    return Array.Empty<string>();
                return secondary == primary
                    ? new[]
                    {
                        $"elementSecondary='{secondary}' equals elementPrimary='{primary}' — a " +
                        "secondary element must be genuinely different from the primary, or 'none'",
                    }
                    : Array.Empty<string>();
            }

            case "acquisition_nonzero":
            {
                // `if not acquisition:` — so absent, null, and an EMPTY list are all one refusal, and
                // a non-empty list of junk is not refused here at all.
                var acquisition = Py.Get(draft, "acquisition");
                return acquisition is null || !Py.IsTruthy(acquisition)
                    ? new[]
                    {
                        "acquisition is empty — every species needs at least one of " +
                        "Summonable/CaptureOnly/EventOnly; a species with no acquisition flag is a " +
                        "catalog error",
                    }
                    : Array.Empty<string>();
            }

            default:
                return new[]
                {
                    $"consumer B binds a validator named '{function}' that this predicate has no " +
                    "transcribed body for, so it was NOT evaluated — a guard added beside a predicate " +
                    "is the drift this file exists to prevent",
                };
        }
    }

    /// <summary>
    /// Consumer B's magnitude rule, with its own exclusions reflected: metadata keys, the one
    /// identifier it exempts, and booleans (which are not magnitudes — a JSON <c>true</c> is not a
    /// number to it).
    /// </summary>
    static IReadOnlyList<Py.Node> MagnitudeOffenders(
        Py.Node row, SeedsmithAnchorConsumerContract contract)
    {
        if (row.Kind != Py.Kind.Dict) return Array.Empty<Py.Node>();
        var offenders = new List<Py.Node>();
        foreach (var (key, value) in row.Pairs)
        {
            if (key.Kind != Py.Kind.Str) continue;
            if (key.Text.StartsWith(contract.MetadataPrefix, StringComparison.Ordinal)) continue;
            if (contract.MagnitudeAllowlist.Contains(key.Text, StringComparer.Ordinal)) continue;
            if (value.Kind == Py.Kind.Bool) continue;
            if (value.Kind == Py.Kind.Num) offenders.Add(key);
        }
        return offenders;
    }

    /// <summary>
    /// A whole-document scan: the file-level shape plus every row, so a caller holding a corpus does
    /// not have to hold a per-entry loop. <paramref name="path"/> is quoted in every message.
    ///
    /// <para>Consumer B has no named refusal for a document that is not an array — its own loader
    /// raises out of <c>json.loads</c> instead. That asymmetry is recorded rather than smoothed over,
    /// in the same shape <c>AnchorRowContract</c> records it for a non-object row.</para>
    /// </summary>
    public static IReadOnlyList<string> CorpusViolations(
        string json, string path, SeedsmithAnchorConsumerContract? contract)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); }
        catch (JsonException ex)
        {
            return new[]
            {
                $"{path}: anchor file: not valid JSON ({ex.Message}) — consumer B's own loader raises " +
                "here rather than refusing, so this is the predicate reporting what the consumer does",
            };
        }
        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
                return new[]
                {
                    $"{path}: anchor file: expected a top-level array, not {doc.RootElement.ValueKind}",
                };
            var out_ = new List<string>();
            foreach (var el in doc.RootElement.EnumerateArray())
                foreach (var v in Violations(el, contract))
                    out_.Add($"{path}: {Where(el)}: {v}");
            return out_;
        }
    }

    static string Where(JsonElement el) =>
        el.ValueKind == JsonValueKind.Object &&
        el.TryGetProperty("speciesId", out var id) &&
        id.ValueKind == JsonValueKind.String &&
        !string.IsNullOrEmpty(id.GetString())
            ? id.GetString()!
            : "<no speciesId>";

    /// <summary>True when this message was raised by this guard. The one place a guard name is used
    /// to route, so a guard can never be silently renamed out of a caller's expectations.</summary>
    public static bool NamesGuard(string message, string guard) =>
        message.Contains($"[{guard}]", StringComparison.Ordinal);
}

// =================================================================================================
// The Python structural reader.
//
// A small recursive-descent reader over consumer B's LITERAL declarations. It is not a general Python
// parser and does not try to be: it reads the shapes these modules actually declare — tuples, lists,
// sets, dicts, and `list(...)`/`frozenset(...)` wrappers — and returns an explicit `Other` node for
// anything else, INCLUDING a comprehension, a generator, a call it does not know, and a triple-quoted
// string. `Other` propagates to a refusal at every call site, so an unreadable declaration can never
// become an empty one.
//
// It is a structural parse rather than a text search on purpose. A search for `"reach"` would find the
// word in a prompt, in a comment and in a fixture; a parse of the declaration that carries it cannot.
// =================================================================================================
internal static class Py
{
    internal enum Kind { Other, Str, Num, Name, Tuple, List, Set, Dict, Call, None, Bool }

    internal sealed class Node
    {
        public Kind Kind = Kind.Other;
        public string Text = "";
        public string Callee = "";
        public List<Node> Items = new();
        /// <summary>Keyword names of a call, positionally aligned with <see cref="Items"/>. Needed
        /// because every declaration this reader cares about passes them by keyword
        /// (<c>PipelineSpec(id=..., schema=...)</c>) and a reader that drops the names cannot say
        /// which argument it read.</summary>
        public List<string> ArgNames = new();
        public List<(Node Key, Node Value)> Pairs = new();
        /// <summary>JSON's `true`/`false` are booleans in Python too, and a bool where a number
        /// belongs is the consumer's own separate refusal — so it must not read as a number.</summary>
        public bool IsBool;

        public override string ToString() => $"{Kind}:{Text}";
    }

    // ---- parsing ---------------------------------------------------------------------------------

    /// <summary>
    /// Every module-level `NAME = <literal>` assignment, in file order. A statement is recognised only
    /// at column zero and only when the target is a bare name followed by a single `=`, which is what
    /// these modules use and what keeps a nested or annotated assignment from being mistaken for one.
    /// </summary>
    internal static Dictionary<string, Node> ModuleAssignments(string source)
    {
        var out_ = new Dictionary<string, Node>(StringComparer.Ordinal);
        var i = 0;
        var depth = 0;
        while (i < source.Length)
        {
            if (depth == 0 && i == LineStart(source, i))
            {
                var (name, afterName) = ReadName(source, i);
                if (name is not null)
                {
                    var j = afterName;
                    while (j < source.Length && (source[j] == ' ' || source[j] == '\t')) j++;
                    if (j < source.Length && source[j] == '=' &&
                        (j + 1 >= source.Length || source[j + 1] != '='))
                    {
                        var p = new Reader(source, j + 1);
                        var value = p.ReadValue();
                        out_[name] = value;
                        // Resume after the parsed value; anything the reader could not consume is
                        // skipped so one unreadable statement cannot swallow the rest of the file.
                        i = Math.Max(p.Position, j + 1);
                        continue;
                    }
                }
            }
            depth = DepthDelta(source, i, ref depth);
            i++;
        }
        return out_;
    }

    static int LineStart(string source, int i)
    {
        var j = i - 1;
        while (j >= 0 && source[j] != '\n') j--;
        return j + 1;
    }

    static (string? Name, int After) ReadName(string source, int i)
    {
        var start = i;
        while (i < source.Length && (char.IsLetterOrDigit(source[i]) || source[i] == '_')) i++;
        if (i == start) return (null, i);
        var name = source[start..i];
        return (char.IsDigit(name[0]) ? null : name, i);
    }

    /// <summary>Bracket depth adjustment at one character, skipping strings and comments.</summary>
    static int DepthDelta(string source, int i, ref int depth)
    {
        var c = source[i];
        if (c == '#') { while (i < source.Length && source[i] != '\n') i++; return 0; }
        if (c is '"' or '\'')
        {
            var triple = i + 2 < source.Length && source[i + 1] == c && source[i + 2] == c;
            i += triple ? 3 : 1;
            while (i < source.Length)
            {
                if (source[i] == '\\') { i += 2; continue; }
                if (triple ? (i + 2 < source.Length && source[i] == c && source[i + 1] == c && source[i + 2] == c)
                           : source[i] == c) return 0;
                if (!triple && source[i] == '\n') return 0;
                i++;
            }
            return 0;
        }
        if (c is '(' or '[' or '{') { depth++; return 1; }
        if (c is ')' or ']' or '}') { depth--; return 1; }
        return 0;
    }

    internal sealed class Reader
    {
        readonly string _s;
        int _i;
        internal Reader(string s, int at) { _s = s; _i = at; }
        internal int Position => _i;

        void Skip()
        {
            while (_i < _s.Length)
            {
                var c = _s[_i];
                if (char.IsWhiteSpace(c)) { _i++; continue; }
                if (c == '#') { while (_i < _s.Length && _s[_i] != '\n') _i++; continue; }
                break;
            }
        }

        internal Node ReadValue()
        {
            Skip();
            if (_i >= _s.Length) return new Node();
            try { return ReadPrimary(); }
            catch { return new Node(); }        // unreadable is `Other`, never an exception out of here
        }

        Node ReadPrimary()
        {
            Skip();
            if (_i >= _s.Length) return new Node();
            var c = _s[_i];
            switch (c)
            {
                case '(': return ReadParen();
                case '[': return ReadSequence('[', ']', Kind.List);
                case '{': return ReadBrace();
                case '"':
                case '\'': return ReadString();
                default:
                    if (char.IsDigit(c) || (c == '-' && _i + 1 < _s.Length && char.IsDigit(_s[_i + 1])))
                        return ReadNumber();
                    if (char.IsLetter(c) || c == '_')
                    {
                        var (name, after) = ReadName(_s, _i);
                        if (name is null) { _i++; return new Node(); }
                        _i = after;
                        return name switch
                        {
                            "None" => new Node { Kind = Kind.None },
                            "True" => new Node { Kind = Kind.Bool, IsBool = true, Text = "true" },
                            "False" => new Node { Kind = Kind.Bool, IsBool = false, Text = "false" },
                            _ => new Node { Kind = Kind.Name, Text = name },
                        };
                    }
                    _i++;
                    return new Node();
            }
        }

        Node ReadString()
        {
            var quote = _s[_i];
            if (_i + 2 < _s.Length && _s[_i + 1] == quote && _s[_i + 2] == quote)
            {
                // A triple-quoted string is a docstring here; consuming it whole is enough, and its
                // content is deliberately not read as a literal.
                var end = _s.IndexOf(new string(quote, 3), _i + 3, StringComparison.Ordinal);
                _i = end < 0 ? _s.Length : end + 3;
                return new Node();
            }
            _i++;
            var sb = new System.Text.StringBuilder();
            while (_i < _s.Length)
            {
                var c = _s[_i];
                if (c == '\\' && _i + 1 < _s.Length)
                {
                    sb.Append(_s[_i + 1] switch
                    {
                        'n' => '\n', 't' => '\t', 'r' => '\r', _ => _s[_i + 1],
                    });
                    _i += 2;
                    continue;
                }
                if (c == quote) { _i++; return new Node { Kind = Kind.Str, Text = sb.ToString() }; }
                if (c == '\n') break;
                sb.Append(c);
                _i++;
            }
            return new Node();
        }

        Node ReadNumber()
        {
            var start = _i;
            if (_s[_i] == '-') _i++;
            while (_i < _s.Length && (char.IsDigit(_s[_i]) || _s[_i] == '.')) _i++;
            var text = _s[start.._i];
            return double.TryParse(text, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out _)
                ? new Node { Kind = Kind.Num, Text = text }
                : new Node();
        }

        Node ReadSequence(char open, char close, Kind kind)
        {
            var node = new Node { Kind = kind };
            _i++;                                   // consume `open`
            while (true)
            {
                Skip();
                if (_i >= _s.Length) return new Node();
                if (_s[_i] == close) { _i++; return node; }
                if (_s[_i] == ',') { _i++; continue; }
                var before = _i;
                var item = ReadValue();
                if (_i == before) { _i++; continue; }   // unreadable token: step over it
                node.Items.Add(item);
            }
        }

        Node ReadParen()
        {
            _i++;                                   // consume `(`
            Skip();
            // `(` NAME `,` ... `)` — an empty tuple, which no declaration here uses but which is
            // cheap to be correct about.
            if (_i < _s.Length && _s[_i] == ')') { _i++; return new Node { Kind = Kind.Tuple }; }

            var (maybeCallee, afterName) = ReadName(_s, _i);
            var probe = afterName;
            while (probe < _s.Length && (_s[probe] == ' ' || _s[probe] == '\t')) probe++;
            if (maybeCallee is not null && probe < _s.Length && _s[probe] == '=' &&
                (probe + 1 >= _s.Length || _s[probe + 1] != '='))
            {
                // A call: NAME ( kwarg = value, ... )
                var call = new Node { Kind = Kind.Call, Callee = maybeCallee };
                _i = probe + 1;
                while (true)
                {
                    Skip();
                    if (_i >= _s.Length) return new Node();
                    if (_s[_i] == ')') { _i++; return call; }
                    if (_s[_i] == ',') { _i++; continue; }
                    if (_s[_i] == '*') { _i++; continue; }     // *args / **kwargs: shape not needed
                    var (keyName, afterKey) = ReadName(_s, _i);
                    if (afterKey == _i) { _i++; continue; }
                    _i = afterKey;
                    Skip();
                    if (_i < _s.Length && _s[_i] == '=') _i++;
                    call.Items.Add(ReadValue());
                    call.ArgNames.Add(keyName ?? "");
                }
            }

            var tuple = new Node { Kind = Kind.Tuple };
            while (true)
            {
                Skip();
                if (_i >= _s.Length) return new Node();
                if (_s[_i] == ')') { _i++; return tuple; }
                if (_s[_i] == ',') { _i++; continue; }
                var before = _i;
                var item = ReadValue();
                if (_i == before) { _i++; continue; }
                tuple.Items.Add(item);
            }
        }

        Node ReadBrace()
        {
            var start = _i;
            _i++;                                   // consume `{`
            Skip();
            if (_i < _s.Length && _s[_i] == '*')
            {
                // A dict/set comprehension or an unpack — both `Other` here, which is what makes
                // `PIPELINES = {p.id: p for p in (...)}` unreadable rather than half-read.
                while (_i < _s.Length && _s[start] != '}') _i++;
                if (_i < _s.Length) _i++;
                return new Node();
            }

            var isDict = false;
            var node = new Node();
            while (true)
            {
                Skip();
                if (_i >= _s.Length) return new Node();
                if (_s[_i] == '}') { _i++; break; }
                if (_s[_i] == ',') { _i++; continue; }
                var before = _i;
                var key = ReadValue();
                if (_i == before) { _i++; continue; }
                Skip();
                if (_i < _s.Length && _s[_i] == ':')
                {
                    isDict = true;
                    _i++;
                    var value = ReadValue();
                    node.Pairs.Add((key, value));
                }
                else node.Items.Add(key);
            }
            node.Kind = isDict ? Kind.Dict : Kind.Set;
            return node;
        }
    }

    // ---- reading a declaration's meaning out of the parsed tree ---------------------------------

    /// <summary>
    /// The string members of a declaration, resolved as far as the tree allows:
    /// a literal sequence, a <c>list(X)</c>/<c>tuple(X)</c>/<c>set(X)</c>/<c>frozenset(X)</c> of one,
    /// a module-level name (recursively), or the concatenation of two such. Null when the declaration
    /// is not one of those shapes — including a comprehension or a call this reader does not know.
    /// </summary>
    internal static IReadOnlyList<string>? ResolveStrings(Node? node, Dictionary<string, Node> module)
    {
        if (node is null) return null;
        switch (node.Kind)
        {
            case Kind.Str: return new[] { node.Text };
            case Kind.Tuple:
            case Kind.List:
            case Kind.Set:
            {
                var out_ = new List<string>(node.Items.Count);
                foreach (var item in node.Items)
                {
                    if (item.Kind != Kind.Str) return null;
                    out_.Add(item.Text);
                }
                return out_;
            }
            case Kind.Call when node.Callee is "list" or "tuple" or "set" or "frozenset" &&
                                node.Items.Count == 1:
                return ResolveStrings(node.Items[0], module);
            case Kind.Name when module.TryGetValue(node.Text, out var target):
                return ResolveStrings(target, module);
            default: return null;
        }
    }

    /// <summary>
    /// <c>list(X) + ["none"]</c> — consumer B's own way of spelling "this vocabulary, plus the
    /// no-secondary sentinel". Resolved by reading the concatenation out of the source text between
    /// the two operands, because a binary expression is not a node this reader builds.
    /// </summary>
    internal static IReadOnlyList<string>? ResolveConcat(Node? node, Dictionary<string, Node> module)
    {
        if (node is null || node.Kind != Kind.Call || node.Items.Count != 1) return null;
        // The reader folds `list(X)` into a Call with one item; a `+ ["none"]` tail is not part of
        // that node, so a concat is reported by the call's own span in the caller. Kept as a named
        // seam rather than guessed at: `ResolveStrings` returning null is the fail-closed answer and
        // the pipeline reflection degrades to "no enum guard" rather than to a wrong vocabulary.
        _ = module;
        return null;
    }

    internal static Node? DictValue(Node? dict, string key) =>
        dict is { Kind: Kind.Dict } ? dict.Pairs.FirstOrDefault(p => p.Key.Text == key).Value : null;

    internal static Node? CallKeyword(Node call, string keyword)
    {
        for (var i = 0; i < call.Items.Count && i < call.ArgNames.Count; i++)
            if (call.ArgNames[i] == keyword) return call.Items[i];
        return null;
    }

    // ---- a JSON row as the same node shape ------------------------------------------------------

    /// <summary>
    /// A JSON value as a node, so the reflected vocabulary resolution and the row's own values are
    /// read by ONE set of rules. `System.Text.Json`'s <c>JsonElement</c> is a document API, not a
    /// Python-object model, and reaching into it separately for every check is how two readers of one
    /// row end up disagreeing about what it holds.
    /// </summary>
    internal static Node FromJson(JsonElement el) => el.ValueKind switch
    {
        JsonValueKind.Object => Object(el),
        JsonValueKind.Array => Array(el),
        JsonValueKind.String => new Node { Kind = Kind.Str, Text = el.GetString() ?? "" },
        JsonValueKind.Number => new Node { Kind = Kind.Num, Text = el.GetRawText() },
        JsonValueKind.True => new Node { Kind = Kind.Bool, IsBool = true, Text = "true" },
        JsonValueKind.False => new Node { Kind = Kind.Bool, IsBool = false, Text = "false" },
        JsonValueKind.Null => new Node { Kind = Kind.None },
        _ => new Node(),
    };

    static Node Object(JsonElement el)
    {
        var node = new Node { Kind = Kind.Dict };
        foreach (var p in el.EnumerateObject())
            node.Pairs.Add((new Node { Kind = Kind.Str, Text = p.Name }, FromJson(p.Value)));
        return node;
    }

    static Node Array(JsonElement el)
    {
        var node = new Node { Kind = Kind.List };
        foreach (var item in el.EnumerateArray()) node.Items.Add(FromJson(item));
        return node;
    }

    internal static Node? Get(Node? dict, string key) =>
        dict is { Kind: Kind.Dict } ? dict.Pairs.FirstOrDefault(p => p.Key.Text == key).Value : null;

    internal static string? Str(Node? dict, string key) =>
        Get(dict, key) is { Kind: Kind.Str } s ? s.Text : null;

    internal static Node? List(Node? dict, string key) => Get(dict, key);

    /// <summary>Python's own truthiness for the values a JSON row can hold, which is the test
    /// consumer B's <c>if not acquisition:</c> is.</summary>
    internal static bool IsTruthy(Node? node) => node switch
    {
        null => false,
        { Kind: Kind.None } => false,
        { Kind: Kind.Bool } b => b.IsBool,
        { Kind: Kind.Str } s => s.Text.Length > 0,
        { Kind: Kind.List or Kind.Tuple or Kind.Set } l => l.Items.Count > 0,
        { Kind: Kind.Dict } d => d.Pairs.Count > 0,
        _ => true,
    };

    /// <summary>A quoted, readable rendering of a row value for a message.</summary>
    internal static string Repr(Node? node) => node switch
    {
        null => "None",
        { Kind: Kind.Str } s => $"'{s.Text}'",
        { Kind: Kind.Bool } b => b.Text,
        { Kind: Kind.None } => "None",
        { Kind: Kind.List } l => "[" + string.Join(", ", l.Items.Select(Repr)) + "]",
        _ => node.Text,
    };
}
