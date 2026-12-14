WORLD DESIGNS AND AREA RULES

The Worlds panel under /khpartyconfig > Commands displays the current
design and location IDs. Lock current design fixes the selected design
across area changes. Follow area restores automatic matching.

RULE PRIORITY

A locked design takes precedence over all area rules. Automatic matching
uses the first matching scope in this order.

1. scene      TerritoryType ID for a specific scene or interior
2. duty       ContentFinderCondition ID linked to the active territory
3. subzone    PlaceName ID for the subarea, area or map sub-place, in order
4. territory  TerritoryType ID for a geographic area
5. region     PlaceNameRegion ID from the TerritoryType row
6. default    ID 0, normally Classic (zz0)

The order of rows in a file has no effect on priority. Several queues may
share a territory, so a single rule can apply to multiple duties. Subzone
rules allow different designs within one territory. For example, Living
Memory changes design between Canal Town, Yesterland and the Meso Terminal.

CUSTOM RULES

The Worlds panel displays the active override path. Its default location is

%APPDATA%\XIVLauncher\pluginConfigs\KingdomHeartsPartyPlugin\areas.tsv

This optional UTF-8 file uses tab-separated fields. Each scope and ID
pair identifies one rule. A theme code replaces that rule. A dash removes
it, allowing the next matching scope to take effect. Lines beginning with
# are comments.

scope	id	theme
territory	144	he0
region	24	es0
duty	6	-

This example assigns Olympus Coliseum to the Gold Saucer, sets Sandstone
as the regional design for Thanalan and removes Haukke Manor's duty rule.

Reload area rules applies the entire file at once. Duplicate keys, unknown
themes or invalid IDs leave the last valid rules active and display an
error in Worlds. With the override file absent, a reload restores the
built-in rules.

DATA FILES

themes.tsv     Design codes, names and visible motifs for the 31 themes.
areas.tsv      Built-in rules. The first three fields determine the match.
               Location names and design notes describe each assignment.
coverage.tsv   Base match for each territory before custom and subzone rules.
fallback.tsv   Territories using the default rule. The final column marks
               territories in use by the game.

Matching uses numeric IDs across client languages. The base data comes from
FFXIV 2026.11.25.0000.0000. If the current subarea is unavailable, the
broader matching scopes remain active.
