# F-T4 population and capacity acceptance tolerances (2026-11-28)

These tolerances are set for the registered 80-world, population-weighted paired F-T4 holdout. The treatment is AGR-11; the control is the matched natural-start world without AGR-11. The focus seat and world are held constant across arms. Weighting uses the control focus-seat population at the offset-zero anchor, as specified by `fief_land_population_weighted_fit.py`.

## Acceptance rule

The cohort passes only if all of the following hold:

1. **Completeness:** at least 72 of the 80 matched focus-seat pairs have valid offset-zero and +12-season observations in both arms. Censored or invalid pairs are reported and never imputed.
2. **Near-term modeled capacity:** at +12 seasons, the population-weighted mean ratio is between **1.05 and 1.15** for both civilization FoodCap and sustainable capacity. For each measure, the seed-bootstrap 95% confidence interval's lower bound must be at least **1.05**.
3. **Distribution across seats:** the control-population-weighted 5th-to-95th percentile band at +12 seasons must fall within **1.02 to 1.20** for both FoodCap and sustainable capacity. This allows modest seat variation while requiring that the central 90% receives a positive capacity benefit and caps outsized gains.
4. **Population response:** at +12 seasons, the population-weighted mean treatment/control population ratio must be between **0.95 and 1.10**. Population is allowed to lag modeled capacity; this criterion prevents a material short-term population penalty or runaway growth.
5. **Long-run parity:** at +240 seasons and at the 180-minute match horizon, the population-weighted mean treatment/control ratios for both realized population and sustainable capacity must be between **0.95 and 1.05**. Their seed-bootstrap 95% confidence intervals must remain within the same **0.95 to 1.05** bounds. This keeps AGR-11's benefit as a capacity gain without a persistent population or carrying-capacity divergence.

All percentages are relative treatment/control ratios: for example, 1.05 is +5%. Bootstrap resampling is by world, preserving each world's paired treatment/control result; use 10,000 draws and the preregistered bootstrap seed 20261114. Any metric not available for the stated horizon makes the result incomplete rather than a pass.

## Why these limits fit the registered evidence

The previous unscreened 80-world diagnostic estimated +11.11% population-weighted sustainable capacity and +10.27% FoodCap at +12 seasons. Its provisional weighted 5th–95th percentile bands were +8.05% to +14.01% for sustainable capacity and +6.72% to +12.97% for FoodCap. At +12, realized population moved only +1.8%, which supports treating population as a lagging response rather than requiring it to track capacity immediately. At +240 seasons and the full horizon, the prior diagnostic stayed close to parity. The tolerances therefore require a repeatable, meaningful capacity gain, allow population to respond more slowly, and reject persistent long-run divergence.

This is the acceptance rule for the fresh held-out rerun. The registered seeds, focus seats, treatment/control design, 180-minute horizon, and no-imputation rule remain unchanged. This document does not authorize numeric catalog promotion or selector exposure.
