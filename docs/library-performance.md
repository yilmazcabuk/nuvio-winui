# Saved library query measurements

Keep the existing [saved library query](../src/Nuvio.Application/Library/LibraryQuery.cs). Across five fresh processes, it sorted 10,000 input rows by title in a median 3.54 ms, compared with 10.72 ms when preparing the title on each comparison. Preparing keys once reduced managed allocations by 93.5% for this case. Both approaches returned the same object references in the same order for every combination of five sorts, three filters and two input sizes.

Sorting by date showed a tradeoff. The current query prepared the secondary keys for every matching title. The comparison version read them only for ties. Across 10,000 input rows, newest first took 3.02 ms versus 3.55 ms, but allocated about 216 KB more per call. Filtering without sorting showed overlapping time ranges and identical allocations. These results support keeping the current implementation while checking whether actual library refreshes cause memory pressure.

## Results

Times are microseconds per query, reported as the median of five process medians with their minimum and maximum in brackets. Allocations are managed bytes per query on the calling thread. The reported allocation values were identical across the measured batches. The comparison version uses a stable LINQ sort that computes each key during comparison. For the filter-only control it applies the same predicate without sorting.

| Input | Sort / filter | Output | Saved µs [range] | Compare µs [range] | Saved bytes | Compare bytes |
| ---: | --- | ---: | ---: | ---: | ---: | ---: |
| 1,000 | Provider order / watched | 450 | 8.77 [7.47–9.22] | 8.55 [8.17–9.13] | 3,776 | 3,776 |
| 1,000 | Title A–Z / all | 900 | 239.51 [209.67–248.39] | 704.50 [587.00–726.67] | 52,872 | 620,464 |
| 1,000 | Title Z–A / watched | 450 | 99.08 [98.21–116.11] | 314.92 [300.17–327.90] | 26,456 | 260,824 |
| 1,000 | Newest / all | 900 | 160.75 [154.52–196.71] | 215.70 [196.66–232.92] | 40,384 | 18,504 |
| 1,000 | Oldest / unwatched | 450 | 72.72 [57.19–85.66] | 96.70 [72.31–108.37] | 20,584 | 9,504 |
| 10,000 | Provider order / watched | 4,500 | 82.72 [80.25–88.66] | 85.41 [83.77–91.36] | 36,176 | 36,176 |
| 10,000 | Title A–Z / all | 9,000 | 3,543.60 [3,258.67–3,799.32] | 10,719.70 [7,172.30–11,883.40] | 530,632 | 8,211,880 |
| 10,000 | Title Z–A / watched | 4,500 | 1,729.40 [1,480.71–1,746.06] | 5,237.68 [4,178.64–5,347.82] | 267,080 | 4,044,968 |
| 10,000 | Newest / all | 9,000 | 3,024.71 [2,689.07–3,277.41] | 3,552.87 [3,407.45–3,945.70] | 396,784 | 180,504 |
| 10,000 | Oldest / unwatched | 4,500 | 1,460.11 [1,384.51–1,643.55] | 1,779.92 [1,695.47–2,123.34] | 198,784 | 90,504 |

## Reproduce

Run these commands in PowerShell from the repository root. The [benchmark](../tools/LibraryQueryBench/Program.cs) builds only the console tool, Application and Domain under the ignored artifacts directory.

```powershell
dotnet build tools/LibraryQueryBench/LibraryQueryBench.csproj -c Release --artifacts-path artifacts/library-benchmark -p:RestoreLockedMode=true
if ($LASTEXITCODE -ne 0) { throw "Build failed" }
1..5 | ForEach-Object {
    dotnet artifacts/library-benchmark/bin/LibraryQueryBench/release/LibraryQueryBench.dll |
        Set-Content -LiteralPath "artifacts/library-benchmark/run$_.txt"
    if ($LASTEXITCODE -ne 0) { throw "Benchmark failed on run $_" }
}
```

Measured on 2026-12-27 with the query from `c5aa11f` and benchmark `9a08282`, Windows x64 build 26300, Intel Core i9-13950HX, SDK 11.0.101 and runtime 11.0.1. Tiered compilation was disabled for the tool. Each process ran one warmup batch per variant followed by nine paired batches, alternating which variant ran first. Each batch repeated a synchronous query for at least 20 ms. The output includes the runtime followed by CSV with per-process medians and ranges.

Synthetic data uses seed 12345, repeated titles, English articles, blank names, tied dates, partial replays and completed watches. Ten percent of inputs are discovery-only entries excluded from saved results. Different article frequencies, date distributions, runtime settings or background load can change the results. The measurements exclude startup, profile storage, network sync, library projection, UI rendering, artwork and scrolling. They do not establish frame timing, total process memory or a speedup over the Kotlin client.
