# LootGoblin

LootGoblin is a lightweight Rust plugin for Oxide/uMod that notifies players when they receive a researchable item they have not learned yet.

It is designed for modded Rust servers where blueprint progression matters and players can easily lose track of which items are still missing. LootGoblin stays deliberately small: it does not automate research, does not change loot, and does not add intrusive UI. It simply tells the player when a newly received item can still be learned.

## Features

- Detects newly received unknown researchable items
- Ignores internal inventory moves
- Supports normal player inventory containers
- Supports nested item containers such as backpacks when they are part of the player's inventory tree
- Optional chat notifications
- Optional sound notifications
- Per-player enable and disable settings
- Per-player chat notification setting
- Per-player sound selection
- Configurable sound list
- Configurable default sound
- Configurable chat prefix and message text
- Optional permission requirement
- Optional filtering for scrap and components
- Notification cooldown per player and item type
- Debug mode for item and container resolution

## Why this exists

On some modded Rust servers, items can only be crafted after they have been found and researched manually. During active looting, it becomes easy to miss an important item, especially when backpacks, crates, components, and inventory transfers all turn the UI into a small warehouse incident.

LootGoblin solves exactly that problem:

> When a player receives an item they can research but have not learned yet, the plugin can notify them by chat message and/or sound.

## Installation

1. Download `LootGoblin.cs`.
2. Place it into your server plugin directory:

```text
oxide/plugins/
```

3. Reload the plugin:

```bash
oxide.reload LootGoblin
```

Or restart the server if you prefer the dramatic version.

## Permissions

LootGoblin registers the following permission:

| Permission | Description |
|---|---|
| `lootgoblin.use` | Allows a player to use LootGoblin when permission checks are enabled |

By default, permission checks are disabled in the config:

```json
"Require permission": false
```

When `Require permission` is set to `true`, players need `lootgoblin.use`.

Grant the permission to one player:

```bash
oxide.grant user <playername_or_steamid> lootgoblin.use
```

Grant the permission to the default group:

```bash
oxide.grant group default lootgoblin.use
```

Revoke the permission from a player:

```bash
oxide.revoke user <playername_or_steamid> lootgoblin.use
```

## Player Commands

Players can control LootGoblin for themselves. The plugin stores these choices per player.

### Main Command: `/lg`

The `/lg` command controls whether LootGoblin is enabled for the player.

| Command | Description |
|---|---|
| `/lg` | Shows help |
| `/lg help` | Shows help |
| `/lg on` | Enables LootGoblin notifications for the player |
| `/lg off` | Disables LootGoblin notifications for the player |
| `/lg status` | Shows the player's current LootGoblin settings |

### `/lg on`

Enables LootGoblin for the player.

This means the player can receive notifications when they loot an unknown researchable item, as long as at least one notification channel is enabled.

```text
/lg on
```

### `/lg off`

Disables LootGoblin completely for the player.

When disabled, the player will not receive chat or sound notifications from LootGoblin.

```text
/lg off
```

### `/lg status`

Shows the current player settings:

- whether LootGoblin is enabled
- whether chat notifications are enabled
- whether sound notifications are enabled
- which sound is selected

```text
/lg status
```

Example output:

```text
[LootGoblin] LootGoblin: enabled
[LootGoblin] Chat notifications: enabled
[LootGoblin] Sound notifications: enabled (Item Unlock)
```

## Chat Notification Commands

The `/lgchat` command controls chat notifications only.

| Command | Description |
|---|---|
| `/lgchat` | Shows current chat notification status |
| `/lgchat status` | Shows current chat notification status |
| `/lgchat on` | Enables chat notifications |
| `/lgchat 1` | Enables chat notifications |
| `/lgchat off` | Disables chat notifications |
| `/lgchat 0` | Disables chat notifications |

### `/lgchat on`

Enables chat notifications for the player.

```text
/lgchat on
```

When enabled, the player receives a chat message when they loot an unknown researchable item.

Example:

```text
[LootGoblin] Unknown item: Assault Rifle
```

### `/lgchat off`

Disables chat notifications for the player.

```text
/lgchat off
```

This does not disable LootGoblin entirely. Sound notifications can still work if they are enabled.

## Sound Notification Commands

The `/lgsound` command controls sound notifications and sound selection.

| Command | Description |
|---|---|
| `/lgsound` | Shows available sound options |
| `/lgsound list` | Shows available sound options |
| `/lgsound on` | Enables sound using the configured default sound |
| `/lgsound off` | Disables sound notifications |
| `/lgsound test` | Plays the currently selected sound |
| `/lgsound 1` to `/lgsound 10` | Selects a specific sound option |

