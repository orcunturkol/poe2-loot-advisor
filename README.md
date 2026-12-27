# PoE2 Loot Advisor

<img src="assets/logo/splash.png" width="128" alt="PoE2 Loot Advisor logo: a gem under a magnifier">

A small Windows overlay for Path of Exile 2. Put the cursor on an item in the game and push Ctrl+C. A card opens next to the cursor and tells you what to do with the item.

> This product isn't affiliated with or endorsed by Grinding Gear Games in any way.

## Decisions

| Card | Meaning |
|---|---|
| 🟢 MARKET | Good rare item. The card shows the cheapest similar listings. |
| 🔵 SALVAGE | The item has sockets or quality. The card shows the material you get. |
| 🟡 DISENCHANT | Rare item, and you want Regal Shards (`preferRegalShards: true`). |
| ⚪ VENDOR | Sell to a vendor for gold. |
| 🟠 CURRENCY | Currency, runes, essences, omens and other exchange items. The card shows the exchange price and the best trade offer. |
| ❔ CHECK MANUALLY | Unique, unidentified, not equipment, or the text could not be read. |

The rules are checked in this order. The first rule that matches decides.

```
0. Currency (Rarity: Currency)                               ─► CURRENCY
1. Text not readable, unidentified, unique, not equipment,
   or a magic/rare item whose mods could not be read           ─► CHECK MANUALLY
2. Rare, and (a "market alone" signal  or  good stats ≥ minGoodStats) ─► MARKET
3. Sockets, or quality on a class in qualityMaterials          ─► SALVAGE
4. Rare, and preferRegalShards is true                         ─► DISENCHANT
5. Anything else                                               ─► VENDOR
```

"Market alone" signals for rule 2 (one is enough):

- Physical DPS at or above `minWeaponPhysicalDps`.
- Total DPS (physical + elemental) at or above `minWeaponDps` for the weapon class.
- Armour, evasion or energy shield at or above `defenceAlone` for the item class (for example, a helmet with 500 ES).
- Boots with movement speed at or above `minBootsMovementSpeed` and total resistance at or above `bootsComboMinTotalResistance`.

Good stats for rule 2. One mod gives one good stat at most.

- Life at or above `minLife` for the item class.
- Each element (fire, cold, lightning) at or above `minResistance`. The values of all mods for the same element are added together. "+X% to all Elemental Resistances" adds X to each element.
- Total resistance at or above `minTotalResistance`. This counts only when no element reaches `minResistance`.
- Spirit at or above `minSpirit`.
- Armour, evasion or energy shield at or above `defence` for the item class. This counts once, even if more than one defence is high.
- Movement speed on boots at or above `minBootsMovementSpeed`.
- Each explicit mod with tier `maxGoodTier` or better (Tier 1 is the best) and a tag from `tierTags`. Lines under one mod header count as one mod. A mod with a life, resistance, movement speed or spirit line is not counted again.

**Tier and roll.** A good stat shows the tier and the roll of its best mod, for example "+85 life (T4, 26%)". The roll is the place of the value in the tier range from the item text: `+85(80-99)` is 26%. 0% is the lowest value of the tier, 100% the highest. A line with two values, for example "Adds 10(8-12) to 20(14-21)", shows the average. The roll is information only. It does not change the decision, because a higher tier is worth more than a high roll in a lower tier.

**Craft hint.** A normal, magic or rare item that is not MARKET gets a "🔨 Try crafting" line when it has `craft.minGoodStats` good stats. Corrupted items and rare items with 6 mods (no open affix) do not get the hint.

