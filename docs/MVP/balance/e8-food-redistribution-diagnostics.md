# E8 food redistribution diagnostics

ModernMatch can include `foodRedistributionDiag` in season-sample CSVs. The field is opt-in and records a compact per-donor, per-season view of food sharing. To summarize one or more compatible traces:

```sh
python3 docs/MVP/balance/tools/e8_food_redistribution_report.py TRACE.csv [TRACE.csv ...]
```

The report counts donor-season entries where three signals co-occur: `maxSurplus > 0`, at least one receiver had eligible unmet one-season need, and `cap > 0`. This narrows the search for food lost to local capacity while a donor and hungry receiver were observed in the same diagnostic season. The report also totals eligible pair counts, requested and moved food, route eligibility, rejection reasons and fuel observations. The largest co-occurring cap-loss entries are listed with their seed, civilization, season, donor settlement and phase set.

Each donor entry uses this compact shape:

```text
donor{m=phases,d=stock/need/reserve/surplus/maxSurplus,r=receiverStock/need/capacity/deficit,n=hungry/eligible/oneSeasonEligible,one=eligibleOneSeasonDeficit,dist=maxDistance/gov04Reach/networkReach,route=land/rail/truck,rej=reach/surplus/tech/land/vehicle/fuel,q=requested/eligibleRequested/moved,fuel=available/used,fl=fuelLimitedPairs,cap=foodLostToCap[,at=trimSnapshot[;trimSnapshot...]]}
```

`m` lists phases seen for the donor: `S` global supermarket sharing, `H` harvest-time sharing, `G` Modern GOV-04 harvest sharing, `B` the basic GOV-04 pass, and `T` an over-cap trim with its final donor-only sharing pass (a trim snapshot can also add `T` when no pass ran). The `n` triplet is a count of hungry donor/receiver pair checks; its last count records pairs with positive one-season need. The report uses `maxSurplus` rather than the final `surplus` so a donor whose stock was consumed later in the season still registers as having had available food.

The optional `at` field stores one slash-separated 19-value snapshot for each cap trim, with semicolons separating repeated trims:

```text
stock/need/reserve/capacity/excess/surplus/hungry/reachable/routeEligible/eligibleOneSeasonDeficit/railEligible/truckEligible/fuelAvailable/truckFoodCapacitySum/fuelRejected/foodLostToCap/roomEligiblePairs/feasibleMovable/feasibleCapLossOverlap
```

The donor values and receiver counts are captured immediately before that trim; `foodLostToCap` and `feasibleCapLossOverlap` are filled in from the same trim after discarding food. `roomEligiblePairs` counts one-season-hungry, route-eligible receivers with positive food-storage headroom at that instant. For GOV-04, reachable receivers are within the active share reach. For supermarket sharing, reachable means land-connected, while route eligibility uses the actual rail/truck route check and requires positive fuel for truck delivery. `truckFoodCapacitySum` adds each hungry receiver's individual fuel-limited capacity (`min(one-season deficit, fuel available / fuel per ration)`); it is not a shared-fuel allocation across all truck receivers. `feasibleMovable` is a diagnostic upper bound on additional movement at this instant: it uses the donor's reserve surplus, all route-eligible receivers' actual remaining food-storage headroom (not just hungry receivers' one-season deficit), and one shared remaining donor fuel budget. It maximizes movable rations by allocating no-fuel rail/GOV-04 capacity first, then truck capacity from lowest to highest fuel cost per ration. It is gated on the live transfer requirements: KEY-8, Bronze, civic membership, and GOV-04 or both supermarket projects; snapshots outside those conditions report zero. This ceiling does not guarantee the live share pass would allocate in that order. `feasibleCapLossOverlap` is `min(feasibleMovable, foodLostToCap)` for the same trim: a bound on the cap loss that the measured capacity could have avoided, not proof that the transfer happened or that the simulation has a defect. A trim-only entry has `m=T` and can have no active sharing phase.

The legacy donor-season aggregates remain coarse: their surplus, eligible-receiver and cap-loss observations are not paired to the same receiver or exact instant. The `at` snapshots provide that exact pre-trim pairing, and the report's exact-at-trim opportunity count requires positive excess and surplus, cap loss in that same trim snapshot, and at least one route-eligible hungry receiver with positive storage headroom. Route counts/rejections in the aggregate fields are pair-check totals that can count the same settlement pair more than once. `fuel=available/used` sums observations across those checks and is not a unique seasonal stock balance. Traces without `at` remain readable but cannot report exact-at-trim opportunities. Earlier 16-value snapshots lack headroom data; earlier 17-value snapshots contain room-eligible counts but no feasible-capacity values. Both remain readable. Only new 19-value snapshots report the shared-budget feasible movement and cap-loss overlap; rerun with `modern-match --season-samples` on a build containing the 19-value diagnostic to collect them.