### `/lgsound list`

Shows all configured sound options and marks the currently selected option.

```text
/lgsound list
```

Example:

```text
[LootGoblin] Available sound options:
[LootGoblin] off. Off
[LootGoblin] 1. Goblin Alarm
[LootGoblin] 2. Item Unlock (current)
...
```

### `/lgsound on`

Enables sound notifications using the configured default sound option.

```text
/lgsound on
```

The default sound option is controlled by:

```json
"Default sound option": 1
```

### `/lgsound off`

Disables sound notifications for the player.

```text
/lgsound off
```

This does not disable LootGoblin entirely. Chat notifications can still work if they are enabled.

### `/lgsound test`

Plays the currently selected sound for the player.

```text
/lgsound test
```

If sound is disabled for the player, the plugin tells them to select a sound first.

### `/lgsound 1-10`

Selects one of the configured sound options.

```text
/lgsound 2
```

After selecting a sound, LootGoblin immediately plays it as a preview.

## Player Settings Behavior

LootGoblin has three independent player-level settings:

| Setting | Controlled by | Description |
|---|---|---|
| LootGoblin enabled | `/lg on`, `/lg off` | Master switch for the player |
| Chat enabled | `/lgchat on`, `/lgchat off` | Controls chat notifications |
| Sound selected | `/lgsound on`, `/lgsound off`, `/lgsound 1-10` | Controls sound notifications and selected sound |

A player receives a notification only when:

1. the player has access to LootGoblin,
2. LootGoblin is enabled for the player,
3. at least one notification channel is enabled,
4. the item is researchable,
5. the item is not already learned,
6. the item is not filtered by config,
7. the item is not currently on cooldown.

So yes, there is actual logic here instead of the classic plugin strategy of screaming at the player every time an item blinks into existence.

## Default Configuration

After first load, LootGoblin creates a config file similar to this:

```json
{
  "Enable chat message": true,
  "Enable sound": true,
  "Enable LootGoblin by default": false,
  "Enable chat by default": true,
  "Ignore scrap": true,
  "Ignore components": true,
  "Notification cooldown seconds": 5.0,
  "Chat prefix": "[LootGoblin]",
  "Unknown item message": "Unknown item: {0}",
  "Require permission": false,
  "Default sound option": 1,
  "Sound options": [
    {
      "Name": "Goblin Alarm",
      "Effect": "assets/prefabs/locks/keypad/effects/lock.code.denied.prefab"
    },
    {
      "Name": "Item Unlock",
      "Effect": "assets/bundled/prefabs/fx/item_unlock.prefab"
    },
    {
      "Name": "Research Success",
      "Effect": "assets/prefabs/deployable/research table/effects/research-success.prefab"
    },
    {
      "Name": "Keypad Unlock",
      "Effect": "assets/prefabs/locks/keypad/effects/lock.code.unlock.prefab"
    },
    {
      "Name": "Slot Payout",
      "Effect": "assets/prefabs/misc/casino/slotmachine/effects/payout.prefab"
    },
    {
      "Name": "Slot Jackpot",
      "Effect": "assets/prefabs/misc/casino/slotmachine/effects/payout_jackpot.prefab"
    },
    {
      "Name": "Collect Plant",
      "Effect": "assets/bundled/prefabs/fx/collect/collect plant.prefab"
    },
    {
      "Name": "Collect Mushroom",
      "Effect": "assets/bundled/prefabs/fx/collect/collect mushroom.prefab"
    },
    {
      "Name": "Repair Full",
      "Effect": "assets/bundled/prefabs/fx/build/repair_full.prefab"
    },
    {
      "Name": "Promote Metal",
      "Effect": "assets/bundled/prefabs/fx/build/promote_metal.prefab"
    }
  ],
  "Debug": false
}
```

## Configuration Reference

### `Enable chat message`

```json
"Enable chat message": true
```

Global server-side switch for chat notifications.

| Value | Behavior |
|---|---|
| `true` | Chat notifications are available |
| `false` | Chat notifications are disabled globally |

If this is `false`, players cannot enable chat notifications with `/lgchat on`.

### `Enable sound`

```json
"Enable sound": true
```

Global server-side switch for sound notifications.

| Value | Behavior |
|---|---|
| `true` | Sound notifications are available |
| `false` | Sound notifications are disabled globally |

If this is `false`, player sound selections are ignored.

### `Enable LootGoblin by default`

```json
"Enable LootGoblin by default": false
```

Controls whether LootGoblin is active for players who have not made their own choice yet.

