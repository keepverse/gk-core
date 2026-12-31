# gk-core — agent guide

The engine: Contracts, Core, Data, CheatCore, Server, and `data/tuning`. **Public.**
Workspace rules: `../AGENTS.md`.

## Rules specific to this repo

- **Never compile against gk-forge, gk-fusion or gk-vcmi.** Content comes from gk-data at runtime,
  through a content root and a pack name. One conditioned exception: `CorpusDumpTests.cs`
  (`GkForgeAvailable`).
- **No test here may need gk-data.** Use a fixture. A check of the real corpus is tagged
  `Category=ContentVerdict` and runs at release.
- **No game-host reference** (Unity, Il2Cpp, Harmony, BepInEx, MelonLoader). Core is a plain .NET library.
- **SQL only inside `FusionRpg.Data`.**
- **Combat writes** go through the single writer and the effect Funnel, as signed deltas.
- **One actor compose:** stats come from `ActorHub`. Add a contribution, never a second composer.
- **One battle engine:** extend it; a game mode never owns a battle mechanism.
- **No magic numbers.** A number a balance pass would change lives in `data/tuning/<domain>.v{n}.json`,
  published as a new version with `tools/tuning/publish.py`.
- **One power ladder.** A level-derived number goes through the power SSOT, never a private `f(level)`.
- **Integer magnitudes are `long`:** widen before multiplying, let overflow throw.

## Build and test

```
dotnet build FusionRpg.slnx
python scripts/test_changed.py            # tests and guards selected by your diff
python scripts/test_changed.py --plan     # preview
```

Do not loop over every `*.Tests.csproj`; the unfiltered suite belongs to CI and release. When the tree
holds someone else's changes, pass `--paths`. Before adding or removing tests:
`../docs/contributing/testing-standard.md`.

A clone without the sibling repositories builds. Tools that need a sibling refuse by name; that refusal
is intended, do not turn it into a pass.
