# Releasing

Three packages ship together, versioned in lockstep, from a `v*` tag. `.github/workflows/nuget.yml`
does the work; this file is the procedure and the constraints it enforces.

## Two things must agree

`version.json` holds the version. Nerdbank.GitVersioning stamps it into the assemblies and the
nupkgs. The tag only selects which commit gets published, and the workflow refuses to publish if
the tag name and the stamped version disagree.

So a release is always two steps in one commit's worth of history: change `version.json`, then tag
that commit.

```sh
# edit version.json: "version": "0.9.2"
git commit -am "0.9.2"
git tag v0.9.2
git push origin main v0.9.2
```

Tagging a commit whose `version.json` still says something else fails the build at the first step,
before anything is packed.

The bump can go through a pull request instead, and then the tag lands on the merge commit. That is
worth the extra step on a prerelease: `ci.yml` packs and smoke-tests with `PublicRelease=true`, so a
bump PR is the only thing that exercises the prerelease packaging path before the tag build runs it
for real. A stable bump gets nothing extra from the detour.

## Prereleases

Same mechanism, prerelease label in both places:

```sh
# edit version.json: "version": "0.9.2-beta0001"
git commit -am "0.9.2-beta0001"
git tag v0.9.2-beta0001
git push origin main v0.9.2-beta0001
```

The packages land on nuget.org and on GitHub Packages exactly as a stable release does, and a
consumer takes one by naming it:

```xml
<PackageReference Include="CS2DemoKit.Analysis" Version="0.9.2-beta0001" />
```

Intra-family pins carry the label through, so `CS2DemoKit.Analysis 0.9.2-beta0001` depends on
`[CS2DemoKit.Parser 0.9.2-beta0001]` and the set installs together.

To go stable afterwards, set `version.json` to `0.9.2` and tag `v0.9.2`. Nothing needs undoing;
`0.9.2` sorts above every `0.9.2-*`.

### Label shape

**No dots in the label.** `nugetPackageVersion.semVer` is at its default of 1, so NBGV rewrites a
dotted label: `0.9.2-beta.1` stamps as `0.9.2-beta-0001`, which then disagrees with the tag and
fails the build.

**Pad the counter to four digits.** Prerelease labels containing letters are compared as ASCII
text, not numerically, so `beta10` sorts *below* `beta2`. `beta0001` through `beta9999` sort
correctly because the padding makes lexical order match numeric order.

`alpha0001`, `beta0001`, `rc0001` all work. So does `0.9.2-beta0001`, `0.9.2-beta0002`, `0.9.2`.

### Never move a prerelease tag, bump the counter

Fixing a beta by force-moving the tag onto a new commit does not republish anything. The version
string is unchanged, and both pushes run `--skip-duplicate`, so nuget.org keeps the content it
already has. The workflow goes green and ships nothing, which is the worst possible combination.

A beta that needs a change becomes `beta0002`. The wasted number costs nothing.

### nuget.org is unlist-only

A published version cannot be deleted, only hidden from search. A typo in a tag is permanent and
public. This is the reason there is no nightly push: a build per commit would accumulate versions
nobody can remove, to save a step that is already one commit and one tag.

## What the workflow checks before it uploads

In order, and any one of them fails the release rather than publishing something broken:

1. **`PublicRelease` is true.** If the ref does not match `publicReleaseRefSpec` in `version.json`,
   NBGV appends `-g<sha>` and the family pins point at versions that were never published. The
   `v\d+\.\d+` pattern is deliberately not anchored at the end, which is what lets a prerelease tag
   match; do not anchor it.
2. **Tag agrees with the stamp.**
3. **Both test suites pass.** Against the committed four-round sample only. CI has no demo corpus,
   so run the local one before tagging (see the README).
4. **`scripts/scan-nuget-artifacts.py`.** No build-machine paths, no loose rule files that should
   have been embedded, exact intra-family pins, unbracketed external pins, SourceLink metadata,
   expected embedded-resource count.
5. **`scripts/nuget-smoke`.** Restores the exact nupkgs about to be uploaded, from a local feed with
   the repo's sources cleared, and parses a demo with them. Packaging breakage that does not show up
   in a project-graph build shows up here.

`ci.yml` runs 3 through 5 on every pull request with `-p:PublicRelease=true`, so a version bump gets
its packaging exercised before the tag exists.

## Compatibility notes worth carrying into a release

These are the changes a consumer cannot see in a version number. Add to the list rather than
rewriting it; each entry names the version the change first ships in. The entries are the
reference; the order a consumer meets them in, with the code to write, is
[`migrating-to-0.12.md`](migrating-to-0.12.md) for 0.12.0,
[`migrating-to-0.13.md`](migrating-to-0.13.md) for 0.13.0 and
[`migrating-to-0.14.md`](migrating-to-0.14.md) for 0.14.0.

### `CatalogEnrichment` gained two positional parameters (0.11.0)

Through 0.10.0 the record was

```csharp
public sealed record CatalogEnrichment(string Name, string ValueType, string Scope);
```

and it now carries `string? Sentinel = null` and `IReadOnlyList<string>? ProvenBy = null` after
those three. Optional parameters read like an additive change and are not one on a public type in a
shipped package, in three separate ways:

- **Binary.** Optional arguments are baked at the *call site*, not the callee: an assembly compiled
  against 0.10.0 emits `call .ctor(string, string, string)`, and that constructor no longer exists.
  A consumer who upgrades the package without rebuilding gets a `MissingMethodException` the first
  time one is constructed, at runtime, with nothing said at load.
- **Source.** The generated `Deconstruct` goes from three `out` parameters to five, so
  `var (name, valueType, scope) = enrichment;` stops compiling. This is the good failure — it shows
  up on the rebuild, and it is a one-line fix.
- **Behavioural.** Record equality and `GetHashCode` are generated over every positional member, so
  two enrichments agreeing on name, type and scope but differing on sentinel or provenance were
  equal under 0.10.0 and are not under 0.11.0. Anything grouping, deduplicating or dictionary-keying
  on the record gets a different answer without any error at all.

Deserialization is not affected: `CatalogResource` goes through the one constructor and
System.Text.Json supplies the defaults, so a catalog written before the parameters existed still
loads.

### `CatalogProvider` gained two positional parameters (0.11.0)

Same shape as the `CatalogEnrichment` break above, same three failure modes, so read that entry for
the mechanics. Through 0.10.0 the record was

```csharp
public sealed record CatalogProvider(string Name, string Scope, string ClrType,
    string? V2Name = null, string? V2Type = null);
```

and it now carries `string? Unit = null` and `string? Note = null` after those five. The reason is
that the provider family stopped being self-describing: `health` and `armor` are ints that need no
gloss, but `duck_amount` is a fraction rather than a flag, `max_speed` is units per second,
`flash_duration` is a latched duration rather than a countdown, and `weapon_recoil_index` and
`weapon_accuracy_penalty` are raw engine accumulators whose scale is per-weapon. Those facts lived
only in C# XML docs, which no rule author reads. They are now catalog data and reach the editor
through the generated schema.

`catalog.json` grew a `unit` and a `note` key on ten of the twenty-one providers. Both are omitted
when null, so a consumer parsing the file positionally or with a closed-shape deserializer is the
one that notices.

### The per-pawn digest narrowed the provider value types (0.11.0)

`DigestColumnLayout` stores int, bool, float and string columns unboxed. Through 0.10.0 the digest
held `object?[]` and compared with `Equals(object, object)`, so a provider declaring **any** value
type worked. A third-party `IPerPlayerEntityValueProvider` declaring `double`, `long`, `uint` or an
enum therefore compiled and ran against 0.10.0 and now throws `NotSupportedException` — from
`EntityChangeScanner`'s constructor, before any frame is read. Both types are public in a packable
assembly, so this is a consumer-visible break with no compile error in front of it.

The exception names the four kinds and the narrowing to apply (`float` for a `double`, `int` for a
`long`/`uint`/enum value). Widening the set is not on the table: the closed set is what lets the
columns be unboxed at all.

Two smaller guards in the same area change behaviour rather than shape:

- `PerPlayerEntityValueProviderRegistry.Register` now throws `ArgumentException` on a name already
  registered (compared case-insensitively) instead of replacing the provider under it. Replacing was
  invisible — the column count is unchanged, so the layout still compares compatible and every rule
  reading that name quietly reads the newcomer. A plugin that re-registered a builtin name to
  override it has to pick its own name.
- `DigestColumnLayout.For` throws `ArgumentException` when two providers claim one name, for the
  same reason: a consumer resolves a column by name, so the second column would be unaddressable.

### `EnrichmentInfrastructure` gained a required positional parameter (0.11.0)

`BuiltinContexts.EnrichmentInfrastructure` went from three positional parameters to four; the new
`IReadOnlyDictionary<string, EnrichmentSentinel> Sentinels` carries the no-measurement sentinel each
enrichment declares, which the resolver's ungated-aggregate check reads. It has no default, so
constructing or positionally deconstructing the record fails to compile against 0.11.0.

It is deliberately not defaulted. An empty `Sentinels` is not a safe fallback: it is exactly the
state in which every sentinel-aggregate check silently passes, which is the failure the dictionary
exists to prevent. A compile error is the better outcome, and a caller who needs the old shape wants
to look at what it should be passing rather than inherit an empty map.

In practice the record is a return shape — `BuiltinContexts.CreateEnrichment` produces it and the
rule-chain builder consumes it — so a consumer that only receives one is unaffected.

### Two new facets dropped their `is_` prefix before they shipped (0.11.0)

The `shot` and `shot_landed` views expose `first_after_spot` and `first_after_on_target`, not
`is_first_after_spot` / `is_first_after_on_target`. Both names are new in 0.11.0 and neither reached
a release, so nothing to migrate — recorded only because a prerelease consumer may have read the
earlier spelling out of a dev-feed build.

Every other boolean facet is a bare adjective (`enemy`, `silenced`, `bullet`, `no_scope`, `in_air`,
`trade`), and this release's own `first_bullet` strips the prefix off
`enrich.shot.is_first_bullet` — so the two `is_`-prefixed names were the outliers. The underlying
enrichment nodes keep their `is_` names; only the facet spelling changed.

### Two new hard errors reject rulesets that loaded under 0.10.0 (0.11.0)

Both are deliberate — each replaces a silent wrong number — but each turns a working user rules
directory into a failing one, which is not visible in a version number.

- **A scoreboard label collision is now a load error.** A `label:` is the value-column key of the
  per-player metric table, matched across every ruleset in the load unit, so two entries claiming
  one label on one board fought over a single column and the loser read zero. The loader now
  reports `scoreboard label '<L>' on the <board> board is also the column of ruleset '<other>'` as
  an attributed `RuleConfigError`, which means `RuleConfigLoadResult.Success` is false for a
  directory that loaded (wrongly) before. Fix: rename one of the two labels. The round board and the
  match board are separate namespaces, so sharing a label across them is still fine.
- **Aggregating a sentinel-defaulted enrichment without gating it is now a resolve diagnostic**
  (`resolve.ungated-sentinel-aggregate`). A `sum:`, a reducing `bucket: value:`, or a
  `capture: keep: min|max` over an enrichment that carries a no-measurement sentinel used to sum the
  sentinel and produce a plausible number. Fix: add a `match:` or `where:` test on that enrichment
  (or on one the catalog declares proves it measured) to the same stat.
- **`enrich.shot.ticks_since_last_shot` is the sharp edge of that one.** It is a pre-existing public
  enrichment and this release retro-fits it with `"sentinel": "1000000"`, so a consumer ruleset that
  has been summing it ungated since before this release now fails to resolve — and, because the
  resolver returns no ruleset when it has any diagnostic, one offending `sum:` discards every stat
  and highlight in that file, not just the offending one. Fix the stat, or gate it, and the rest of
  the file comes back.