| Value | Behavior |
|---|---|
| `true` | New players have LootGoblin enabled by default |
| `false` | New players must enable it with `/lg on` |

This is the main opt-in or opt-out behavior for the plugin.

For a quiet server rollout, keep it `false`.

For a server where the feature should be available immediately, set it to `true`.

### `Enable chat by default`

```json
"Enable chat by default": true
```

Controls whether chat notifications are enabled for players who have not made their own chat choice yet.

| Value | Behavior |
|---|---|
| `true` | Chat notifications are enabled by default |
| `false` | Players must enable chat with `/lgchat on` |

This only matters when LootGoblin itself is enabled for the player.

### `Ignore scrap`

```json
"Ignore scrap": true
```

Controls whether scrap should be ignored.

| Value | Behavior |
|---|---|
| `true` | Scrap never triggers notifications |
| `false` | Scrap can be evaluated like any other item |

Usually this should stay `true`.

### `Ignore components`

```json
"Ignore components": true
```

Controls whether component-category items should be ignored.

| Value | Behavior |
|---|---|
| `true` | Components do not trigger notifications |
| `false` | Components can be evaluated |

Most servers should keep this enabled to reduce noise.

### `Notification cooldown seconds`

```json
"Notification cooldown seconds": 5.0
```

Cooldown per player and item shortname.

This prevents repeated notifications for the same item type within a short time window.

Example:

```json
"Notification cooldown seconds": 10.0
```

With this setting, a player will not receive another notification for the same item type for 10 seconds.

### `Chat prefix`

```json
"Chat prefix": "[LootGoblin]"
```

Prefix used for all chat messages sent by the plugin.

Example:

```json
"Chat prefix": "[LG]"
```

Result:

```text
[LG] Unknown item: Assault Rifle
```

### `Unknown item message`

```json
"Unknown item message": "Unknown item: {0}"
```

Message shown when an unknown researchable item is detected.

`{0}` is replaced with the item display name.

Examples:

```json
"Unknown item message": "You have not researched: {0}"
```

```json
"Unknown item message": "Researchable item found: {0}"
```

Important: the message must contain `{0}`. If it does not, LootGoblin resets it to the default message because apparently even strings need supervision.

### `Require permission`

```json
"Require permission": false
```

Controls whether players need the `lootgoblin.use` permission.

| Value | Behavior |
|---|---|
| `false` | All players can use LootGoblin |
| `true` | Only players with `lootgoblin.use` can use LootGoblin |

Recommended for public servers:

```json
"Require permission": false
```

Recommended for staged rollout or VIP-only testing:

```json
"Require permission": true
```

### `Default sound option`

```json
"Default sound option": 1
```

Controls which sound is selected when a player uses:

```text
/lgsound on
```

The number must match one of the configured sound options.

If the value is invalid, LootGoblin resets it to the default.

### `Sound options`

```json
"Sound options": [
  {
    "Name": "Goblin Alarm",
    "Effect": "assets/prefabs/locks/keypad/effects/lock.code.denied.prefab"
  }
]
```

Defines the sounds players can select with `/lgsound 1-10`.

Each sound option has:

| Field | Description |
|---|---|
| `Name` | Display name shown to players |
| `Effect` | Rust effect prefab path played for the player |

The current plugin expects exactly 10 sound options. If the list is missing or invalid, it restores the default sound list.

### `Debug`

```json
"Debug": false
```

Enables detailed debug output in the server console.

| Value | Behavior |
|---|---|
| `false` | Normal operation |
| `true` | Prints item, container, owner, and parent-chain debug information |

Use this when testing inventory behavior, especially with backpack plugins.

Do not leave this enabled forever unless you enjoy console spam as a personality trait.

## Data Storage

LootGoblin stores player choices in:

```text
oxide/data/LootGoblin.json
```

Stored values include:

- whether each player enabled or disabled LootGoblin
- whether each player enabled or disabled chat notifications
- which sound option each player selected

The plugin saves data on unload and server save.

## How Detection Works

LootGoblin listens for items being added to player inventory containers.

When an item is added, the plugin checks:

1. whether the container belongs to the player,
2. whether the item was already known in the player's inventory,
3. whether the item is only being moved internally,
4. whether the player has access,
5. whether the player enabled LootGoblin,
6. whether chat or sound notifications are enabled,
7. whether the item is researchable,
8. whether the item is already learned,
9. whether the item is ignored by config,
10. whether the cooldown allows another notification.

Only then does LootGoblin notify the player.

## Internal Inventory Move Handling

Rust fires item remove and add hooks when players move items between inventory containers. Without protection, a plugin could falsely notify players just because they moved an item from main inventory to belt, wear, or backpack.