**Price.** The MARKET card asks the PoE2 trade site for the cheapest similar listings and shows them on the card (see [Price check](#price-check)).

Mods from socketed runes do not count when `countRuneMods` is `false` (the shipped value is `true`).

Physical DPS = (min + max) / 2 × attacks per second. Total DPS adds the average elemental and chaos damage before the multiplication.

**DPS line.** Every weapon card shows a DPS line, for example `pDPS 135 · eDPS 20 · DPS 156`. When the weapon has less than 20% quality and is not corrupted, the line also shows `Q20 pDPS`: the physical DPS after you raise the quality to 20%. Quality and the local "increased Physical Damage" mods (runes too) add together, so the app calculates: Q20 pDPS = pDPS × (100 + increased + 20) / (100 + increased + quality). The values are item values only. They do not include your passive tree, gems or other gear.

## What the app does and does not do

The app follows the [GGG third-party policy](https://www.pathofexile.com/developer/docs#policy) for overlays.

- It does not send keys, clicks or mouse movement to the game. You push Ctrl+C yourself.
- It does not read game memory, game files or network traffic. It does not open a handle to the game process.
- It does not write to the clipboard.
- It sends requests to the trade site only for MARKET and CURRENCY cards, and only when `price.enabled` or `currency.tradePrices` is `true`. It reads poe.ninja for exchange prices when `currency.exchangePrices` is `true`.
- It reads the clipboard once for each clipboard change, and only when the window in front is the game. The game window has the title `Path of Exile 2` and the class `POEWindowClass`.
- Text that is not a PoE2 item is ignored and not logged.
- It reads the screen only when you push Ctrl+Alt+R and the game is in front. It copies the pixels of the game window from the screen, reads the text with the built-in Windows OCR, and then discards the image. The image is never saved or sent. The app registers Ctrl+Alt+R with `RegisterHotKey`, which only listens: it does not send keys and does not watch other keys.
- The card does not take focus. A click on the card closes it. The click goes to the card only, never to the game.

## Recipe values (Ctrl+Alt+R)

Use it on lists of rewards, for example the **Runeshape Combinations** list of Runes of Aldur.

1. Open the list in the game.
2. Push **Ctrl+Alt+R**.
3. A RECIPE VALUES card shows each reward line with its poe.ninja value, the best first.

```
RECIPE VALUES
6x Arcanist's Etcher: 3.6 ex  ← best
4x Arcanist's Etcher: 2.4 ex
6x Blacksmith's Whetstone: 1.8 ex
...
Prices from poe.ninja · runeshape cost not counted
```

- The app reads only lines like `6x Item name`. Other text on the screen is ignored.
- OCR can read a letter wrong. The app then uses the nearest poe.ninja name, with at most 2 different letters.
- The value does not include the runeshapes that you use, because OCR cannot read the rune icons.
- The English OCR language must be installed in Windows (Settings → Time & language → Language). It is installed on most English and Turkish Windows systems.

## Price check

When the card is MARKET and `price.enabled` is `true`, the app sends two requests to `www.pathofexile.com`:

1. A search (`/api/trade2/search`) for the same base type with the stats that made the item good. Each value is `price.minRollPercent` of your value. Rune mods are not used.
2. A fetch (`/api/trade2/fetch`) for the cheapest `price.listings` results.

The card shows the price range for each currency and the number of listings, for example `Cheapest 10: 3-10 exalted (1758 listed)`. These are the lowest asking prices, not a sale value.

- **Caution:** The trade2 endpoints are not part of GGG's documented API. The GGG policy says that endpoints outside the documentation are against the Terms of Use (section 7i). Many tools use them, but you accept this risk when you turn the price check on. Set `price.enabled` to `false` to turn it off.
- The app obeys the `X-Rate-Limit-*` headers. It never queues a request. If a request could reach a limit, the card shows "rate limit reached, wait a moment".
- The same search within 5 minutes uses a cached result.
- The stat list (`/api/trade2/data/stats`) is cached for 24 hours in `%LOCALAPPDATA%\PoE2LootAdvisor\trade-stats.json`.
- The User-Agent is `PoE2LootAdvisor/0.1`. The GGG policy asks for an OAuth client id in the User-Agent, but GGG does not accept new applications now.
- The search and fetch steps follow [Exiled Exchange 2](https://github.com/Kvan7/Exiled-Exchange-2) (MIT license, © its authors). No code was copied. The approach was ported to C#.

## Upgrade check

Use it to find out if it is time to replace an item that you wear.

1. Right-click the tray icon and select **Upgrade mode**.
2. Set your level in **Character level**. **Level up (+1)** is one click. The start value is 76.
3. Push Ctrl+C on equipment. The card searches the trade site for a better item that you can use.

```
UPGRADE CHECK
Your item needs level 58
Looking for: pDPS 163+
Level 76 or lower
pDPS 135 · eDPS 20 · DPS 156
Upgrade: Cheapest 3: 1-3 exalted (10000 listed)     ← trade site
Assassin · level 76
```

- The search uses the same item class, with a required level at or below your level.
- Weapons: physical DPS (or total DPS for mostly elemental weapons) at least `upgrade.minGainPercent` higher.
- Other equipment: life, total elemental resistance and each defence of your item (armour, evasion, ES), all at least `upgrade.minGainPercent` higher.
- "No upgrade listed: keep your item" means that no listing beats your item in all main stats.
- The search compares item stats only. It does not know your build, so check the other mods before you buy.
- The ascendancy shows on the card only. It does not change the search.
- The level from the tray menu is kept in `%APPDATA%\PoE2LootAdvisor\state.json`.

## Currency prices

A CURRENCY card has two price lines:

```
CURRENCY
Exchange: 0.14 ex each (7.1 per ex)                        ← poe.ninja, at once
7-day avg: 0.16 ex each (6.3 per ex) · now 13% lower   ← poe.ninja, last 7 days
Your stack of 5: 0.71 ex
Trade: cheapest seller asks 1 ex each (1 in stock)         ← trade site, a moment later
```

- **Exchange** comes from [poe.ninja](https://poe.ninja/poe2/economy), which builds its prices from the in-game Currency Exchange. The app loads all `currency.ninjaTypes` categories at start and again after 10 minutes.
- **7-day avg** is the average exchange price of the last 7 days. poe.ninja gives one point per day (the `sparkline` field). Each day uses the exalted price of that day, so a change in the Exalted Orb price does not move the average of other currencies. "now N% lower" compares the current price with the average.
- **Trade** is the best bulk offer on the trade site (`/api/trade2/exchange`), paid in Exalted Orbs. For Exalted Orbs the offer is paid in Divine Orbs and shown as "N ex per div".
- Only the best offer is shown, because the next offers often have joke prices (for example 1 div for 1 ex).
- The bulk exchange has its own rate limit (5 requests in 15 seconds, 10 in 90 seconds). The same currency within 5 minutes uses a cached result.
- The trade ids of currencies (`/api/trade2/data/static`) are cached for 24 hours in `%LOCALAPPDATA%\PoE2LootAdvisor\trade-static.json`.

### Other exchange items

Uncut gems, waystones, fragments, runes, essences, soul cores and other items get the same CURRENCY card when poe.ninja or the trade bulk exchange knows their name. Uncut gems and waystones are listed with their level or tier, for example "Uncut Skill Gem (Level 12)" and "Waystone (Tier 15)". The app adds the `Level` or `Waystone Tier` property of the item to the name.

### Unique prices

An identified unique gets a CHECK MANUALLY card with a price line. The search uses the unique name and base type with no stat filters, so the price is the floor price of the unique. The rolls of your item can make it worth more. poe.ninja has no unique prices for PoE2, so only the trade site is used.

## Card font

The card uses the Path of Exile font "Fontin SmallCaps" and "Fontin" when they are installed in Windows. Otherwise it uses Segoe UI. The app does not read font files from the game folder. To get the game look, install the free Fontin fonts from exljbris (https://www.exljbris.com/fontin.html) for all users, then restart the app.

## Requirements

- Windows 11
- The game in windowed fullscreen mode, with the English language
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) to build the app, or the .NET 10 Desktop Runtime to run a published build

## Install and update

1. Download `poe2-loot-advisor-win-Setup.exe` from the latest [release](https://github.com/orcunturkol/poe2-loot-advisor/releases/latest).
2. Run it. The app installs to `%LOCALAPPDATA%\poe2-loot-advisor` and adds a desktop and Start menu shortcut. You do not need admin rights.

The setup file is not code-signed, so Windows SmartScreen can show a warning. Select "More info", then "Run anyway".

The installed app checks GitHub for a new release 10 seconds after start and then every 6 hours. It downloads the update in the background and shows a tray message. Select **Restart to update** in the tray menu, or the update installs at the next start. A copy that you build yourself does not update.

Your settings are in `%APPDATA%\PoE2LootAdvisor\rules.json`. The first start copies the shipped `rules.json` there. An update does not change this file, so new settings in a new version do not come to your copy. To get the new defaults, delete the file and restart the app.

## Build from source

Run these commands in the repository folder:

```powershell
dotnet test PoE2LootAdvisor.slnx
dotnet publish src/App -c Release -o C:\Tools\PoE2LootAdvisor
```

## Release

1. Set the new version in `<Version>` in `src/App/App.csproj`, and commit.
2. Push a tag with the same version: `git tag v0.2.0` and `git push origin v0.2.0`.

Versions follow [Semantic Versioning](https://semver.org/). The public contract of this app is:

- `rules.json`: its fields, their meaning, and its location `%APPDATA%\PoE2LootAdvisor\rules.json`
- the command-line options `--measure` and `--demo`
- the requirements: Windows 10/11 x64, and the game copy key Ctrl+C
- the card decisions and the tray menu items

A change that breaks the contract is MAJOR, a new feature is MINOR, a fix is PATCH. While the version is 0.y.z, a breaking change is MINOR. Because an update does not change the user's `rules.json`, a new required field in `rules.json` is a breaking change.

The `Release` workflow tests the code, packs the app with [Velopack](https://velopack.io) and publishes the GitHub release. The workflow stops if the tag and `<Version>` are different. The `CI` workflow tests every push to `main` and every pull request.

## Run

1. Start `PoE2LootAdvisor.exe`. An icon appears in the system tray.
2. Start the game.
3. Put the cursor on an item and push Ctrl+C.

The card stays until you click it (left or right mouse button). The click goes to the card only, not to the game, and the game keeps the focus. A new item replaces the old card. Set `overlaySeconds` to hide the card after a time.

Tray menu (right-click the icon):

| Item | Action |
|---|---|
| Pause / Resume | Stops or starts the cards. |
| Upgrade mode | On: Ctrl+C on equipment shows the UPGRADE CHECK card. Off: the normal loot card. |
| Character level | Level up (+1), level down (−1), or a level from the list. Used by the upgrade check. |
| Restart to update | Shows when a new version is downloaded. Restarts the app on the new version. |
| Open rules.json | Opens `%APPDATA%\PoE2LootAdvisor\rules.json` in your editor. |
| Exit | Closes the app. |

Command-line options:

| Option | Action |
|---|---|
| `--demo` | Shows one card for each decision, to test the overlay. |
| `--measure` | Writes timing to `%TEMP%\PoE2LootAdvisor-timing.log`. The log contains only times, never item text. |

## rules.json

The app loads `rules.json` again when you save it. If the file has an error, a tray message tells you, and the app keeps the last good rules. The file can contain `//` comments.

| Field | Type | Meaning |
|---|---|---|
| `overlaySeconds` | number ≥ 0 | Seconds before the card hides. 0: the card stays until you click it. |
| `preferRegalShards` | true / false | `true`: rare items that match no other rule get DISENCHANT. `false`: they get VENDOR. |
| `market.minGoodStats` | number | Good stats a rare item needs for MARKET. |
| `market.minLife` | object | Item class → minimum life for a good stat. It must have a `"default"` entry. |
| `market.minResistance` | number | Minimum value of one element for a good stat. |
| `market.minTotalResistance` | number | Minimum total resistance for a good stat, when no element reaches `minResistance`. |
| `market.minSpirit` | number | Minimum spirit for a good stat. |
| `market.minBootsMovementSpeed` | number | Minimum movement speed on boots for a good stat. |
| `market.bootsComboMinTotalResistance` | number | Boots with enough movement speed and this total resistance get MARKET. |
| `market.maxGoodTier` | number | A mod with this tier or better counts as a good stat. Tier 1 is the best. |
| `market.tierTags` | list | Mod tags for the tier rule, for example `"Damage"`, `"Critical"`, `"Speed"`. |
| `market.countRuneMods` | true / false | `false`: mods from socketed runes do not count for the market. |
| `market.minWeaponPhysicalDps` | number | A rare weapon at or above this physical DPS gets MARKET. |
| `market.minWeaponDps` | object | Item class → total DPS for MARKET. It must have a `"default"` entry. |
| `market.defence` | object | One entry for each item class, for example `"Body Armours"`. Each entry has `armour`, `evasion` and `energyShield`. One value at or above its threshold is one good stat. Use `null` to turn a defence off. |
| `market.defenceAlone` | object | Same format as `defence`. One value at or above its threshold gives MARKET. |
| `craft.enabled` | true / false | Shows the "Try crafting" line. |
| `craft.minGoodStats` | number | Good stats a normal, magic or rare item needs for the craft hint. |
| `price.enabled` | true / false | Asks the trade site for prices on MARKET cards. |
| `price.league` | text | Trade league, for example `"Conquerors of Wraeclast"`. |
| `price.status` | text | `"securable"` (instant buyout) or `"online"`. |
| `price.minRollPercent` | 1-100 | The search asks for this percent of your item's values. |
| `price.listings` | 1-10 | How many of the cheapest listings to read. |
| `currency.exchangePrices` | true / false | Shows the poe.ninja exchange price on CURRENCY cards. |
| `currency.tradePrices` | true / false | Shows the best bulk offer from the trade site on CURRENCY cards. |
| `currency.ninjaTypes` | list | poe.ninja categories, for example `"Currency"`, `"Runes"`, `"Essences"`. |
| `currency.tradeStatus` | text | Bulk offer status: `"online"` or `"any"`. |
| `upgrade.characterLevel` | 1-100 | Start level for the upgrade check, when the tray menu has not set one. Optional, default 76. |
| `upgrade.ascendancy` | text | Shown on the UPGRADE CHECK card. Optional, default "Assassin". |
| `upgrade.minGainPercent` | 1-500 | How much better each main stat must be. Optional, default 20. |
| `upgrade.listings` | 1-10 | How many upgrade listings to read. Optional, default 3. |
| `salvage.socketMaterial` | text | The material that the card shows for sockets. |
| `salvage.qualityMaterials` | object | Item class → material for quality, for example `"Wands": "Arcanist's Etcher"`. Quality on a class that is not in this list does not cause SALVAGE. |

Item class names must be the same as the `Item Class:` line of the copied item text. Letter case is not important.

## Known limits

- The parser reads the item text format of the samples in `tests/Tests/Fixtures`. Unique, unidentified, corrupted items, uncut gems and waystones have no sample yet.
- "+N to Level of all … Skills" is not used yet, because no sample has this line.
- No real sample has chaos damage on a weapon. The app reads `Chaos Damage: 10-30` and ignores a value in another format.
- The stat matching uses the English mod text, for example `+94 to maximum Life`.
- The starting thresholds in `rules.json` are estimates. Adjust them to your game.
- The price is the lowest asking price of similar items. Rare items with many filters can have few listings.
- Unique prices ignore the rolls of the item.
- The uncut gem and waystone names come from poe.ninja and the trade site. No clipboard sample of these items exists yet.

## Project layout

```
src/Core     Parser, rule engine, rules.json loader (no UI)
src/App      WPF overlay, tray icon, clipboard listener, rules.json
tests/Tests  xUnit tests and item text fixtures
```

To add a test item, save its Ctrl+C text in `tests/Tests/Fixtures/<name>.txt` and add a test in `ItemParserTests.cs`.