### `DemoFrame.CommandKind` is required and `Command` is computed (0.12.0)

A hand-built frame must set `CommandKind` (an `EDemoCommands`); `Command` is now
`NetMessageCatalog.DemoCommandName(CommandKind)` and has no setter. Compare on `CommandKind`. A
string comparison against `Command` still works and pays a lookup per call.

### `RuleChainBuilder` and `StateGraphEvaluator` build without a demo (0.12.0)

`RuleChainBuilder(registry, demo, profile, ...)` is `RuleChainBuilder(registry, AnalysisTarget?
target, ...)`: pass `AnalysisTarget.From(demo)` where the demo went, or `new AnalysisTarget(tickRate,
profile)` with no demo at all. The `profile` parameter is gone; the target carries the resolved
profile. `RuleChainBuilder.ObservedEvents` and `PlayerContextIndex.InitialTeamBySlot` are gone with
it. `StateGraphEvaluator.Evaluate` and `EvaluateWithSnapshots` take an `IDemoFrameSource`
(`demo.AsFrameSource()`); the frame-list overloads remain. No per-player node exists at
construction any more: they materialise during the run and come back as
`AnalysisRun.MaterializedPlayers` and `FinalNodes`, in both capture modes.

### Team is seeded from the controller entity, not the first `player_team` (0.12.0)

A slot's team used to be the `OldTeam` of its first `player_team` event, read in a build-time
pre-scan over the whole demo. It is now read off `CCSPlayerController.m_iTeamNum` as the entity
scanner observes it, delivered as the synthesized `player_team_observed` event. On the corpus the
two agree (matchmaking demos carry one `player_team` per player, the halftime swap, whose
`OldTeam` is the signon team), so no golden moved; a slot with no `player_team` event at all now
gets its real team instead of 0. The consequence for a caller: any `for: each_player` ruleset now
builds the entity scanner, so a build that used to run without one decodes entities.

### `PerPlayerNodeTemplate.Materialize` lost its `ParsedDemo` parameter (0.12.0)

The factory is `Func<int, int, string, MaterializedPlayer>` and the call is
`Materialize(playerSlot, playerIndex, playerName)`. Drop the trailing argument.

### `EvaluationResult.Messages` holds `MessageRef` (0.12.0)

Was a `(DemoFrame, NetMessage)` pair per dispatched message; is `MessageRef(FrameIndex, Tick,
Ordinal, Message)`, so a snapshot no longer pins the frame. Over a retained demo the frame is
`demo.Frames[m.FrameIndex]`. `IOutputProjector.Project` takes a `DemoDescriptor` in place of the
`ParsedDemo`; the `ParsedDemo` form is an extension method and still compiles.

### `EntityStateLayer` no longer pins the demo's frames (0.12.0)

`new EntityStateLayer(frames)` seeks as before; `new EntityStateLayer()` is fed by `Apply` and
throws on `SeekToTick`. `BuildResult.EntityScanner.Layer` is the latter now, so a caller that
seeked the scanner's layer must build its own over `demo.Frames`. `PrimeFromCheckpoint` gained a
frame-based overload for stream priming.

### `DemoAnalyzer`, `DemoContext`, `IDemoContext` and `RoundInfo` are gone (0.12.0)

Nothing in this repository called them. `BuildContext`'s eagerly replayed tracker is
`new EntityStateLayer(demo.Frames).SeekToTick(tick)`; `EventsOfType<T>()` is
`demo.AllGameEvents` filtered on `e.Payload is T`; `EventsInRange` is the same list sliced on
`ServerTick`.

### `AnalysisOptions.CaptureSnapshots` is `bool?` and the default depends on the source (0.12.0)

Null, the default, captures over a `ParsedDemo` and not over a stream. Code that read the
option as a `bool` no longer compiles; `options.CaptureSnapshots ?? true` restores the old
reading. `AnalysisOptions` also gained `Profile` and `ProbeDialect`, and `AnalysisProvenance`
is a nine-parameter record (source, profile, resolution, plan, digest producer, snapshots,
frames, messages, dialect check); `AnalysisRun.Demo` and `Provenance` are required.

### `ParsedDemo`'s constructor is public and carries the plan (0.12.0)

The constructor a test bound by reflection is public, with three optional parameters after the
seventeen positional ones: `DecodePlan? plan`, `DecodeProvenance? provenance`,
`IReadOnlyList<ParseWarning>? warnings`. Bind it directly. `ParseDiagnostics` is an instance
threaded through the parse rather than a thread-static channel, and `StringTableProcessor`
takes one.

### `DemoFrame.GameTick` is set at construction (0.12.0)

It was filled by a post-pass after the header decoded. It is set when the frame is built, so a
frame read forward carries it too. A hand-built frame that relied on the post-pass must set it.

### One digest producer serves both frame sources (0.12.0)

The up-front parallel producer that decoded a retained demo's entity digests before the first
frame was evaluated is gone; the pipelined checkpoint-parallel producer that served a forward
reader now serves a `ParsedDemo` too. `DigestProducerKind.ParallelUpFront` is removed, so a
`switch` over the enum that named it no longer compiles and a retained run reports
`Pipelined`. `EntityChangeScanner.AdvanceAndPoll(int)` is removed: the evaluator drives the
scanner by frame index. `AdvanceAndPollAt` called outside an evaluation still seeks a list-backed
layer itself, one tick-gated seek per call, so a host that walks a scanner frame by frame gets what
`AdvanceAndPoll` gave it; over a layer built without frames it throws, since nothing else can
advance one. `PrecomputeParallelDigests` keeps its signature and now runs the pipelined
producer over the frames to completion, holding one digest per frame for the next evaluation over
them, which starts no producer of its own and reports `Pipelined`; a second evaluation folds live
again. It is no longer idempotent: every call folds, so a benchmark that calls it per iteration
measures every iteration. `ScannerProfilingSnapshot.FoldTicks` and `FoldAlloc` are the producer's
fold cost, worker time and allocation summed over its workers, on either path: under the evaluation
or up front in that call; `PrecomputeTicks` and `PrecomputeAlloc` read the same numbers under their
earlier name. `analysis.precompute` is emitted around the up-front call alone. `EntityStateLayer.PrimeFromCheckpoint(int, int)` is removed; the frame-based
overload is the one priming. `SeekToTick` and `SeekBeforeFrame` over a list-backed layer remain for
consumers that seek. `AnalysisOptions.MaxDegreeOfParallelism` is the digest worker count on either
source: unset, three over a reader and two fewer than the core count over a retained demo; one is
the sequential producer.

### Entity values live on five typed lanes (0.12.0)

`LaneKind` gained `Vector` and `Long`, `WireType` gained `VectorLane` and `LongLane`, and the
`ClassShape` constructor took six more optional parameters for those lanes' paths, defaults and
transforms. Vectors, angles, 64-bit scalars and entity handles are decoded typed and stored
unboxed; `EntityState.Fields`, the indexer and `TryGetValue` still hand them back boxed as
`Vector3` and `ulong`, and `Get<T>` and `TryGet<T>` read them without a box. Two projections
changed type: enum-typed fields (`MoveType_t`, `CSPlayerState`, `PlayerConnectedState` and the
rest of the `m_e` and `MixedCase_t` family) and `GameTick_t` fields box an `int` where they boxed
a `ulong`, so the 0xFFFFFFFE tick sentinel reads -2. Handles keep the `HandleIndex` marker and
moved from the object lane to the long lane in the generated lens. `PawnLookup.ResolveHandle`
gained a `uint` overload, so a `cref` to it must name a signature; `PawnLookup.TryReadHandle`
reads a handle without boxing. `EntityTracker.StoreUnlensedFields`, off in the analysis engine,
drops the fallback dictionary for fields no lens rule names, and `AdoptSchemaState` shares one
parsed schema between trackers.

### `m_iClip1` decodes with the minusone serializer (0.13.0)

Through 0.12.0, `m_iClip1` was read as a zigzag varint. The engine sends it with the `minusone`
serializer, an unsigned varint holding clip + 1, so every reader got the zigzag reading of clip + 1:
the value alternated in sign, came out one high in magnitude, and a knife read 0. That covers
`EntityState` reads of the field, the SDK's `BasePlayerWeapon.Clip1` and the
`player.active_weapon_clip` column (`entity.pawn.active_weapon_clip`). They now return the rounds in
the magazine, with -1 for a weapon that has none (knives, grenades, the C4) and 0 for an empty
magazine. There is no compile error to flag it: a rule written against the old numbers changes
meaning, and per-pawn digests or outputs cached from 0.12 differ on this column. Row and cell counts
do not change, because both readings are one-to-one on the same wire value and change on the same
frames.

`m_iClip2` uses the same serializer and gets the same fix. No CS2 weapon has a secondary clip, so
it read 0 on every weapon through 0.12.0 and reads -1 now. Only `EntityState` reads of the field and
the SDK's `BasePlayerWeapon.Clip2` see it; no built-in column or provider reads it.

### `SubTickExtractor` rebuilds `delta_data` commands (0.13.0)

Since build 10896 servers send about 99.8% of user commands as `CMsgServerUserCmd.delta_data`
against the player's previous command. Through 0.12.0 `SubTickExtractor.Extract` parsed `data`
only and skipped the rest without a word, so on a current demo it returned the keyframes' moves:
15 events on a build-10896 matchmaking demo that now gives 60,503. It also treated the command
snapshots that current `DEM_FullPacket` frames carry as new input and counted each of them twice;
those now produce no events. Demos from before the switch (all `data`, no snapshots) give the same
events as before. The event shape and the sort by `When` are unchanged, but anything calibrated on
0.12.0 counts from a current demo sees different numbers.

Decode failures used to be swallowed by a catch-all; they are now counted. New public types:
`UserCmdReconstructor`, `ReconstructedUserCmd`, `UserCmdApplyStatus` and
`UserCmdReconstructionStats` in `CS2DemoKit.Parser.EntityTracking`, and an
`Extract(IEnumerable<DemoFrame>, UserCmdReconstructor)` overload that exposes the stats. Nothing
was removed. `DecodeProvenance`, the `ParseWarning` catalogue and the parse itself are unchanged:
the raw payloads are stored as before, and only callers that ask for input pay for the rebuild
(about 2 to 2.5 s on a full current demo). There is no delta-share counter in the parse
diagnostics; `UserCmdReconstructor.Stats` carries the delta share, and
`docs/parser-architecture.md` says why the parse does not count it.

### `round_won` and `round_lost` filter by team (0.13.0)

`views.yaml` has always said `round_won` fires for the players whose live team won the round and
`round_lost` for the rest. Through 0.12.0 the planner never applied that binding: both views fired
for every player at every round end, so `count: round_won` counted every round. A ruleset that
counted losses as `count: round_won` with a `where:` naming the other team as the winner, as the
shipped `player_stats` did for `CTLosses` / `TLosses` and the `save_rounds` example did, now reads
0; count `round_lost` instead. A stat about the round rather than its result ("rounds survived")
counts the new `round_ended` view, which fires for everyone as the unbound `round_won` did. The
shipped rulesets are migrated and the binding moves none of their values, but the resolved-identity
hashes of the four migrated stats change with their view, so a cache keyed on those hashes (a
highlight fingerprint that reaches them) rebuilds once. Their values do move on a round the server
decides differently from the old derivation, such as a surrender; see the `round_decided` entry
below. At `for: match` both views stay unbound.
A subject on neither side (team 0, a slot whose team was never seen, or team 1, a spectator, coach
or caster) reads neither view: the winner is always 2 or 3, so `round_lost` also requires the
subject to be on 2 or 3.

