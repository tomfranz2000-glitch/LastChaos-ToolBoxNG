# Dimension Gate Editor

Open **Dimension Gate Editor** in the Toolbox editor list. It reads the configured content database and uses the selected working language for monster and item names. The game database needs migrations 0047 and 0048 and their authored seeds.

| Tab | What you can change |
| --- | --- |
| Encounter tiers | Choose the monster, pack size, timer in seconds and spawn group for each 50-kill range. **Choose monster** supports searching by ID or name. **View spawn group** opens the selected tier’s positions. |
| Spawn groups | Edit each slot’s world X, world Z, heading in degrees and map layer. Copy a group to give a tier its own placements. Each group can be reused by several tiers and needs at least as many slots as its largest assigned pack. |
| Reward tiers | Assign each of the ten permanent stats its first qualifying kill and points per kill, in hundredths. Change the preview best score to see exactly what each unlocked stat awards. |
| Rules & title | Set the minimum level, optional maximum level (0 for unlimited), daily entries per character and the title item awarded at 1,000 kills. The picker lists eligible title items. |
| Entrance | Adjust zone 11’s arrival rectangle and map layer. To place the player at a single point, set both X bounds and both Z bounds equal. The preview shows the actual midpoint. **Save entrance** saves this tab independently. |

The timer starts with each pack. When the arena empties early the next pack arrives immediately. Monsters target the player on spawn. Each of the 20 species lasts for 50 kills and the previous tier must clear before the next species appears. The Keeper, one-hour time limit, 1,000-kill finish and these wave rules are fixed in the game code.

Rewards accumulate from the character’s best **single run**. With attack set to start at kill 100 and grow by 1.00 per kill, a best of 99 gives no attack, 100 gives +1 and 110 gives +11. Fractional rates accumulate before the server rounds down to whole stat points. To change the base stats of an assigned monster, use **NPC Editor**. To edit a title’s definition or item, use **Title Editor** or **Item Editor**.

**Save balance changes** writes the four Gate balance tables together. The entrance belongs to the first start position in `t_zonedata`. Saving it preserves other positions and zones. Restart GameServer to load saved changes. The main window’s **Record content changes** action captures saved authored data in the game checkout. Character records, claimed titles and admission history are kept separately.

The editor validates the map dimensions and layers from the database. When the assembled GameServer terrain is available it also checks walkability and rejects monster spawns in peace areas. Toolbox finds the server runtime from the selected game checkout or the checkout containing the configured client. The Spawn groups and Entrance tabs show terrain coverage. On a database-only workstation, check new placements against the server map before deployment.
