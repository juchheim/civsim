# 45: Building succession (old buildings give way to new ones)

**Status:** ticket only, written 2026-12-01 from the owner's playtest note. Not started. The owner left open whether it is done now or after the last era; the recommendation is at the end.

## T1. Outdated housing stays on the map forever

**What the owner sees:** in later eras the map still shows early-era buildings that do not fit the civilization any more, for example lean-tos in an Industry town. Wanted: when a town expands housing, an outdated dwelling is **upgraded to, or replaced by, the current kind**, so the town looks like its age.

**What the code does today (read 2026-12-01, not yet changed):**
- A dwelling is a counted structure: lean-to, hide tent, pit house, wattle house, mudbrick house, longhouse (`Structure` in `Economy/LivingEconomyModel.cs`). `HousingCap` adds a fixed capacity for each one (lean-to 4, hide tent 5, pit house 6, wattle and mudbrick 8, longhouse 25) on top of a base of 40.
- Later housing does not replace them. Halls add 30 each (`CivicHousing`), and E6 and E7 housing are multipliers on the total: glazed windows (CER-11), terrace blocks (BLD-18) and sewers (MED-12). Nothing ever removes or converts an old dwelling, so the counts only go up and the view draws them all.
- The view draws what the counts say (`SettlementStructures` in the frame), so the old look is a direct picture of the old count.

**What a fix has to decide:**
1. **Sim or picture.** A picture-only fix (the view shows the newest dwelling kind a town can build in place of the old ones, same counts and capacity) changes nothing in the rules or the goldens and is cheap. A real conversion (the old dwelling is removed or upgraded, paying labor and materials for the new one, capacity rising by the difference) is the honest version, but it changes housing numbers, growth and every golden from Bronze on, and needs a balance pass.
2. **What counts as outdated.** Needs one rule, such as "a dwelling whose kind is two eras behind the best housing the civilization knows".
3. **Who pays.** Free (a slow background upgrade as the town grows), or a cost like any other building. A free upgrade softens growth in a way the economy was not tuned for.
4. **Beyond housing.** The same problem applies to other early buildings that a later one supersedes (a pit store beside a granary, a palisade behind stone walls, a hearth in a town with a forge). Decide whether this ticket is housing only; the rule should be general (a "succeeded by" link in the structure registry) so the others can follow without new code.

**Done when:** a late-era town shows no dwelling kind the civilization has outgrown, the housing numbers are either unchanged (picture-only) or re-tuned and explained (conversion), and a golden or replay shows the change is what was intended.

## Recommendation

Do it **after the last era**, for two reasons. First, "what is the current building" depends on every era's housing, which is not final until the last era exists (E8 and E9 will add their own). Second, if the owner wants the real conversion, it is a sim and balance change that should be tuned once, together with the town layout pass ([44](44-town-layout-pass.md)): both decide what stands in a town and where.

If the lean-tos are bothering playtests now, the **picture-only** version can be done earlier on its own: it touches only the view, and it would be replaced, not wasted, by a later real conversion.