### `for: match` stats reset per round, and restart with the match (0.13.0)

A `per: round` stat in a `for: match` ruleset never reset through 0.12.0: it read the match total.
It now resets at each freeze end, and every `for: match` stat returns to its build-time value on a
repeated `begin_new_match`, as a per-player stat always has. A match-only build also tracks players
now (it forces the entity scanner, as an each_player build already did), so its enrichments see live
teams: a match-only round-end winner used to be derived from nobody alive and read CT every round.
No shipped ruleset is `for: match`; a user ruleset that is gets different, correct numbers.

### A `show:` table must match its ruleset's scope (0.13.0)

A table whose `per:` does not belong to the ruleset's `for:` (`player_round` / `player_match` in
`for: each_player`, `team_round` / `team_match` in `for: each_team`, `match` in `for: match`)
validated and projected zero rows through 0.12.0. It is now a validation error,
`resolve.show.table-scope-mismatch`, and a `show: scoreboard` outside `for: each_player` is one too,
`resolve.show.scoreboard-scope`, where it used to throw at build. Composition drops the ruleset, as
for any other error.

### `for: each_team`, and the public types that grew for it (0.13.0)

A third scope builds a ruleset once per side. Additions a consumer compiled against 0.12.0 meets:

- `RulesetScope.EachTeam`; `OutputScope.PerTeamPerRound` and `PerTeamPerGame`; in
  `CS2DemoKit.Analysis.Rules`, `ScopeAxis.TeamRound` and `TeamMatch`. A `switch` over any of these
  enums that throws on an unknown member throws on the new ones. The hasher names the axes, so every
  existing resolved-identity hash is unchanged.
- `MetricRef` gained an optional positional parameter, `TickClock Clock = TickClock.None`: the
  binary, source and equality consequences described under `CatalogEnrichment` above apply.
- `MetricTable.ColumnClocks`, `BuildResult.TeamNodesByRuleId`, `TeamRosterNodes` and
  `RoundBoundaryTypes`, `ConfiguredOutputProjector.TeamNodesByRuleId` and `TeamRosterNodes`, and
  `CheckedStat.Clock` are init-only or trailing optional members; `CheckedStat` is a positional
  record, so its constructor changed shape too.
- `EntityProviderReference` gained a trailing positional parameter, `bool IsSingleton = false`, for
  the singleton reads described below: its constructor and `Deconstruct` changed shape, and the
  binary, source and equality consequences described under `CatalogEnrichment` above apply.
- New resolve codes: `resolve.show.table-scope-mismatch`, `resolve.show.scoreboard-scope`,
  `resolve.team-scope.unsupported`. The last covers the clutch reads (`round.alive.in_clutch`,
  `round.clutch.size`) in any stat, a `tally:` source included, and a read of another ruleset's
  stat anywhere but `compute:`. A team ruleset's `compute:` reads a `for: match` or another
  `for: each_team` ruleset's stat; in a `where:`, `while:`, `capture:`, `sum:`, `tally:` or bucket
  key the read used to validate clean and throw at build.