LootGoblin tracks known item UIDs and uses a short transfer grace window to detect internal moves.

Default internal transfer grace window:

```text
0.25 seconds
```

This is not exposed as a config setting in the current version.

## Backpack and Nested Container Support

LootGoblin resolves ownership through container parent chains. This allows it to support item-backed nested containers such as backpacks when they are connected to the player's inventory tree.

The plugin avoids scanning all players for every item event. Instead, it walks the parent chain of the relevant container.

Maximum parent-chain depth:

```text
8
```

This is an internal safety limit and not exposed as a config setting.

## Notification Rules

A notification is sent only for items that are:

- valid item definitions
- blueprint-backed
- researchable
- not default blueprints
- not already unlocked by the player
- not ignored by config

A notification is not sent for:

- items that are already known
- non-researchable items
- default blueprint items
- ignored scrap
- ignored components
- internal inventory moves
- players without access when permission mode is enabled
- players with LootGoblin disabled
- players with both chat and sound disabled
- items currently on notification cooldown

## Recommended Server Setup

### Opt-in setup

Players must enable LootGoblin manually.

```json
"Enable LootGoblin by default": false,
"Enable chat by default": true,
"Require permission": false
```

Players use:

```text
/lg on
```

### Enabled by default setup

All players have LootGoblin enabled unless they disable it.

```json
"Enable LootGoblin by default": true,
"Enable chat by default": true,
"Require permission": false
```

Players can opt out:

```text
/lg off
```

### Permission-based setup

Only selected players can use LootGoblin.

```json
"Enable LootGoblin by default": true,
"Require permission": true
```

Grant access:

```bash
oxide.grant user <playername_or_steamid> lootgoblin.use
```

### Sound-only setup

Disable chat globally and let players use sounds only.

```json
"Enable chat message": false,
"Enable sound": true
```

Players can select a sound:

```text
/lgsound list
/lgsound 2
```

### Chat-only setup

Disable sound globally.

```json
"Enable chat message": true,
"Enable sound": false
```

## Example Player Flow

A player joins the server.

If LootGoblin is not enabled by default, they run:

```text
/lg on
```

They check their status:

```text
/lg status
```

They choose a sound:

```text
/lgsound list
/lgsound 2
/lgsound test
```

They disable chat because they only want sound:

```text
/lgchat off
```

Later, they can disable LootGoblin completely:

```text
/lg off
```

## Admin Notes

- Reloading the plugin does not wipe player settings.
- Invalid config values are automatically repaired where possible.
- The sound list must contain exactly 10 valid entries.
- Debug mode is useful when testing custom backpack behavior.
- Permission mode is optional and disabled by default.
- The plugin is designed to avoid global player inventory scans during item events.

## Compatibility

LootGoblin is built for Rust servers using Oxide/uMod.

It should work with:

- vanilla inventory containers
- belt inventory
- wear inventory
- nested item containers connected to the player inventory tree
- many backpack-style plugins, depending on how they implement ownership and parent containers

Backpack plugins that use unusual container ownership may require testing with `Debug` enabled.

## Troubleshooting

### Players do not receive notifications

Check:

1. Is LootGoblin enabled for the player?

```text
/lg status
```

2. Is the item actually researchable?
3. Has the player already learned the blueprint?
4. Is the item ignored by config?
5. Are chat or sound notifications enabled?
6. Is `Require permission` enabled?
7. Does the player have `lootgoblin.use`?
8. Is the item on cooldown?

### `/lg` says the player has no permission

Either grant the permission:

```bash
oxide.grant user <playername_or_steamid> lootgoblin.use
```

Or disable permission checks:

```json
"Require permission": false
```

### Sound does not play

Check:

1. Is `"Enable sound"` set to `true`?
2. Did the player disable sound with `/lgsound off`?
3. Is the selected sound valid?
4. Does `/lgsound test` play anything?
5. Is the configured effect path valid?

### Chat does not show

Check:

1. Is `"Enable chat message"` set to `true`?
2. Did the player disable chat with `/lgchat off`?
3. Is LootGoblin enabled with `/lg on`?
4. Is the item actually unknown and researchable?

### Backpack items do not trigger notifications

Enable debug mode:

```json
"Debug": true
```

Then test the backpack behavior and inspect the server console output.

LootGoblin needs to resolve the backpack container back to the owning player through the item/container parent chain.

## Development

Repository:

```text
https://github.com/uxturbo/lootgoblin
```

Main plugin file:

```text
LootGoblin.cs
```

## License

This project is licensed under the MIT License.

See the `LICENSE` file for details.

## Author

Created by C470.
