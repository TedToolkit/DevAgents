# Default scheduling and installed startup at 6a8d1ed3

These measurements supplement the [on-demand row comparison](../README.md#on-demand-rows-at-6a8d1ed3) using the same binaries, scenarios and timing boundaries, before the subsequent merge of #153. The desktop runs below use the default Windows scheduler without synthetic load. The first series overlapped compilation and packaging. For the second, sample the host for 1.5 seconds up to 18 times before each pair targeting below 20%. Measured utilization includes application activity. All 536 pairs of actions matched in visible result and bounds, and all 56 pairs of captures were identical. Gaps measure draw callbacks, with some inputs coalesced. Review produced fewer draws and its P95 increased during compilation, despite the shorter maximum. The [four-processor stress run](../README.md#on-demand-rows-at-6a8d1ed3) had longer stalls on all lists than either series here.

## Installed launches

[Packages](packages.csv), [four-processor launches](launch.csv), [fixed directories](reopen.csv), [default launches](default-launch.csv) and [default reopens](default-reopen.csv). All 96 processes exited successfully and reported the installed version. Setup grew by 3,168 bytes. Default pair 6 took 3,262 ms fresh and 2,501 ms on reopen. Both include over 900 ms between tray readiness and the window opening.

| Group | Launch type | Before median (range), ms | After median (range), ms | Faster after |
| --- | --- | ---: | ---: | ---: |
| No added load | Fresh | 890.5 (777–988) | 774.3 (751–889) | 3 / 4 |
| No added load | Immediate reopen | 500.8 (479–517) | 512.8 (453–562) | 2 / 4 |
| No added load | Fixed directories | 583.2 (536–636) | 547.5 (533–587) | 3 / 4 |
| Busy | Fresh | 1502.0 (1351–1669) | 1191.8 (1109–1261) | 4 / 4 |
| Busy | Immediate reopen | 991.5 (960–1077) | 864.2 (677–934) | 4 / 4 |
| Busy | Fixed directories | 1222.6 (1103–2453) | 938.8 (892–1000) | 4 / 4 |
| Default affinity | Fresh | 1754.6 (1364–2546) | 1453.4 (1269–3262) | 7 / 8 |
| Default affinity | Immediate reopen | 1122.7 (770–1600) | 857.9 (761–2501) | 7 / 8 |
| Default affinity | Fixed directories | 852.1 (598–920) | 819.5 (531–1175) | 5 / 8 |

## Default scheduling

### During compilation

[Hashes](ambient/builds.csv), [load](ambient/load.csv), [draws](ambient/draws.csv), [actions](ambient/series.csv) and [summary](ambient/summary.csv).

| List | Build | First | Repeat | P95 | Worst | Over 50 ms | First burst | Repeat burst |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Issue | Before | 117.4 | 78.4 | 132.9 | 576.5 | 125 / 450 | 556.4 | 571.3 |
| Issue | After | 91.7 | 34.8 | 70.4 | 265.9 | 63 / 550 | 529.7 | 500.3 |
| Task | Before | 21.6 | 29.3 | 54.6 | 382.7 | 42 / 527 | 649.3 | 505.2 |
| Task | After | 17.3 | 19.0 | 46.4 | 113.1 | 24 / 603 | 497.4 | 500.2 |
| Review | Before | 25.7 | 17.5 | 83.4 | 389.8 | 97 / 608 | 798.9 | 533.3 |
| Review | After | 24.5 | 18.3 | 87.3 | 173.7 | 62 / 488 | 550.7 | 533.8 |

### After compilation

[Hashes](desktopLight/builds.csv), [load](desktopLight/load.csv), [draws](desktopLight/draws.csv), [actions](desktopLight/series.csv) and [summary](desktopLight/summary.csv).

| List | Build | First | Repeat | P95 | Worst | Over 50 ms | First burst | Repeat burst |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Issue | Before | 69.2 | 34.3 | 44.3 | 129.6 | 28 / 662 | 517.4 | 500.6 |
| Issue | After | 58.8 | 34.6 | 47.7 | 113.1 | 28 / 666 | 497.1 | 499.7 |
| Task | Before | 16.6 | 17.6 | 23.1 | 76.3 | 4 / 755 | 489.0 | 499.8 |
| Task | After | 20.5 | 16.8 | 22.9 | 64.3 | 3 / 761 | 499.3 | 499.8 |
| Review | Before | 18.2 | 17.7 | 50.3 | 147.9 | 33 / 649 | 569.1 | 502.5 |
| Review | After | 17.2 | 17.0 | 35.9 | 69.8 | 14 / 690 | 509.2 | 499.8 |