- New with the round facts (#61), all additions: `RoundDecidedEvent` in `CS2DemoKit.Analysis.Events`;
  `RoundDecidedEdge`, `BombPlantSiteEdge` and `SideRosterFreezeEndEdge` in
  `CS2DemoKit.Analysis.Edges`; `RoundFactIds` in `CS2DemoKit.Analysis.Building`;
  `CCSGameRulesRoundWinStatusMarker`, `CCSGameRulesRoundWinReasonMarker`,
  `CCSGameRulesTotalRoundsPlayedMarker`, `CCSGameRulesGamePhaseMarker`,
  `CCSGameRulesBombPlantedMarker` and `CCSGameRulesRoundTimeMarker` in
  `CS2DemoKit.Analysis.Plugins.Markers`. A consumer type with one of these names hits CS0104 when
  it imports the namespace. Members: `BuiltinProviderSpecs.ControllerMoney`, `GameRoundWinStatus`,
  `GameRoundWinReason`, `GameTotalRoundsPlayed`, `GameGamePhase`, `GameBombPlanted`,
  `GameRoundTime` and `CreateGameRulesProviders()`; `PlayerContextIndex.DecidedWinnerSide` and
  `DecidedReason`; and `EntityChangeScanner.PostFrameMessages`, the messages to dispatch after a
  polled frame's own, so a host that walks the scanner itself with `AdvanceAndPollAt` must read it
  after each poll to see `round_decided`. `DemoSourceProfile.RoundDecided` is a new virtual that
  returns null; the built-in profiles bind it through `Cs2GotvProfile`, and a profile that derives
  `DemoSourceProfile` directly leaves the `round_decided` view unbound until it overrides it (the
  round-end winner still latches from the synthesized event, which does not go through the
  binding). In the rules language: the `match.*` game-rules singletons (`round_win_status`,
  `round_win_reason`, `total_rounds_played`, `game_phase`, `bomb_planted`, `round_time`),
  `round.bomb.site`, `plant_place` and `site_entity`, `round.team.money` and `round.enemies.money`,
  and `player.money`.

### Configured tables project without snapshots (0.13.0)

`AnalysisRun.ProjectConfiguredOutputs` threw on a run without snapshots through 0.12.0. It now
projects from what the run recorded at each round boundary, which is the state a snapshot run's
round rows hold, so the tables agree row for row. Only a per-event output (a timeline log) still
throws without snapshots. A snapshot run projects as before, with one correction: a logic node
switched off by a round reset now marks its snapshot column, where it used to keep its last `true`
in every later row. kast's `KASTRounds` table cell is one such node, and at the end of a match it
now reads null for a player whose last round had no KAST, rather than a stale `true`: 45 cells over
the fifteen fixture demos, 12 on the five first measured and 33 on the other ten (#65).

### The round's winner is the server's, and `round_decided` is new (0.13.0)

The round-end enrichment (`enrich.round.winner_side` / `winner_team` / `has_winner`) reports the
winner the game rules declared, latched from the new synthesized `round_decided` event, and derives
one from bomb state and alive counts only when there is no entity scanner or no win-status provider.
The two differ on a round the derivation cannot see, such as a surrender or a draw, and there stat
values move. On the fifteen fixture demos that is one round (#65): round 13 of
`..._0665775997_405` ends in a CT surrender (reason 18, win status 2). The derivation read a CT win
from alive counts, where the server's verdict is a T win, so `CTWins`, `TWins`, `CTLosses` and
`TLosses` each move by one for five players, and the final `enrich.round.winner_side` and
`winner_team` go from 3 to 2. No table row moves, because none of the four is projected. On every
other round of those demos the two agreed. `round_decided` is dispatched after the frame's own
messages, a new ordering special case in the evaluator: it follows the kill that decided the round
when both arrive in one frame. `$round_end` is unchanged and still the round's close.

The three game-rules providers it reads (`entity.game.round_win_status`, `round_win_reason`,
`total_rounds_played`) are tracked whenever a scanner is built, and `enrich.round.win_reason` is new,
so every build carries four more static nodes: the rules-output fixtures moved by `nodeCount + 4` and
their hash, and a consumer that counts `BuildResult.Nodes` or snapshot columns sees them. One that no
rule reads is tracked silently: its node updates, but no change marker is dispatched for it, so the
only new messages are the `round_decided` events themselves (three on the sample, one per decided
round), each of which adds one to `MessagesConsumed` and, on a snapshot run, one snapshot row.

A round the server decides without a freeze end (a surrender vote passing in freeze time, or a side
with nobody left to play) is opened at its decision: when a second `round_decided` arrives with no
`round_freeze_end` since the first, the evaluator dispatches a synthesized `round_freeze_end` on the
decision's frame just before it. `round.number` moves only on a freeze end, so without that the
round's decision and close landed in the previous round's rows (a side's `round_won` read 2 and the
other's `round_lost` 2), and on a demo where it happens mid-match every later round was numbered one
short of the server's `m_totalRoundsPlayed`. It happens on 8 of the 282 matchmaking demos measured
(reasons 17 and 18, the surrenders, and 8 on the mid-match one). A rule that counts
`raw.round_freeze_end` sees the synthesized one, and the round-scoped reset, the freeze-end economy
and the side rosters run on it as on a real one. On a demo with no such round nothing changes.

`RoundEndEnrichmentEdge` writes the reason too, so its constructor gained a required parameter,
`TransientValueNode<int> winReason`, between `winnerSide` and `messageType`. Code that constructs the
edge itself no longer compiles against 0.13.0, and a binary built against 0.12.0 fails with
`MissingMethodException`; pass the node `enrich.round.win_reason` writes.

### Singleton reads build, and a new per-player column shifts the digest (0.13.0)

A `match.*` read of a singleton provider (`capture: match.freeze_period`) threw at build through
0.12.0; it now reads the provider's value. The new per-player provider `entity.controller.money`
(`player.money`) sits before the angle and position columns in both registries, so the column index
of every provider after it moved by one in the per-pawn digest layout. A consumer that indexes
digest columns by position rather than by provider name needs to rebuild its index; the per-pawn
fold fixtures moved for the new column.

### `CSmokeGrenadeProjectile` decodes its whole instance baseline (0.13.0)

Through 0.12.0 entity decode stopped collecting field paths at 2,048 per update without a word. A
smoke's instancebaseline carries 3,214 to 3,482 of them (nearly all `m_VoxelFrameData`), so every
smoke's baseline was cut off and its values decoded from misaligned bits. Any field the creation
packet did not re-send kept a garbage value until it next changed: the cell (so `CellToWorld` was
thousands of units off, sometimes for the smoke's whole life), `m_iTeamNum` (usually 0),
`m_nBounces`, `m_nEntityId`, `m_hThrower` (unresolved on 11 to 28% of smokes) and
`m_nSmokeEffectTickBegin`. On build-10896 demos that last one made `VisibilityAnalyzer`'s active
smoke check and the digest's smoke list count flying smokes as clouds near the map origin, so
visibility numbers and smoke digests from 0.12 on current demos differ. Other projectile classes
were never affected. The shipped rulesets read no smoke baseline field, and the rules-output digests
for all fifteen fixture demos are byte-identical (#65).

The cap is now 16,384, and a demo whose entity carries more paths than that reports an entity decode
error (`LastEntityError`, `DecodeErrorRaised`) instead of decoding garbage. As with any entity decode
error, the rest of that packet is skipped. No API changes.

### `PositionSample` carries `Team` and `IsAlive` (0.13.0)

`PositionSample` gained two trailing positional members, `int Team` (the pawn's `m_iTeamNum`, 0 when
unseen) and `bool IsAlive` (`m_lifeState` alive and `m_iHealth` above zero). Its constructor and
`Deconstruct` changed shape: code that constructs or deconstructs the five-member form no longer
compiles against 0.13.0, and a binary built against 0.12.0 that constructs one fails with
`MissingMethodException`. Record equality now includes the new members. There are no defaults on
purpose, since any default for `IsAlive` would be wrong for some pawn.

`PositionSampler.Walk` yields the same samples as through 0.12.0. That includes dead pawns, which it
always yielded although its docs and `PawnLookup.ForEachLivePawn`'s said "live": a dead player's
pawn stays bound to its controller for the rest of the round (385 of 2,069 one-second rows on a
build-10231 de_nuke carry one). Filter on `IsAlive` for the living only. `ForEachLivePawn`'s
behaviour is unchanged and its doc is corrected; `PawnLookup.IsAlive(EntityState)` is new and holds
the rule. The docs also now say that `PositionSample.Tick` is the frame clock (`GameEvent.GameTick`,
not `GameEvent.ServerTick`) and that `Place` is the empty string, not null, outside a named nav area.

### Grenade projectiles have a sampler (0.13.0)

New in `CS2DemoKit.Parser.EntityTracking`: `ProjectileSampler.Walk`, over a `ParsedDemo` or a forward
`IDemoFrameSource`, yields a `ProjectileSample` per grenade projectile per frame with its thrower
slot, position, initial position and velocity, bounces and Created/Removed flags.
`GrenadeProjectileClasses` names the five projectile classes, and `PawnLookup.ResolveThrowerSlot`,
previously internal to Analysis, is public with the same behaviour. The additions are source- and
binary-compatible except for one case: a consumer that declares its own `ProjectileSample`,
`ProjectileSampler` or `GrenadeProjectileClasses` and imports `CS2DemoKit.Parser.EntityTracking`
gets CS0104 (ambiguous reference) until it qualifies the name. The digest and rules output do not
move. Analysis's internal `ProjectileSlotIndex` still follows only smoke and molotov slots, the two
classes the digest reads; `ProjectileSampler` follows all five with its own slot tracking.

### The rule graph a consumer reads is the graph that runs (0.13.0)

Through 0.12.x a consumer drawing the rule graph got descriptors only for rule trigger edges, and
three always-empty members (#50). What changed:

- **Breaking.** `BuildResult` lost `Chains`, `GroupHints` and `NodeChains`, which were always empty
  or null, and `NodeGroupHint` is gone. The positional constructor and `Deconstruct` are now
  `(Graph, Nodes, Edges, RelevantMessageTypes, PlayerContextIndex, EntityScanner, EdgeBacking,
  GameNodesByRuleId, Outputs, RulesetCoverage)`. Source that reads, constructs or deconstructs the
  removed members no longer compiles, and a binary built against 0.12.x fails with
  `MissingMethodException` on any of those accesses, a plain property read included. Highlight
  membership is now `RuleGraphNode.HighlightChains` (the `_chain_{highlight}` names a
  `RuleChainEvent.ChainName` carries); clustering is `RuleGraphNode.Ruleset`, `Owners` and
  `RuleIds`.
- **The descriptor lists grew.** `BuildResult.Edges` describes every game-scope edge, one row per
  written node: the enrichments, the per-player bookkeeping, first-wins guard writes and the entity
  value dispatch included. `MaterializedPlayer.EdgeDescriptors` and
  `EvaluationResult.MaterializedEdgeDescriptors` gained the first-tick, round-end compute, round
  reset, tally, economy, settle, pull (the rate buckets included) and live-compute rows, every
  source of a multi-source `when:` input, and the highlight emission. On the shipped rulesets on
  GOTV the game scope went from 43 to 134 rows and one player from 107 to 211. A write to
  per-player state is drawn to `ExternalStateNode` `player_context`, one of the three
  `BuildResult.ExternalNodes`, which are not in `Nodes`: a consumer that joins `build.Edges` to
  `build.Nodes` alone drops those rows. Join to `Nodes` and `ExternalNodes`, or use `RuleGraph`.
  Several rows can share one edge, so a fire count must not be summed across them.
- `GraphEdgeDescriptor` gained `Kind`, `Edge` and `Reads` as init-only members. Source- and
  binary-compatible, but record equality and `ToString` now include them, so a value-equality set
  of descriptors sees the rows of a multi-write edge as distinct. `GraphEdgeKind` may gain members
  in a minor release; handle unknown values.
- `EdgeBacking` maps every game-scope row a `StateEdge` backs, several rows to one edge for a
  multi-write edge. `GraphEdgeDescriptor.Edge` carries the same edge on the row itself and covers
  the per-player rows too.
- A `tally:` is drawn from the root, which is where it fires from, with the tallied stat in
  `Reads`. It was drawn from the stat.
- `AuthoringGraph` follows reads (`AuthoringGraphEdge.IsRead`) and anchors a highlight's `.count`
  and a tally's targets. `AuthoringGraphNode.ChainIds` is now filled, with highlight chains, not the
  `_chain_{ruleset}` join key a table column's `PerPlayerColumnAssignment.ChainId` carries.
- New in `CS2DemoKit.Analysis.Graphs`: `RuleGraph`, `RuleGraphNode`, `RuleGraphEdge`,
  `RuleGraphScope`, `RuleGraphNodeOrigin`, `NodeTemplateKey`, `EdgeTemplateKey`, `GraphEdgeKind`,
  `ExternalStateNode` and `ExternalState`. A consumer type with one of these names hits CS0104 when
  it imports the namespace. `RuleGraph.FromBuild` with templates runs the builder's per-player
  factory, which keeps state on the builder while it runs: never call it while a run over the same
  build is going. A template that cannot materialise without a demo is left out of that preview
  and named in `RuleGraph.Diagnostics`.
- `RuleGraph.CollapsePlayers` folds only per-player copies, by template position: game, team and
  external edges pass through with their keys. A collapsed edge's `Descriptor` is the lowest slot's
  copy and `RuleGraphEdge.Instances` holds every player's, so a template edge's fire count is the
  sum over their `Edge`s, not `Descriptor.Edge.FireCount`.
- A hand-built `GraphEdgeDescriptor` with no `Edge`, as a 0.12 consumer builds one, is matched to
  the graph edge from its source that writes its destination, and `RuleGraph` draws that edge once
  with a copy of the descriptor that carries it. Without a match the edge is drawn as
  `Undescribed` beside the descriptor's row, and reported.
- Rules output, node counts, snapshot columns, the decode plan, the order edges are registered in
  (game and per player) and resolved-identity hashes do not move. The fifteen rules-output fixtures
  are byte-identical.

### `tally:` targets belong to their ruleset (0.13.0)

Two `for: each_player` rulesets whose `tally:` thresholds named the same target (the shipped `kast`
and the `multikill` example both use `rounds_2k` to `rounds_5k`) built and then
threw at the first player: the second ruleset bound its tally to the first one's counters and never
registered its own, so its `show:` scoreboard found nothing. Each ruleset now gets its own target
counters, so `kast.rounds_2k` and `multikill.rounds_2k` are separate nodes with their own values.
Every example under `Rules/examples/` now runs beside the shipped rulesets. The shipped rulesets on
their own build and count the same as before.

### A stat that reads a coverage-skipped stat is skipped with it (0.13.0)

A stat whose view does not bind on the demo's profile was skipped and recorded in
`RulesetCoverage`, but a stat, `rate:` or highlight that read it was still built, and the planner
threw `stat reference '...' was hashed before the node it points at` at the first player (#68). The
shipped rulesets hit this on `Cs2HltvProfile`, where `blinded_enemy` does not bind and the
`AvgBlind` compute reads two stats on it. Such a reader is now skipped too, transitively, with its
own `RulesetCoverageDiagnostic` naming the stat it reads and the view that did not bind, and its
`show:` column drops as for any other skip. A skipped `tally:` takes its threshold targets with it:
each target is recorded in coverage too, so a `show:` entry naming one drops its column rather than
failing validation as an unknown reference. A `rate:` over a skipped bucket was already dropped,
silently; it is now recorded as well. The skip runs within one ruleset: a stat in another ruleset
that reads a skipped stat is not skipped with it. On HLTV the shipped rulesets now run, with
`AvgBlind` absent. Output on the other profiles does not move.

### A `---` rules file loads every ruleset in it (0.13.0)

Through 0.12.0 a rules YAML holding several rulesets separated by `---` loaded only the first, and
dropped the rest without an error. `YamlConfigLoader.TryLoadDirectory`, `LoadDocuments` and the
overlay loaders built on them now load each document as its own ruleset, with the same error
containment a file gets: a broken document reports its errors and the others still load. Errors in
a document after the first carry the label `file.rules.yaml#N` (N counts from 1 at the top of the
file). A document with no `ruleset:` key is the same "not a rules document" error a single such file
gets; an empty document, such as a trailing `---`, is skipped. `LoadedFiles` and `FailedFiles` still
list files, not documents: an error in any document of a file, a `show:` column collision found
across the load included, lists the file as failed. A file that loaded cleanly before can now
report errors or duplicate ids from the documents that used to be ignored.
`RulesetDocumentLoader.Load` and `TryLoad`, which return one ruleset, now refuse a multi-document
stream with a diagnostic instead of reading its first document. No shipped ruleset uses `---`.

### Lowering failures are exclusions, and three shapes validation now rejects (0.14.0)

Same shape of break as "Two new hard errors reject rulesets that loaded under 0.10.0": a rules
directory that validated before can now fail validation, in exchange for a crash that went away.

A ruleset that resolved but could not be lowered used to throw. `for: match` and `for: each_team`
rulesets threw from `RuleChainBuilder.Build`; `for: each_player` ones threw from
`MaterializeNewPlayers` at the first player, which took the whole `Evaluate` down. `Build` now
lowers each ruleset on trial and drops the one that throws onto `BuildResult.ExcludedRulesets` with
one `build.lowering-failed` diagnostic (`BuildDiagnosticCodes.LoweringFailed`) carrying the
planner's message and the failing stat's position. A ruleset that reads an excluded one through
`use:` is excluded with it under `resolve.cross-ref.unknown-ruleset`. The rest of the set builds and
evaluates. `RulesetDiagnostics` still lists only composition diagnostics, so read
`ExcludedRulesets` for both. `DemoAnalysis.Build` lists composition exclusions first, then lowering
ones. A caller that drives `RuleChainBuilder.Build` directly now gets the lowering exclusions on its
result as well. The for: match `show: scoreboard` and highlight checks, and the subject-relative
read check, used to throw from `Build` and are now such exclusions. A `RuleChainBuilder` built with
no per-player entity providers skips the trial when a per-player ruleset reads an entity, since
every entity read fails to lower there, and keeps throwing at materialization as before.

Three shapes the planner never lowered are now resolve diagnostics, so `ValidateRulesets` reports
them before a demo is involved:

- `resolve.trigger.unsupported-for-kind`: a `net.<Message>` trigger on `capture` with
  `keep: list`, `min` or `max`, or on `streak`, `burst` or `bucket`.
- `resolve.while.unsupported`: a compound `while:` (an `and`/`or`, a `not`, or two `while:` gates
  from a define and its site); a value gate (a comparison that does not fold into the event
  condition, or a bare `round.alive.in_clutch`) on a net trigger; or a
  value gate on `capture keep: list|min|max`, `streak`, `burst` or `bucket`. A comparison over an
  entity read folds into the event condition and stays legal on every kind that threads one, net
  triggers included.
- `resolve.keep-list.element-type`: a `capture keep: list` whose element is not an int, instant or
  duration.

No shipped or example ruleset uses any of them, and output on the shipped rulesets does not move.

### `IOutputProjector` gained a run overload, and the scoreboard projects without snapshots (0.14.0)

`IOutputProjector` has a second member, `Project(AnalysisRun run, DemoDescriptor demo)`, with a
default body that projects `run.Snapshots` and throws `NotSupportedException` on a run without
them. Existing implementors compile and behave as before. An implementor that already declared a
public method with that signature now implements the interface member with it. The default is
reachable only through an `IOutputProjector` reference, not through the implementing class.

`PlayerGameStatsProjector` overrides it: on a run without snapshots it reads `AnalysisRun.FinalNodes`,
the same end-of-match state the final snapshot row holds, so a bare run's scoreboard matches a
snapshot run's row for row. A bare run that dispatched no message gets the schema-only table, as a
snapshot run with no rows does. `PlayerRoundStatsProjector` still needs snapshots.

### A decode meter replaces counting at the call site (0.14.0)

`EntityTracker` gained one additive property, `Metered` (default `true`). It gates a new Parser
Meter, `CS2DemoKit.Parser.Entities`, whose single counter `parser.entity_decode.started` adds one
the first time a metered tracker folds a frame. `CS2DemoKit.Analysis.Evaluator` gained a sibling
counter, `analysis.entity_scan.started`, one per `EntityChangeScanner.BeginEvaluation` regardless of
worker count. A host that used to wrap every walk seam to count decodes reads these two counters
instead and sums them; see [`profiling.md`](profiling.md#runtime-sources-always-shipped-near-free-when-off).

Every tracker a rules run builds (`EntityStateLayer`'s bootstrap, in CS2DemoKit.Analysis) sets
`Metered = false`, so a run counts once on the Analysis counter and not at all on the Parser one.
`PositionSampler.Walk`, `ProjectileSampler.Walk` and a bare `new EntityTracker()` replay keep
`Metered` at its default and each count once on the Parser counter.

### Shot angles are rounded and the same on every OS (0.14.0)

`ShotEnrichmentEdge.AngleDeltaDegrees` computes the angle as `atan2(|a x b|, a.b)` instead of
`acos(a.b)` and rounds it to `ShotEnrichmentEdge.AngleDecimals` (9, new) decimal places. It feeds
`turn_degrees`, `travel_from_spot_deg` and `spray_residual_deg`, which now give the same digits on
Windows and macOS and read exactly 0 for identical views. Values move by at most about 1e-6
degrees, the noise acos added near zero turn. Through 0.13.0 the last digit could differ by OS,
which moved a rules-output digest between machines. `flick_error_deg` subtracts an unrounded chest
angle from travel, so it can still differ by OS.

### The entity digest carries projectile rows (0.14.0)

`CS2DemoKit.Analysis.Observation.ProjectileRow` (new) is one grenade projectile of the five
`GrenadeProjectileClasses` as the per-frame entity digest read it at the end of a frame: the
`ProjectileSample` fields without the walk's bookkeeping, plus the projectile's team, a smoke's
`m_nSmokeEffectTickBegin` and `m_vSmokeDetonationPos`, and a molotov's `m_bIsIncGrenade`.
`m_nExplodeEffectTickBegin` is not on it yet. The digest
records rows only for the classes a run declares, the scanner derives created, removed and the
live set from them on the consume side (one continuous diff, so a pipelined worker re-primed at a
checkpoint cannot report a projectile it just met as created), and the thrower is held from its
first resolution as the sampler holds it. Nothing in the public surface declares a class yet; the
frame observer that does lands later in 0.14.0. With nothing declared the digest, the goldens and
the rules output are byte-identical to 0.13.0, which `PipelinedDigestEquivalenceTests`,
`ProjectileDigestParityTests` (the rows against `ProjectileSampler.Walk` at stride 1) and the
golden suites pin.

`PositionUtil.CellToWorld(EntityState, bool rejectZeroCell)` is a new public Parser overload: the
read `ProjectileSampler` makes, which refuses a zero cell index. The one-argument overload is
unchanged.

### Two projectile events (0.14.0)

`ProjectileCreatedEvent` and `ProjectileRemovedEvent` (new, `CS2DemoKit.Analysis.Events`) are
synthesized from the digest's projectile rows, registered as `projectile_created` and
`projectile_removed`, and bound on every shipped profile through two new public virtuals,
`DemoSourceProfile.ProjectileCreated` and `ProjectileRemoved`, which `Cs2GotvProfile` overrides. A
custom profile that does not derive from it binds neither, and both views are unavailable on it. The catalog gains both events (`unmeasured`) and
two views, `projectile_thrown` and `projectile_landed`, with facets `class`, `x`, `y`, `z` and, on
landing, `bounces`. Created waits for the thrower to resolve, the `molotov_thrown` rule, so a
`CMolotovProjectile` fires both on the same frame with the same slot; removed fires for every
projectile, with `PlayerSlot = -1` when the thrower never resolved. A position that was not readable
is NaN. Both events carry the frame clock in all three tick slots.

A subscription to either event, through a view or `raw.`, turns the digest's rows on for all five
classes; nothing narrows the set to the classes a `match:` names yet. With no subscription the
digest, the goldens and the rules output are unchanged. `EntityIntegrationTests` pins the counts
against `ProjectileSampler.Walk`, `PipelinedDigestEquivalenceTests` the event stream at the
sequential and default caps, and `ProjectileEventRulesTests` the activation on both run paths.
`molotov_thrown` is unchanged.

### The per-pawn fold moved into the frame, and a frame observer reads it (0.14.0)

`AnalysisOptions` gains `FrameObserver`, `ObservedProviders` and `ObservedProjectileClasses`.
`IFrameObserver.OnFrame(FrameView)` (new, `CS2DemoKit.Analysis.Observation`) is called once per
frame on the evaluation thread after the frame's post-frame messages and cadence steps, and
`Finish` after the last frame; a throwing observer aborts the run. `FrameView` is one instance per run, readable only inside
`OnFrame` (every read but `Generation` throws outside it): `Frame`, `FrameIndex`, `Tick` (the frame
clock), `Projectiles`, `Created` and `Removed` as `ReadOnlySpan<ProjectileRow>`, `Team(slot)`, and
the declared providers by name or through an `ObservedProvider` handle from `FrameView.Provider`
(`Read`, `TryReadInt`, `TryReadFloat`, `TryReadString`). The handle reads skip the name lookup,
which at seven columns and 64 slots a frame was most of the read.

A declared provider activates its digest column as a rule reference would; a name no registered
provider carries throws at `Build`, and an undeclared name read inside `OnFrame` throws. Declared
projectile classes carry their rows alone; a `projectile_created` or `projectile_removed`
subscription still widens the rows to all five. `RuleChainBuilder`'s constructor gains the two
lists as optional trailing parameters.

The per-pawn fold that fed the pre-frame snapshot ran at the start of frame N+1's consume; it now
runs inside frame N, from the new public `EntityChangeScanner.CompleteFrame`, which the evaluator
calls right after the frame's wire messages and before its post-frame block. The rule it sets: a
trigger that is a wire message reads the state from before its own frame's PacketEntities, as
before, because a frame's game events precede its PacketEntities on the wire (on the five
matchmaking benchmark demos, in every frame that carries one but the first full packet). A trigger the engine raises from
frame N reads frame N's folded cells: `round_decided`, the `round_freeze_end` synthesized for a
round decided in freeze time, cadence steps and the observer. Through 0.13.0 a `player.*` read on
`round_decided` or on that synthesized freeze end saw frame N-1, and so did the freeze-end economy
sample (the `round.team` and `round.enemies` `equipment` and `money` reads) on it; those can
move. No shipped ruleset reads `player.*` on either, but `round_facts` captures its freeze-end
`equipment`, `money` and `enemy_equipment` columns there. `player.cmd.*` keeps reading the frame's
commands at a wire event; `RULES_AUTHORING.md` lists it as the exception.

The synthesized entity events (`projectile_created`, `projectile_removed`, `molotov_thrown`,
`enemy_spotted`, `player_team_observed` and the singleton change markers) dispatch after the fold
too, between the frame's wire messages and `round_decided`, where they used to run before the wire
messages. They are raised from the frame's own digest, so a `player.*` or `thrower.*` read on one
now sees the frame the payload describes: `thrower.pos_x` and `projectile.pos_x` on
`projectile_created` are the same frame, and a `thrower.pos_x@-N` look-back counts back from it. A
wire event on the removal frame (a detonate) now reaches a projectile instance before
`projectile_removed` finalizes it. Through the previous 0.14 prereleases these reads saw frame N-1.
The 15 rules-output goldens and `StatParityTests` do not move; `InFrameReadPointTests` pins a
`thrower.pos_x` capture on `projectile_created` against the observer's read of the created frame.

The decode-compromise latch sets at the same digest. A caller that polls `AdvanceAndPollAt` without
calling `CompleteFrame` gets the fold at the next poll, as before. `GetPreFrameValue` documents both
points. The digest, the goldens and the rules output do not move: `ForwardPathParityTests`,
`BareScanParityTests`, `RulesOutputGoldenTests` and `StatParityTests` pin them.
`FrameViewPawnReadTests` pins the observer's read against the next frame's first edge;
`InFrameReadPointTests` pins a cadence capture against the observer's read of the step's frame
(sample and one benchmark demo) and `player_hurt` reading the victim's health before the hit;
`ProjectileDigestParityTests` pins the observer's stream against `ProjectileSampler.Walk`, and
`PipelinedDigestEquivalenceTests` the observer at the sequential and default caps.

### A new per-player provider shifts the digest again (0.14.0)

`entity.pawn.is_walking` (`player.is_walking`, bool) reads `m_bIsWalking` and sits after the angle
columns and immediately before the position trio in both registries. `pos_x`, `pos_y` and `pos_z`
each move by one in the per-pawn digest layout; the per-pawn fold fixtures moved for it. No API
changes: a consumer that reads digest columns by provider name is unaffected, and one that indexes
by position needs to rebuild its index, for the same reason as the 0.13.0 "Singleton reads build,
and a new per-player column shifts the digest" entry above.

### Liveness and pawn order for a frame observer (0.14.0)

`entity.pawn.is_alive` (`player.is_alive`, bool) is `PawnLookup.IsAlive` for every controller-bound
pawn, false included, so a dead slot reads dead through `FrameView` instead of keeping its last
health. `entity.pawn.entity_index` (`player.entity_index`, int) is the pawn's entity index, the order
`PositionSampler.Walk` visits pawns in. Both sit after `is_walking`, before the position trio, which
moves by two more; the per-pawn fold fixtures moved for it. Both are computed, so schema validation
checks only that `m_lifeState` and `m_hController` exist. `FrameViewLivenessOrderTests` pins both
against the walk at the end of every tick run; frames earlier in a tick run see the run's end state,
as every observer read does.

### Per-side team reads, and a capture with no `on:` (0.14.0)

`entity.team.score` and `entity.team.clan_name` (`team.score`, `team.clan_name`) are the first
providers with catalog scope `perTeam`: one `GenericSideFieldProvider` per spec and side in
`EntityValueProviderRegistry.CreateDefault()`, registered as `entity.team.score@2` and so on after
the game-rules singletons, each with its own marker. `CatalogProvider.Scope` is a string, so the new
value breaks nothing at compile time; a consumer that switches on it needs the third arm.

A `capture:` with no `on:` used to resolve to nothing without a diagnostic. It now lowers for a bare
`team.*` read `per: match` kept last (a node written by the provider's change events and re-seeded at
`begin_new_match`), and any other shape is `resolve.trigger.unsupported-for-kind` at validation.
No shipped ruleset reads them, so no golden moves; the round facts example gains a `team_final`
table that does.

### Cadence triggers (0.14.0)

A ruleset can declare `cadences:` and trigger a stat on `cadence.<id>`: one fire per period on the
frame clock, anchored on the profile's `$round_freeze_end`. Additive surface: `CadenceDef`,
`CadenceAnchor` and `CadenceStop` (new, `CS2DemoKit.Analysis.RulesetsV2.Model`);
`RulesetDoc.Cadences`, `CheckedRuleset.Cadences` and `BuildResult.Cadences` as init properties;
`CadenceTickEvent` (new, `CS2DemoKit.Analysis.Events`), registered as `cadence_tick` and bound through
the new public virtual `DemoSourceProfile.CadenceTick`, which `Cs2GotvProfile` overrides, so a custom
profile that does not derive from it has no `cadence_tick` view; and
`RulesetDiagnosticCodes.BadCadence` (`ruleset.bad-cadence`). `TriggerRefKind` gains `Cadence`: a
consumer `switch` over it with no default arm stops compiling. The catalog gains the event
(`unmeasured`) and the `cadence_tick` view, and the schema a `cadences:` block.

`cadence.<id>` lowers to the `cadence_tick` view with the trigger condition
`event.Cadence == "<id>:<ticks>:<anchor>:<until>"`, so the period enters the stat hash through the
existing trigger row and two rulesets that reuse an id with different periods never share a stat.
A ruleset with no cadence hashes as before, which `RulesV2HasherTests` and
`RulesetV2PlannerHashTests` pin, and builds no scheduler. The stop disarms the cadence before its
frame drains, so a step whose first frame at or after its due tick is the stop's frame never fires,
whether it was due exactly on the close or carried there by a frame gap. On a gapless frame stream a
round's step count is `floor((close - freeze_end) / period) + 1`, less one when the close lands
exactly on a due tick. A step dispatches after the frame's per-pawn fold, so `player.*` on a step
reads the state at the end of the frame it fired on, the frame observer's read of that frame. `FrameTickTests.CadenceTick_FiresOncePerPeriod_OnFrameClock` pins the ticks and
steps on both run paths against the sample's frames.

### Event tables project without snapshots, and per-player rows carry steam_id (0.14.0)

A `show:` table can be `per: player_event`, `team_event` or `match_event` with an `on:` trigger: one
row per firing, columns read right after the firing message, with `round_number`, `tick` (frame
clock, listed in `ColumnClocks`) and, on player rows, `steam_id` as a decimal string. Additive
surface: `OutputScope.PerPlayerPerEvent`, `PerTeamPerEvent` and `PerMatchPerEvent` (a consumer
`switch` over `OutputScope` with no default arm stops compiling); `OutputDef.Trigger` and
`TableDef.On` / `TableDef.OnPosition` as init properties; `EventTableSequence` (new,
`CS2DemoKit.Analysis.RulesetsV2.Resolve`); `ShowReferenceValidator.Validate(CheckedRuleset,
CatalogRoot?)`; and `ResolveDiagnosticCodes.ShowEventTableTrigger`
(`resolve.show.event-table-trigger`) and `ShowEventTableFrequency`
(`resolve.show.event-table-frequency`). The schema gains the three grains and the table `on:`.

Each event table resolves with one extra stat, a match-scoped `count:` of its trigger under the
reserved id `#seq_<table>`, which is the row key; a host that lists `CheckedRuleset.Stats` sees it and
can drop it with `EventTableSequence.IsSequenceStat`. A ruleset with no event table hashes and builds
as before, and output on the shipped rulesets does not move. `ProjectConfiguredOutputs` on a run
without snapshots still throws only for a v1 `PerEvent` output.

`per: player_round` and `per: player_match` rows carry `steam_id` too, between `player_name` and
`team`, so every per-player `show:` table keys by SteamID64. A v1 per-player output may declare it.
This moves the `dims=` line and hash of all 15 rules-output digests, re-recorded in their own commit;
StatParity and the rules-v2 fixtures do not move. The built-in projectors are unchanged.

### Player commands and look-back reads (0.14.0)

`player.cmd.buttons` (long), `player.cmd.forward`, `player.cmd.left`, `player.cmd.view_pitch`,
`player.cmd.view_yaw` (float) and `player.cmd.tick` (int, `base.client_tick`) read the player's
latest user command. They are `IPerPlayerCommandProvider`s (new, `CS2DemoKit.Analysis.Plugins`,
with the built-in set on `UserCommandProviders`), catalog scope `perPlayerCommand` under the names
`usercmd.*`, and have no digest column, so the per-pawn layout and its fixtures do not move. A build
that reads one gives its scanner a `UserCmdReconstructor` the evaluator resets per run and advances
before each frame's poll, served through the new public `EntityChangeScanner.GetCommandValue`.
That reconstructor runs with the new `UserCmdReconstructor.OnDemand` (init property): the walk
only queues each frame's payload location and a slot is rebuilt from the queued frames when
`Current` reads it, so the lane costs nothing measurable on `eval_ms` rather than doubling it; the
instance a read returns is updated in place by later rebuilds, so copy what you keep.
`OnDemandFrameBound` (settable, default `DefaultOnDemandFrameBound` = 4096) caps the queue for a
streaming source, where a queued frame pins its payload block; the evaluator lifts it for a
retained one. The eager mode is unchanged.
`AnalysisOptions.DecodeUserCommands` and `BuildResult.DecodesUserCommands` (init properties) turn the
lane on for an observer, which reads `FrameView.Command(slot)`; that read throws when the run decodes
no commands. `PlanDecode` adds `MessageCategories.UserCmds` for either. A command read sees the
frame's own commands, one frame later than an entity read. The `ExpressionCompiler` now coerces
`long` against `int`. `UserCommandLaneCorpusTests` checks `player.cmd.tick` and a
`player.cmd.buttons` gate at an 8-tick cadence against an independent rebuild, on both paths.

`player.pos_x@-8` reads a per-player entity value N ticks back on the frame clock, N from 1 to 64.
Additive surface in `CS2DemoKit.Analysis.Rules`: `TokenKind.LookBack` (appended after
`EndOfInput`), `ReferenceNode.LookBackTicks`, `ReferenceNode.MaxLookBackTicks`, a
`ReferenceNode(segments, lookBackTicks, span)` constructor, `ReferenceNode.WithLookBack`,
`ResolvedReference.LookBackTicks`, and the codes `lex.invalid-look-back`, `parse.look-back-range`,
`parse.look-back-target` and `check.look-back-stat`. In the engine: `EntityProviderReference.LookBackTicks`,
`EntityChangeScanner.GetPreFrameValueAt`, and `resolve.look-back.unsupported`. A look-back writes
` @-N` into its canonical `(ref ...)` form, so it hashes apart from the plain read; a reference
without one canonicalizes exactly as before, so no hash or golden moves. `CheckedExpression.References`
lists a path once per look-back it is read with. The scanner keeps a ring of change points per slot
for each column a build looks back on, and nothing for a build that does not. Look-back is served at
`where:` and event-triggered values only, on the ruleset player's per-player entity reads;
`LookBackCorpusTests` checks `player.pos_x@-8` at an 8-tick cadence against the plain capture eight
ticks earlier, on both paths.

### A projectile scope (0.14.0)

`for: each_projectile` instantiates a ruleset once per grenade projectile, from `projectile_created`
to `projectile_removed`. Additive surface: `RulesetScope.EachProjectile`, `ScopeAxis.Projectile`
(hashed as `projectile`, so only a ruleset in the scope carries it) and `OutputScope.PerProjectile`,
each appended after the last value (a consumer `switch` with no default arm stops compiling);
`ProjectileNodeTemplate` with `MaterializedProjectile`, `StateGraph.AddProjectileTemplate`,
`ProjectileRecord`, `StateGraphEvaluator.ProjectileRecords`, `AnalysisRun.Projectiles`,
`ConfiguredOutputProjector.Projectiles`, `ShowLowering.PerProjectileDimensions`,
`ShowReferenceValidator.ProjectileGrain`, `CatalogScopeAdapter.Projectile`, `.ProjectileMembers`,
`.ProjectileRoot` and `.ThrowerRole`, and `ResolveDiagnosticCodes.ProjectileScopeUnsupported`
(`resolve.projectile-scope.unsupported`). The schema's `for:` gains `each_projectile` and a table's
`per:` gains `projectile`. The catalog does not move: `projectile.*` members are loader-injected
symbols, like `team.side`.

The resolver puts `projectile.*` and the `thrower` role in scope in every expression slot of such a
ruleset, resolving `thrower.<member>` as the thrower's per-player provider read at the subject's
slot; every stat lands on the projectile axis. A capture with no `on:` takes a bare `projectile.*`
read kept first (sampled when the instance materializes) or last (the pull node itself, read at
removal). Highlights, `tally`, `streak`, `burst`, `bucket`, `rate`, a `flag:` with no trigger and a
live `compute:` are refused; nothing may read a projectile ruleset, and it reads only a `for: match`
ruleset, in `compute:`. A projectile ruleset alone switches the projectile rows and events on.

The builder registers a second template family: one factory call per projectile lowers the stats
with the projectile as the subject, compiled interpreted, and trial-materializes once at build so a
lowering failure is an exclusion there. The evaluator materializes on `projectile_created` before
the message's edges run and, after `projectile_removed` settles, samples the instance's qualified
nodes into a `ProjectileRecord` and releases its edges; an instance still live at the end of the run
is recorded then. Instance nodes never join the snapshot node list, so a snapshot row does not widen
per grenade, and both paths project the `per: projectile` table from the same records, with
`created_tick` and `removed_tick` in `ColumnClocks`. Row dimensions: `match_id`, `map`,
`round_number`, `first_seen_tick`, `created_tick`, `removed_tick`, `removed`, `entity_index`,
`serial`, `player_slot`, `player_name`, `steam_id`, `team` (the spawn and removed columns are
below).

`ExpressionCompiler.CompileEventValueSelector` now reads a bool-typed expression captured into a
numeric node as 1 or 0; before, the build threw on the missing coercion. No shipped ruleset uses the
scope, so no hash, digest or fixture moves. `ProjectileScopeTests` checks the grenade row shape on
the sample demo on both paths against the parser's `ProjectileSampler`.

### The lens pins `CS2OpenDev.Sdk.Entities` 1.2.0 and binds five more fields (0.14.0)

The pin moves from 1.1.3 to 1.2.0, so a consumer that also references the SDK package directly
must move with it. 1.2.0 curates `m_fFlags` and `m_pMovementServices.m_bDucked` on
`CCSPlayerPawn`, `m_iCoachingTeam` on `CCSPlayerController`, `m_flThrowStrength` on
`CBaseCSGrenade` and `m_nExplodeEffectTickBegin` on `CBaseCSGrenadeProjectile`. The regenerated
lens has 751 rules on 61 classes (735 before; the grenade and projectile fields repeat on every
derived class), and `GeneratedLensRegistry.LensHash` is now
`sha256:8d2d061954ecee9009123114f37679aa8471faae546b104b4b8f028071feb294`. The SDK's own
`EntityWrapperRegistry.LensHash` is a different hash over the SDK's state and reads
`sha256:1fa558b39fef18823e699444e4054ee153b4750782a0df5a1926b92e19b014bf`.

The five fields decode onto the int and float lanes instead of the unlensed fallback dictionary,
which the analysis engine leaves off, so `EntityState.TryGetValue` now returns them where it
returned nothing there: a boxed `int` for the flags, ducked, coaching team and explode tick, a
boxed `float` for throw strength. Lane slots after a new field on the same class shift, so a slot
number read from 0.13.0's lens is stale. No shipped read changes, and the goldens do not move.

The SDK wrappers read `CSPlayerPawn.Flags` as `int?` and `BaseCSGrenade.ThrowStrength` as
`float?`, null when the field was never received; the other three default to 0.

### Pawn flags, throw strength and the explode tick (0.14.0)

Reads of three fields the 1.2.0 lens binds. `entity.pawn.flags` (`player.flags`, int) is `m_fFlags`;
`entity.pawn.on_ground` and `entity.pawn.ducking` (bool) are its `FL_ONGROUND` and `FL_DUCKING`
bits, computed off the same leaf by `PawnFlagBitProvider`, since the rules language has no bitwise
operators; `entity.weapon.throw_strength` (`player.weapon_throw_strength`, float) is the
active-weapon hop to `m_flThrowStrength`. The four sit after `entity_index`, before the position
trio, which moves by four more; the per-pawn fold fixtures moved for it. A non-grenade weapon reads
no value, so the pre-frame snapshot keeps the last grenade's strength: 36,780 slot-frames on the
sample demo. `PawnFlagsObserverTests` pins the bits against the flags and the strength against the
active weapon class at both caps.

`ProjectileRow.ExplodeEffectTickBegin` (`int?`, an `init` property) carries
`m_nExplodeEffectTickBegin` on the server-boot clock, and `projectile.explode_effect_tick` reads it,
0 until detonation. On the sample demo every removed HE carries one inside its own life once
`ServerStartTick` is subtracted, and every flash reads 0 at removal; `ProjectileExplodeTickTests` pins the
HE and the `keep: last` read. No shipped ruleset reads any of these, so the rules-output goldens
do not move. `eval_ms`, pawn half (`flags` and `throw_strength`) isolated from the explode tick:
median +8.3% over 5 demos, same build lane off against on, inside the +10% budget. The explode
tick reads under `for: each_projectile`, whose scope cost is not in that row; it was not
isolated on its own. All three reads together, derived as the joint reading minus coach's, come
to about +9.1% (`docs/perf/baseline.md`, "Pawn flags, throw strength, the explode tick and the
coaching team").

### Coaching team (0.14.0)

`entity.controller.coaching_team` (`player.coaching_team`, int) is `m_iCoachingTeam`, bound by the
1.2.0 lens: 0 for a player, else the side coached. `ControllerFieldProvider` reads it off the
controller at entity index slot + 1, not through a pawn's `m_hController`, because the pawn sweep
visits only `CCSPlayerPawn`. A slot with a controller and no pawn row gets a row of that column
alone, so the column reads whether or not a pawn is bound. Whether a coach has a player pawn at all
is not measured. It sits after `throw_strength`, before the position trio; the per-pawn
fold fixtures moved by 10 cells for the column, then by 2 rows and 2 cells for slots 10 and 11 of
the sample, which have a controller and no player pawn. Both are CSTV, so whether a pawnless slot
that is not CSTV becomes an `each_player` subject is not measured either. The sample has no coach, so
`TeamBindingViewTests` pins a present 0 on every controller there, those two included. The arm on
`furia-vs-vitality-m1-mirage.dem` compares the column with the controller at slot + 1 on the last
frame, but that demo and the six other tournament demos on hand hold `m_iCoachingTeam` 0 on every
controller on every frame, so it checks that no coach is read and skips: the non-zero path is
unverified. The rules-output goldens
do not move. `eval_ms`, same build lane off against on: median +1.3% over 5 demos, inside the
base-against-base noise floor in `docs/perf/baseline.md` (max 4.2%). Within noise; the numbers are
under "Pawn flags, throw strength, the explode tick and the coaching team" there.

### `player.team` lowers at every site (0.14.0)

`player.team` resolved only in an event condition, through `PlayerContextIndex.GetCurrentTeam`. A
value selector (`capture:` in every `keep:` mode, `sum:`, a bucket `value:`) had no team binding and
threw `Unknown player member: team`; `while:`, `flag: when:` and `compute:` resolve against graph
nodes and found none. Every `for: each_player` template now carries an internal `PlayerTeamNode`
per player that reads the same index, and two edges that mark it written on `player_team` and on the
synthesized `player_team_observed`, so a `when:` over it recomputes on the change. It is excluded
from snapshots and from the match-restart restore. A player template gains those two edges
(`ShippedGotv_DescriptorCounts`: 174 to 176). The rules-output goldens and `StatParityTests` do not
move.

The index needs no per-frame read. A throwaway probe over the 5 matchmaking and 7 tournament demos
on hand and the 15 under `demos/` compared the event-fed team with the controller's `m_iTeamNum` on
every frame: every 2 to 3 and 3 to 2 change of a controller came with a `player_team` for that slot
in the same frame, and no slot on 2 or 3 differed on any frame. That is the halftime swap on all 27
and the overtime swap on the three of the 15 that reach overtime (20 changes each). Disconnects (up to
10 per demo) change no team. A player's first team has no event on matchmaking demos; the existing
`player_team_observed` seed covers it. A coach, a spectator or CSTV (controller team 0 or 1) never
gets a `player_team` to 2 or 3 and is not on a side either way.

### Table rows report the team of their moment (0.14.0)

`ConfiguredOutputProjector` filled every per-player row's `team` from `DemoDescriptor.Players`,
whose team is the slot's last `player_team`. A `player_round` row now reads a per-player round-scoped
node latched at each `round_freeze_end` (`PlayerRoundTeamEdge`), and a `player_event` row reads the
player's `PlayerTeamNode` at the firing, on the snapshot and the bare path alike. The round sample
is the state just before the next freeze end, so reading the live team there would put the last
round of each half on the next half's side. `player_match` rows keep the roster team, as does a row
whose player had not been seen at a freeze end yet. `PlayerTeamNode` is now tracked in snapshots,
and each player gains the round node, so a snapshot row is two cells wider per player. The shipped
player template gains one edge (176 to 177).

The rules-output goldens move for this, in their own commit: the `[nodes]` section gains the two
nodes per player, and `post_plant_double`'s `player_round` rows change `team` on every round the
player spent on the side they did not finish on: the first half of a regulation match, and rounds
13 to 27 of the three overtime matches. With the team masked, every table row of all 15 renderings
is unchanged. `StatParityTests` do not move.

### Sequential decode resyncs after a dropped snapshot (0.14.0)

`EntityTracker` gains `SnapshotResyncCount` (`int`, read-only): how many times sequential playback
replaced its entity state from a `DEM_FullPacket` because a `svc_PacketEntities` delta named a base
tick it never applied. `ProcessFrame` skips each full packet's `PacketEntities` as redundant, which
holds only while the delta chain is whole. The seven tournament demos on hand each drop the
`cs_intermission` tick's snapshot; through 0.13.0 the tracker kept applying later deltas to the
pre-gap state, so a field the dropped snapshot changed (`CCSTeam.m_iScore` included) stayed stale to
the end, and deltas for entities the gap created were skipped. The parallel decode recovered only
when a chunk started at a later full packet, so a value could depend on the core count.

The tracker now follows `delta_from` against the last applied tick, latches on a mismatch, and at the
next full packet clears the entities, reloads the latest instance baseline and applies the full
packet, the steps a checkpoint prime takes. An entity the full packet re-enters with the class and
serial it already had raises `EntityUpdated`, not a second `EntityCreated`, but its slot holds a new
`EntityState`: a consumer that kept an instance across frames reads entities by index instead.
Values after that full packet move on demos with a break, and every decode path agrees on them; a
demo with no break decodes as before.

The `furia-vs-vitality-m1-mirage` entity-field golden moved for this in its own commit: its last
row (tick 350000) now holds the full packet's state, `TotalRoundsPlayed` 23 to 24, `GamePhase` 3 to
5, and every controller's `Account` and `PendingTeamNum`. The rules-output goldens and
`StatParityTests` do not move. `SnapshotChainTests` pins the chain check;
`SnapshotResyncCorpusTests` pins, on the tournament demos under `CS2DEMOKIT_CORPUS_DIR`, that the
sequential tracker at the resync frame equals one primed from the same full packet and stays equal
to the end with no entity created twice; `InstanceBaselineSourceTests` pins the baseline source a
re-primed chunk worker resyncs from; and
`DemoParserTests.EntityTracker_FuriaMirage_NoPhantomGameRulesProxyCreations` now asserts exactly
one `CCSGameRulesProxy` creation, demofile-net's count.

### Projectile rows carry the spawn, the smoke cloud and whether they were removed (0.14.0)

`ProjectileCreatedEvent` and `ProjectileRemovedEvent` gain a trailing positional `FirstSeenTick`:
the frame-clock tick the projectile first appeared on, which is the created tick unless the event
waited for the thrower, and which the removed event carries for a projectile that never fired
created. The catalog gains the field on both events. `ProjectileRecord` gains `FirstSeenTick`
between `Team` and `CreatedTick`, and `ProjectileNodeTemplate`'s factory and `Materialize` take the
tick after the row; each is a positional change, so a caller constructing one stops compiling.
`CatalogScopeAdapter.ProjectileMembers` gains `first_seen_tick` (int) and `smoke_detonation_x`,
`_y`, `_z` (float, `m_vSmokeDetonationPos`, NaN until a smoke pops and on every other class).
`ShowLowering.PerProjectileDimensions` gains `first_seen_tick` (frame clock, in `ColumnClocks`) and
`removed` (bool); a consumer that read the dimension list positionally moves. A capture of
`projectile.first_seen_tick` is classified on the frame clock and one of `explode_effect_tick` or
`smoke_effect_tick` on the server clock, where before no projectile member carried a clock.

No shipped ruleset uses the scope, so no hash, digest or fixture moves. `ProjectileScopeTests`
pins `first_seen_tick` against `ProjectileSampler`'s first sample, the `removed` flag against the
removed event, and a detonation position on the sample's popped smokes.

### A decoy's start and an inferno's lighting have views (0.14.0)

`EventRegistry` gains `decoy_started` (`DecoyStartedEvent`, from the SDK's game events), and
`DemoSourceProfile` a public virtual `DecoyStarted`, which `Cs2GotvProfile` binds to the wire event;
a custom profile that does not derive from it leaves the view unavailable. The catalog gains the
event (`perMatch`, 15 at most on the measured corpus) and two views, `decoy_started` and
`inferno_started` (over `inferno_startburn`, logical `inferno_start`), each `binding: none` with
facets `entity_id`, `x`, `y`, `z`, and `pawn` on the decoy, because `decoy_started`'s `userid` is a
`player_pawn` field whose only wire key is the pawn handle, never a controller slot. The editor
schema is regenerated for the two view names. No shipped ruleset reads either, so no hash, digest
or fixture moves. `GrenadeBurstViewTests` pins both views' `match_event` rows against the wire on
the reference demo and joins each decoy to a live decoy projectile row by entity index.

### A projectile row knows when it last moved (0.14.0)

`CatalogScopeAdapter.ProjectileMembers` gains `last_moved_tick` (int): the frame-clock tick the
projectile's position last changed by more than `ProjectileLifecycle.MovedUnits` (0.1 units)
between two consecutive rows, the spawn tick until it first does. The lifecycle keeps the tick per
live row (`TrackMovement`, `LiveLastMoved`, `RemovedLastMoved`, and `Step` takes the frame tick)
only for a build whose rulesets declare a read of the member, so a run that reads nothing compares
nothing. A capture of it is classified on the frame clock. No shipped ruleset reads it, so no hash,
digest or fixture moves. `ProjectileLifecycleTests` pins the threshold, the unreadable-position
case and the removed row's carry on hand-built rows; `ProjectileLastMovedTests` pins the member
kept last against `ProjectileSampler`'s consecutive samples on the sample demo, on both paths.

### The command lane keeps a jump and a coverage history (0.14.0)

`UserCmdReconstructor` gains `TrackInputs` (init property), `LastJumpTick(slot)` (the frame-clock
tick `IN_JUMP` last rose on, against the slot's previous command or in a sub-tick move step, -1
before the first), `Coverage(slot)` (the slot's commands over the last `CoverageTicks` = 64 frame
ticks, over 64, capped at 1) and the constant. Both throw without `TrackInputs`. With it and
`OnDemand` set, nothing is queued: each frame's commands are applied to their slots in place as the
frame arrives, which is what a reader polling every slot each frame already cost; the eager mode is
unchanged. Snapshots in a `DEM_FullPacket` prime the button baseline and count for neither fact.

`IPerPlayerCommandProvider` gains two default-implemented members: `ReadsInputHistory` (false) and
`Read(UserCmdReconstructor, int)`, which reads the slot's latest command through `Read(CSGOUserCmdPB)`.
`UserCommandProviders` gains `LastJumpTick` (`usercmd.last_jump_tick`, int) and `Coverage`
(`usercmd.coverage`, float), both answering true to the first and reading the lane through the
second; `All` lists eight. `EntityChangeScanner.GetCommandValue` reads through the new overload, and
the builder sets `TrackInputs` on the lane when a ruleset reads a provider that needs it, so a run
reading only the six field providers tracks nothing. In a `for: each_projectile` ruleset
`thrower.cmd.<member>` resolves to the same providers at the instance's slot:
`CatalogScopeAdapter.ThrowerNamespace()` (new) carries a `cmd` namespace beside the per-player
members, `CatalogScopeAdapter.CommandMember` names the segment, and the resolver lowers the read as
`player.cmd.*` is lowered. A look-back on a command read stays refused. A capture of
`player.cmd.last_jump_tick` or `thrower.cmd.last_jump_tick` is classified on the frame clock. The
catalog gains the two providers with notes; the editor schema is regenerated for them. The
jump-throw recipe the `last_jump_tick` note and the authoring docs give is bounded on both
sides, `first_seen_tick - 27` to `first_seen_tick`: `projectile_created` can fire after the spawn,
and a press in between is a jump after the release.

`DemoTestHelper.FindDemoPath(name)` now searches the corpus folder's subfolders too, so
`CS2DEMOKIT_CORPUS_DIR` can name a tree holding several sets.

No shipped ruleset reads a command, so no hash, digest or fixture moves. `UserCmdInputHistoryTests`
pins the rise rule, the sub-tick press, the snapshot baseline, the coverage window and the throw
without `TrackInputs` on synthetic frames; `UserCmdFixtureTests` replays the committed delta window
through the lane against an eager rebuild; `RulesetV2ProjectileScopeTests` pins the `thrower.cmd.*`
resolution; `ThrowerCommandLaneTests` pins both reads on `projectile_created` against a walker's
jump-throw decision on the reference demo and a tournament demo, on both paths. No demo on the
machine carries delta-encoded commands as a whole match, so the delta path is covered by the fixture
window only.

### A grenade release has a view with a measured rate of its own (0.14.0)

`views.yaml` gains `grenade_released`: `weapon_fire` with `binding: actor_slot` on the thrower
(`UserId`), a `weapon` facet, the baked filter `event.Weapon in [...]` over the six grenade weapons,
and the new key `rate: measured`. That key gives a view its own frequency class: the generator's
`--measure` folds the corpus through the view's baked filters (`BakedFilter`, new in the generator,
a small evaluator over event fields, literals, comparisons, `in`, `and`, `or` and `not` that rejects
any other form at every regen) and records the max firings per demo under `viewMaxPerDemo` in
`frequency-baseline.json`; `FrequencyBaseline.Measure` takes the measured views and
`ClassifyView` classes them on the event thresholds. The committed baseline moves by that one entry
(353 on the corpus, `perRound`); every event count is as before. `--measure` reads
`demos/benchmarks` under the repo, else the `benchmarks` folder under `CS2DEMOKIT_CORPUS_DIR`.
`CatalogView` gains a trailing `FrequencyClass` (null for every other view, so their JSON does not
move), and `ShowReferenceValidator` reads it before the sequence stat's concrete events: a measured
view classed `perMatch` or `perRound` passes, one classed `perTick`, `frequent` or `unmeasured` is
refused under its own name, and a view with no class of its own is judged by its events as before.
The schema hover for the view's `match:` block names the measured rate. The catalog and schema are
regenerated.

`V1ExpressionWriter` lowers `x in [a, b]` to `((x == a) || (x == b))` and `x in []` to `false`,
since the v1 grammar has no membership test; before this a `where:` or baked filter with a list
failed to lower. No shipped ruleset uses one, and the v2 hash is over the v2 form, so no hash,
digest or fixture moves. `InListLoweringTests` pins the text and compiles it; `BakedFilterTests`
pins the fold, its refusal of a form it does not cover, and that every shipped baked filter folds;
`ShowReferenceValidationTests` pins the view-first gate on a catalog variant; `GrenadeReleasedViewTests`
pins a `per: player_event` table on the view against the grenade `weapon_fire` events a walker
indexes, by frame tick and slot, on the sample on both paths and on the reference demo.

### Known performance (0.14.0)

Three engine rows miss their budgets and ship as accepted for this release: the frame observer's
per-player and projectiles-only arms and the `for: each_projectile` scope's `eval_ms`. The numbers
and the likely causes are in `docs/perf/baseline.md`, "The 0.14.0 release review"; candidate fixes
are tracked as an issue.

### Four economy columns shift the per-pawn digest (0.15.0)

The new per-player providers `entity.pawn.has_helmet`, `entity.pawn.has_defuser`,
`entity.controller.cash_spent` and `entity.controller.start_money` sit before the position trio in
both registries, so the column index of every provider after them moved by four in the per-pawn
digest layout. A consumer that indexes digest columns by position rather than by provider name needs
to rebuild its index; the per-pawn fold fixtures moved for the new columns. With the four filtered
out, the 0.14 fixtures pass unchanged.

### Synthesized purchase and timeout events need their providers (0.15.0)

`item_purchase` / `item_refund` are read off `entity.controller.cash_spent` and
`entity.controller.money`, and `timeout_started` / `timeout_ended` off the game rules' three timeout
flags (`entity.game.t_timeout_active`, `ct_timeout_active`, `technical_timeout`). Both default
registries carry them. A host that passes its own `PerPlayerEntityProviders` or `EntityProviders`
without them still builds: the events are not produced, and every stat that triggers on one gets a
`RulesetCoverageDiagnostic` naming the missing providers, rather than counting zero as if it were a
measurement. The row says whether the stat never fires or fires only on its other events. The two
counts (`entity.game.t_timeouts_left`, `ct_timeouts_left`) are optional: without one, the events
carry -1 for that side's timeouts left.

### Catalog extension rows (0.15.0)

`CatalogExtension` is new. `Create` refuses a row whose type a rule could not read: `long`, `uint`
and `ulong` on any row (the rules language has one integer type; a read does not widen those to it,
and `uint` and `ulong` meet no int operand at all; declare the provider as `int`), and on a
per-player row anything the per-pawn digest cannot store, which leaves `int`, `bool`, `float` and
`string`. Singleton rows also take `double`, a fractional value like `float`, and the narrow integer
widths `byte`, `sbyte`, `short` and `ushort`, which every read widens to `int`.

`HighlightConfigFingerprint.Compute` with an extension folds each row a stat or highlight reads into
that node's hash, and on into every highlight that depends on it, so remapping a rules path to
another provider invalidates exactly the highlights that read it. A highlight that reads no
extension row, and every highlight of a run with no extension, keeps its 0.14 hash; one that reads a
row no longer matches the builder's own node hash, which cannot see which provider a path lowers to.
Rows are hashed by name, scope, type and path: a host that changes what a provider reads while
keeping its name changes its own code, and has to invalidate its own cache.

### A YAML file the scanner cannot read is that file's error (0.15.0)

YamlDotNet's scanner throws `InvalidOperationException`, not `YamlException`, on some malformed flow
input (an unclosed `ruleset: [`). Through 0.14.1 that escaped `YamlConfigLoader.LoadDocuments` and
`TryLoadDirectory` and failed the whole load. It is now that file's `RuleConfigError` and a
`FailedFiles` entry with no line or column, and the other files still load;
`RulesetDocumentLoader.TryLoad` returns null for it. Only an exception from YamlDotNet's own parse is
caught this way: an `InvalidOperationException` from anywhere else in the load still propagates.

### 8-bit fields read the `fixed8` encoder (0.15.1)

Demos recorded since a CS2 update between 2026-11-11 and 2026-11-13 put `var_encoder = "fixed8"` on
every 8-bit field (`uint8`, `int8`, the 8-bit enums, and arrays and vectors of them). Through 0.15.0
those fields were read as varints, so such a demo fails to decode early or freezes its entities part
way through. They are now eight raw bits, with the same CLR types as before (`byte`, `sbyte`, `ulong`
for enums). Demos without the encoder decode exactly as they did: full entity state is identical to
0.15.0 on every pre-update demo checked. A consumer that cached results for a post-update demo under
0.15.0 cached garbage and should recompute them.

### The lens pins `CS2OpenDev.Sdk.Entities` 1.4.0 and binds six more fields (0.16.0)

The pin moves from 1.2.0 to 1.4.0, so a consumer that also references the SDK package directly
must move with it. 1.3.0 curates `m_sSanitizedClanTag` and `m_unClanId32bit` on
`CCSPlayerController`, `m_flBigHeadScale` on `CCSPlayerPawn`, `m_nActiveMutators` on
`CCSGameRules` and `m_nSmokeLightProbeRegen` on `CSmokeGrenadeProjectile`. 1.4.0 adds
`m_pGameRules.m_nActiveMutators` on `CCSGameRulesProxy`, which is the copy a demo carries. The
regenerated lens has 757 rules on 61 classes (751 before), and `GeneratedLensRegistry.LensHash` is
now `sha256:af686035264491b439727772615d8c823003ff267123b50525d6fcfa9b1ae6a4`. The SDK's own
`EntityWrapperRegistry.LensHash` reads
`sha256:983a2e09d2c99956e750bdfdff9cf85eee3e3b961049be16248ebfd736909aa7`.

`ClanId32bit`, `BigHeadScale` and `SmokeLightProbeRegen` are nullable on the SDK wrappers, since
nobody knows yet whether 0 is a reading or an absence. Lane slots after a new field on the same
class shift, so a slot number read from 0.15's lens is stale. No shipped read changes, and the
goldens do not move.

### YamlDotNet moves from 16.3.0 to 18.1.2 (0.16.0)

GHSA-r5w3-c3gf-w53h (high, published 2026-12-02) covers YamlDotNet 16.3.0: recursive node hashing
can exhaust the stack. 18.1.2 is the first patched version, and a consumer that restores with
warnings as errors fails on NU1903 until it moves. `CS2DemoKit.Analysis` now depends on 18.1.2.

18.0.0 adds two members to `ITypeInspector` and `TypeInspectorSkeleton`, so a consumer that
implements its own type inspector must add them. Nothing in this repository implements one.

18.x also limits how deep a document may nest, where 16.3.0 read until the stack ran out. The
ruleset loader now sets that limit explicitly to 100 (`RulesetDocumentLoader.MaxNestingDepth`), so
a ruleset with 100 or more nested mappings or sequences fails to load. It surfaces as that file's
error, "the document nests deeper than 100 levels", with no line or column, and the other files
still load. The deepest shipped ruleset nests 6.

## Credentials

None to manage. nuget.org auth is a trusted-publishing policy tied to owner `sid2934`, repo
`CS2OpenDev/CS2DemoKit`, workflow `nuget.yml`; the login step trades the run's OIDC token for a
short-lived key. GitHub Packages uses the built-in `GITHUB_TOKEN`. Both pushes use
`--skip-duplicate`, so re-running a tag build on the same commit is safe.

That flag has one sharp edge, and it is aimed at the prerelease line: see
[Never move a prerelease tag, bump the counter](#never-move-a-prerelease-tag-bump-the-counter) above.

Symbol packages ship as a run artifact rather than to GitHub Packages, which rejects `.snupkg`.
