# Saved library query measurements

The [C# saved query](../src/Nuvio.Application/Library/LibraryQuery.cs) matched all **110,000 ordered IDs** returned by the [Kotlin local library][sorting]. The comparison covered 1,000 and 10,000 saved titles, five sorts and three watched filters. All 30 queries had at least one ordering difference on WinUI revision `8435922` before the fix in `181ad08`.

## What changed

- Default order for dated saved titles is newest first. Equal timestamps use the lowercase, untrimmed name, falling back to the ID for blank names. The final tie-break is the case-sensitive ID in ascending order.
- Both title directions use a lowercase ordinal key, trim outer whitespace and strip one leading English article followed by ASCII whitespace. An internal nonbreaking space stays intact. An uppercase dotted I expands to lowercase i plus a combining dot. Equal titles use ascending IDs in both directions.
- A shelf with **no recorded dates** keeps its input order under Default so local files and the offline visual fixture retain their order. This differs from Kotlin's tie-breaking for an all-zero date column. Choosing newest or oldest explicitly still breaks ties. [Query tests](../tests/Nuvio.Tests/Library/LibraryQueryTests.cs) cover these rules. Home's featured title, provider rows and search use independent input order.

## Results

Times are microseconds per call. Each value is the median of five process medians with their range in brackets. Bytes are median managed allocations per call on the invoking thread. The first table uses all saved titles. WinUI runs `LibraryQuery.Saved`, including the membership check. Kotlin runs `sortLibraryItems` on the same saved rows. The full Kotlin vertical projection was used separately to verify ordering and filters.

| Titles | Sort | WinUI µs [range] | Kotlin µs [range] | WinUI bytes | Kotlin bytes |
| ---: | --- | ---: | ---: | ---: | ---: |
| 1,000 | Title A–Z | 229 [214–343] | 464 [370–603] | 104,592 | 331,101 |
| 1,000 | Title Z–A | 243 [210–340] | 373 [348–469] | 104,592 | 331,064 |
| 1,000 | Newest | 141 [128–220] | 225 [219–301] | 91,368 | 166,096 |
| 10,000 | Title A–Z | 3,157 [3,001–3,385] | 5,009 [4,125–7,108] | 1,053,616 | 3,347,704 |
| 10,000 | Title Z–A | 3,234 [2,997–3,487] | 4,691 [4,567–7,802] | 1,053,616 | 3,347,704 |
| 10,000 | Newest | 1,840 [1,828–2,068] | 2,738 [2,614–3,650] | 920,360 | 1,724,264 |

The [C# benchmark](../tools/LibraryQueryBench/Program.cs) also compares prepared keys with a stable LINQ sort that rebuilds each key during comparison. It checks reference identity at every position across all 30 queries. Each filtered case below returns half the rows. Preparing keys reduced title sorting work. For filtered date sorts it allocated more because the comparator prepared secondary keys only for ties.

| Titles | Sort / filter | Saved µs [range] | Rebuild µs [range] | Saved bytes | Rebuild bytes |
| ---: | --- | ---: | ---: | ---: | ---: |
| 1,000 | Default / watched | 58 [55–86] | 74 [68–112] | 45,864 | 38,424 |
| 1,000 | Title Z–A / watched | 100 [93–120] | 694 [614–815] | 52,336 | 634,360 |
| 1,000 | Oldest / unwatched | 59 [55–99] | 81 [76–129] | 46,328 | 41,208 |
| 10,000 | Default / watched | 975 [853–1,243] | 1,257 [1,126–1,779] | 459,416 | 417,272 |
| 10,000 | Title Z–A / watched | 1,464 [1,445–1,928] | 11,822 [9,280–12,598] | 526,264 | 9,298,640 |
| 10,000 | Oldest / unwatched | 891 [873–945] | 1,156 [1,128–1,392] | 461,768 | 421,688 |

## Continue Watching

The [progress model](../src/Nuvio.Domain/Playback/PlaybackProgress.cs) now reuses an unchanged checkpoint. The [query](../src/Nuvio.Application/Library/LibraryQuery.cs) checks resume eligibility once, then puts resumes ahead of recommendations at equal activity times. [Tie tests](../tests/Nuvio.Tests/Library/NextUpResolverTests.cs) verify that order.

| Input → output | Before µs [range] | After µs [range] | Before bytes | After bytes |
| --- | ---: | ---: | ---: | ---: |
| 1,000 → 500 | 52.45 [49.23–58.66] | 32.33 [30.19–42.72] | 103,040 | 15,040 |
| 10,000 → 5,000 | 792.92 [688.59–882.45] | 577.64 [512.21–774.02] | 1,025,536 | 145,536 |

Run `dotnet run -c Release --project tools/LibraryQueryBench -- --continue` on revisions `6d0da75` and `189ef78`. Each row summarizes five fresh processes per revision, with five warmup batches and 15 measured batches of at least 20 ms per size. Times show the median and range of process medians. Managed allocations per call were identical across the five process medians for each cell. The 10,000-entry query allocated 86% less. Timing ranges overlap at that size.

The runner alternates completed, replaying, partially watched and untouched entries, sets activity times from the synthetic saved dates and checks membership and order on each run. These C# measurements exclude storage, provider requests and WinUI rendering.

## Reproduce in PowerShell 7 on Windows

Run from the WinUI repository root. The two hashes below check the generated input and the complete Kotlin reference order using ASCII, CRLF line endings and a final newline. The checks and C# timings run with the .NET SDK alone.

```powershell
$out = 'artifacts/library-benchmark'
dotnet build tools/LibraryQueryBench/LibraryQueryBench.csproj -c Release --artifacts-path $out -p:RestoreLockedMode=true
if ($LASTEXITCODE) { throw 'Build failed' }
$bench = "$out/bin/LibraryQueryBench/release/LibraryQueryBench.dll"
dotnet $bench --fixture | Set-Content "$out/input.tsv" -Encoding ascii
dotnet $bench --orders | Set-Content "$out/orders.tsv" -Encoding ascii
if ((Get-FileHash "$out/input.tsv").Hash -ne '61445A70A9C008AA8AA37EA6F3BEAB44081E255F9D92B5D3E0550785FADF4B78') {
    throw 'The synthetic fixture changed'
}
if ((Get-FileHash "$out/orders.tsv").Hash -ne '4F0FEF3598BC714FD4A6808EDEDC4ABDF637BDED6442A35D75113A4F514CBE8B') {
    throw 'The saved query differs from the Kotlin reference'
}
1..5 | ForEach-Object {
    dotnet $bench | Set-Content "$out/run$_.txt" -Encoding ascii
    if ($LASTEXITCODE) { throw "Benchmark failed on run $_" }
}
```

## Kotlin reference procedure

The offline comparison used the packaged domain JAR with SHA-256 `59A1F243004ACAD83A161ED2514617C98573FFB06852186D58B9A35CF3768356`. The desktop domain sources matched [revision ad7db437][sorting]. A temporary JVM driver loaded the packaged classes directly. It stays outside the repository and the application. To recreate the reference with a compatible desktop build, use the following procedure.

1. Read the six tab-separated input fields in order. They are size, ID, type, UTF-8 name encoded in Base64, saved epoch milliseconds and watched Boolean. For each size, build one ordered list of [LibraryItem][item] values with the remaining fields at their defaults. Put the IDs marked true into a set.
2. Pass a single section containing that list to [buildLibraryVerticalProjection][sorting] with source `LOCAL`, empty provider orders, no selected section, type, year or genre and the watched set as the predicate. Iterate sizes 1,000 then 10,000. Within each, iterate Default, AddedDescending, AddedAscending, TitleAscending and TitleDescending. Within each sort, iterate All, Watched and Unwatched. These map to the corresponding Kotlin enum constants.
3. Write one line per query in the same format as `--orders`. The four tab-separated columns are size, C# sort name, C# filter name and comma-separated item IDs from the returned entries. Compare the complete file with `orders.tsv`.
4. For timings, call [sortLibraryItems][sorting] directly on the unsorted list, with source `LOCAL` and no provider order or list key. Run title ascending, title descending and newest in that order. Retain each result through a volatile reference. Measure elapsed time using `System.nanoTime` and allocations using `ThreadMXBean.getCurrentThreadAllocatedBytes`.

## Measurement limits

Measured on 2026-12-27 with benchmark `b3c48a8`, Windows x64 build 26300, Intel Core i9-13950HX, SDK 11.0.101, .NET 11.0.1 and Temurin 25.0.5. The runner alternated five fresh .NET and JVM process pairs. Each measured batch ran for at least 20 ms. The .NET tool disabled tiered compilation, warmed each variant for one batch and alternated their order for nine measured batches. The JVM used `-Xms256m -Xmx512m`, five warmup batches and nine measured batches. Allocation counters and garbage collectors differ between runtimes.

Seed 12345 produces unique shuffled IDs, movies and series, repeated multilingual titles, blank names, mixed punctuation, article prefixes and tied dates. Half the titles have a completed watch or a partial replay with a prior watched mark. Both clients receive the same watched status. The comparison covers filtering on that status, leaving episode aggregation, aliases and history reconciliation outside its scope. It does not establish equivalence across all Unicode casing rules, remote tracking ranks, duplicate IDs or release-date sorting. These in-memory measurements exclude startup, storage, sync, UI rendering, scrolling, artwork, total process memory and end-to-end refresh latency.

[sorting]: https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/domain/src/commonMain/kotlin/com/nuvio/app/features/library/LibrarySorting.kt
[item]: https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/domain/src/commonMain/kotlin/com/nuvio/app/features/library/LibraryItem.kt
