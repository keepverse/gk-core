# gk-core

The engine: shared contracts, the RPG domain, persistence, the server, and the
balance numbers. This is the repo most gameplay work lands in.

- **Working rules:** [AGENTS.md](AGENTS.md)
- **Locked decisions:** `gk-workflow/docs/architecture/decisions.md`
- **Design gate:** `gk-workflow/docs/DESIGN-GATE.md`

## What belongs here

| Path | What it is |
|---|---|
| `src/Keepverse.Actor` | The actor platform: contributors in, one resolved actor out. No game words and no dependency, so any game can use it; `samples/Starport` is one that does. |
| `src/Keepverse.Kernel` | Hexes and grids, ways over them, repeatable chance, records read strictly from JSON. Knows nothing above it. |
| `src/Keepverse.World` | The land and what happened on it. Knows no battle, hero or actor. |
| `src/Keepverse.Rpg` | The game's rules: builds, battle, loot, contracts. Same seed and same commands, same game. |
| `src/Keepverse.Server` | The game's thin host: saves, and the client's files. Start here to play. |
| `src/FusionRpg.Contracts` | DTOs shared by every process. Changing one is a wire change. |
| `src/FusionRpg.Core` | The domain. Unity-free, and it must stay Unity-free. |
| `src/FusionRpg.Data` | The only place SQL exists. |
| `src/FusionRpg.Server` | REST + SignalR host. |
| `src/FusionRpg.CheatCore` | Cheat/plugin contracts. |
| `data/tuning` | Balance numbers, Server-loaded. Config, not code. |
| `tests/FusionRpg.Core.*` | Engine tests. |
| `tests/Keepverse.*` | Rules, content and evidence tests; seconds to run. |
| `scripts/guard-*.py` | Boundary guards. |

## Play

```bash
(cd ../gk-web/web/keepverse-game && npm ci && npm run build)   # the client, once
dotnet run --project src/Keepverse.Server                      # http://127.0.0.1:5090
```

To test rules rather than looks, play the same saves in text: `scripts/play.py --help`. It draws the field in
letters, previews every choice at once (`tries`) and logs each command with what came of it.

To see what the numbers of a pack do, let the machine play: `dotnet run -c Release --project tools/Balance -- survey` rates every
record and every way to build in under a minute, and `-- income` says what a won fight pays. No number is set by feeling.

## What does NOT belong here

- **Web frontend** → `gk-web`
- **Game-mod / injector / launcher** → `gk-fusion`
- **Content and corpus data** → `gk-content`, `gk-data`
- **Asset pipeline** → `gk-assets`

## The two rules that bite hardest

1. **No Unity below the injector.** Core is a plain .NET library; a `UnityEngine`
   reference in Core is a defect, not a dependency.
2. **No magic numbers on the balance surface.** A number a balance pass would
   change lives in `data/tuning/<domain>.v{n}.json`, never as a `const`.
