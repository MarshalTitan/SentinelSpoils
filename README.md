# Sentinel Spoils

## Install or update

In **Dalamud Settings → Experimental → Custom Plugin Repositories**, add `https://raw.githubusercontent.com/MarshalTitan/Sentinel/main/repo.json` once and save. Open `/xlplugins`, search for **Sentinel Spoils** and choose **Install** or **Update**. The package includes its SentinelCore libraries.

To rebuild an installed version, open the [release tags](https://github.com/MarshalTitan/SentinelSpoils/tags) and check out `v` followed by the four-part version shown in Dalamud. Use the dependency files and [validation workflow](.github/workflows/release.yml) from that tag.

Keep the map queue in Sentinel Hub. Use `/sspoils` for the chest and everything that follows. The plugin works independently.

### Check a map before travel

In **Log a map**, select **Read Hub map** to check the current queue, map rank, matching key item, game restrictions and Sentinel activity ownership. This is a local snapshot. It expires after 15 seconds or a change in zone, queue count, eligibility or ownership. A missing key leaves your entry unchanged. If no check is available, enter the map manually.

Use **Hub → Treasure Maps → Open My Map** for your deciphered map, or **Next Map** for the queue. Confirm the actual flag before travel or digging. Hub provides only the count and rank to Spoils. These cannot establish your destination, distance, proximity to a dig site or whether a chest opened. Spoils never starts movement, spends gil, digs, shares the flag or logs a result automatically.

1. Select **Log a map** or type `/sspoils map`. Use a short owner alias and the map type. Pick the outcome once a chest opens. Use **Read Hub map** to copy the type of your currently deciphered map if Hub can identify it. The last queue count and addition signals are hints only. An unrelated or duplicated flag cannot create a loot entry.
2. Use **Random portal** or **Guaranteed portal** for a portal. Enter the dungeon, highest floor or spin, route notes and final result. Use the current dungeon button in a recognized territory. The portal percentage counts only known random outcomes. Unknown, ineligible and guaranteed outcomes stay outside that denominator.
3. Enter your personal gil separately from pooled proceeds. Under **Loot**, select the map, record items, quantity, winner alias and optional estimated unit price. Mark rare drops and missing collectibles yourself. **Edit** can correct a recipient, amount or estimate or remove an individual drop. Estimates are timestamped and excluded from the split. Loot and prices are user-confirmed.
4. Use **Party split** to divide the pool among one to eight participants. The remainder stays visible. Copy the numerical summary to your clipboard for review. The plugin never posts it.
5. Use **Edit** for corrections or **Undo map** for the last chest. Restore an undone chest before creating another one or changing characters. End the session twice to confirm. History preserves sessions and aggregates map and dungeon results. Reopen the most recent session while the current one is empty.

The local configuration contains the aliases and notes you type. Use fictional labels for screenshots. The plugin makes no predictions about random doors and never transfers gil or items.

## Review a treasure dungeon

Open **Observations** with `/sspoils review`. Watching starts enabled per character. The plugin recognizes entry into ten treasure dungeon territories and records matching duty completion signals. Inside those territories, it takes a starting inventory reading and checks for changes at most once per second after inventory events. The four main bags are combined before comparing quantities, keeping HQ and NQ separate. Personal gil gains use the currency container when available.

1. Leave the dungeon or pause watching before review. Select a visit and a destination. Use a new entry or attach to an existing map with a portal or unknown outcome.
2. Select only the gains you recognize as rewards. **Add gil to personal** is optional. Leave it off if you recorded those payments already. The figure never increases the shared pool.
3. Choose **Review map**. Confirm the dungeon, map type, owner, stages and outcome. An observed portal starts as **Portal · roll unknown** unless you already classified the map. Enter the actual random or guaranteed result when known. An entry starts at stage one. Confirm further floors, roulette spins and final clears manually. A completion signal on its own cannot distinguish all ending conditions.
4. **Save map** or **Apply edits** commits the review. **Cancel** leaves the visit available. Selected gains are marked **Self**. Record other players’ drops and aliases in **Loot**.

A visit is a draft. Drafts remain separate from all statistics, history and recaps. The latest 24 visits are stored per character, with up to 128 different item and quality combinations per visit. Changing character or reloading inside a dungeon can split a visit. Review each portion against the same recorded chest. Pausing stops new observations without deleting existing drafts.

Inventory changes do not establish the source of a reward. Unrelated gains can appear. Gains before the baseline, during a partial reading or between the final sample and exit can be missed. Spending or consuming items in the same sample can reduce a gain. Confirm all quantities before saving. This build does not read chat for recipient names or claim ownership from a flag.

**Hub integration.** The optional read-only `Sentinel.SentinelHub.Treasure.v1` call returns the queue count and current map rank on a button press. It does not share coordinates or owner identities. If Hub is absent, older or has Treasure Maps disabled, all ledger functions remain available. Queue changes never add a chest, open a flag or remove a map through Spoils.

## Build and verification

Use .NET 10, Dalamud API 15 and the pinned SentinelCore packages. Set `DALAMUD_HOME` if the Dalamud dev libraries are outside the default Windows directory. Run these commands from this project on a Windows build host.

```sh
python .github/package.py prepare
dotnet restore tests/Tests.csproj --locked-mode
dotnet build tests/Tests.csproj -c Release --no-restore
dotnet run --project tests/Tests.csproj -c Release --no-build
python .github/package.py check
```

The pinned package digests are checked against the embedded libraries. Test data is excluded from the release assembly. The plugin includes its Core libraries. The main command, plugin installer controls and appearance panel use the shared companion host. Modern 3 Obsidian is the default and Modern 2 is selectable. The local summary endpoint is `Sentinel.SentinelSpoils.Summary.v1`.

## Local dashboard and diagnostics

Hub shows map and portal totals, loot units, pooled gil and personal gil for the current session. Estimated sale prices remain separate. Rewind can record typed map changes, loot updates, session completion and save failures. No names, labels or amounts are added to those signals. Both plugins are optional.

## Map analysis · 0.2.0.0

Open **Map analysis** in Session or use `/sspoils analytics`. History compares archived sessions and map types. The clock starts with the first chest and includes downtime. The per-map and hourly rates count personal gil. Net ledger combines personal gil, pooled proceeds and any additional sale proceeds, then subtracts map purchases. Enter extra sales only when excluded from personal and pooled gil. Record zero for known free maps or no additional sales. Missing costs or unresolved loot sales leave net unknown. Party distributions move proceeds between participants and never count as extra income.

Only explicitly classified random portals enter the probability. For advance rates, classify the progression type, record the highest round entered and confirm failure or final clear. Pending final rounds stay out of that denominator. Rare drops require marking the loot entry. In Party split, assign stable player slots for this session. Marking paid records the agreed share at that time, allowing the pool to grow later. A recap copies anonymous totals and never posts externally. No funds are transferred.

## Display preferences · 0.2.0.1

Hub can back up and preview the local built-in theme, opacity, text size, compact navigation and reduced motion. A restore only applies these five preferences. Hub overrides still take precedence. Sharing options, identity, credentials, personal data and history stay outside these exports.

Map analysis compares average personal gil, net per map and random portal openings with closed sessions recorded before the selected one. Comparisons use the same trimmed map label and ignore letter case. Recipient totals and sale estimates remain local.
