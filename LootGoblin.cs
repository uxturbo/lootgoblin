using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Oxide.Core;
using UnityEngine;

namespace Oxide.Plugins
{
    [Info("LootGoblin", "uxturbo", "1.0.0")]
    [Description("Notifies players when they receive a researchable item they have not learned yet.")]
    public class LootGoblin : RustPlugin
    {
        #region Constants

        private const string PermissionUse = "lootgoblin.use";
        private const string DataFileName = "LootGoblin";

        /// <summary>
        /// Short grace window used to distinguish real loot events from internal inventory moves.
        /// Rust fires remove/add hooks when a player moves an item between inventory containers.
        /// </summary>
        private const float InventoryTransferGraceSeconds = 0.25f;

        /// <summary>
        /// Safety limit for walking container parent chains.
        /// This prevents accidental infinite recursion if another plugin creates broken container references.
        /// </summary>
        private const int MaxContainerParentDepth = 8;

        #endregion

        #region Fields

        private Configuration _config;
        private StoredData _storedData;

        /// <summary>
        /// Per-player cooldown tracking by item shortname.
        /// Prevents repeated notifications for the same item type within a short period.
        /// </summary>
        private readonly Dictionary<ulong, Dictionary<string, float>> _lastNotifications =
            new Dictionary<ulong, Dictionary<string, float>>();

        /// <summary>
        /// Tracks item UIDs currently known to be inside a player's inventory tree.
        /// This allows LootGoblin to ignore internal moves between main inventory, belt, wear and backpack containers.
        /// </summary>
        private readonly Dictionary<ulong, HashSet<string>> _knownPlayerInventoryItems =
            new Dictionary<ulong, HashSet<string>>();

        /// <summary>
        /// Tracks recently removed inventory items.
        /// If the same item UID is added back shortly afterwards, it was probably moved internally.
        /// </summary>
        private readonly Dictionary<ulong, HashSet<string>> _pendingInventoryRemovals =
            new Dictionary<ulong, HashSet<string>>();

        #endregion

        #region Configuration Models

        private class Configuration
        {
            [JsonProperty("Enable chat message")]
            public bool EnableChatMessage = true;

            [JsonProperty("Enable sound")]
            public bool EnableSound = true;

            [JsonProperty("Enable LootGoblin by default")]
            public bool EnableLootGoblinByDefault = false;

            [JsonProperty("Enable chat by default")]
            public bool EnableChatByDefault = true;

            [JsonProperty("Ignore scrap")]
            public bool IgnoreScrap = true;

            [JsonProperty("Ignore components")]
            public bool IgnoreComponents = true;

            [JsonProperty("Notification cooldown seconds")]
            public double NotificationCooldownSeconds = 5.0;

            [JsonProperty("Chat prefix")]
            public string ChatPrefix = "<color=#8cc63f>[LootGoblin]</color>";

            [JsonProperty("Unknown item message")]
            public string UnknownItemMessage = "Unknown item: <color=#ffd479>{0}</color>";

            [JsonProperty("Require permission")]
            public bool RequirePermission = false;

            [JsonProperty("Default sound option")]
            public int DefaultSoundOption = 1;

            [JsonProperty("Sound options")]
            public List<SoundOption> SoundOptions = new List<SoundOption>
            {
                new SoundOption("Wizard", "assets/prefabs/missions/portal/proceduraldungeon/effects/appear.prefab"),
                new SoundOption("Dragon Knock", "assets/prefabs/misc/chinesenewyear/dragondoorknocker/effects/door_knock_fx.prefab"),
                new SoundOption("Goblin Alarm", "assets/prefabs/locks/keypad/effects/lock.code.denied.prefab"),
                new SoundOption("Collect Mushroom", "assets/bundled/prefabs/fx/collect/collect mushroom.prefab"),
                new SoundOption("Item Unlock", "assets/bundled/prefabs/fx/item_unlock.prefab"),
                new SoundOption("Keypad Unlock", "assets/prefabs/locks/keypad/effects/lock.code.unlock.prefab"),
                new SoundOption("Payout", "assets/prefabs/misc/casino/slotmachine/effects/payout.prefab"),
                new SoundOption("Jackpot", "assets/prefabs/misc/casino/slotmachine/effects/payout_jackpot.prefab"),
                new SoundOption("Head Shake", "assets/rust.ai/agents/fish/shark/effects/bloodcloud.soundonly.prefab"),
                new SoundOption("Present", "assets/prefabs/misc/xmas/advent_calendar/effects/open_advent.prefab")
            };

            [JsonProperty("Debug")]
            public bool Debug = false;
        }

        private class SoundOption
        {
            [JsonProperty("Name")]
            public string Name;

            [JsonProperty("Effect")]
            public string Effect;

            public SoundOption()
            {
            }

            public SoundOption(string name, string effect)
            {
                Name = name;
                Effect = effect;
            }
        }

        #endregion

        #region Data Models

        private class StoredData
        {
            [JsonProperty("Player enabled choices")]
            public Dictionary<string, bool> PlayerEnabledChoices = new Dictionary<string, bool>();

            [JsonProperty("Player chat choices")]
            public Dictionary<string, bool> PlayerChatChoices = new Dictionary<string, bool>();

            [JsonProperty("Player sound choices")]
            public Dictionary<string, int> PlayerSoundChoices = new Dictionary<string, int>();
        }

        #endregion

        #region Oxide Lifecycle

        protected override void LoadDefaultConfig()
        {
            _config = new Configuration();
            SaveConfig();
        }

        protected override void LoadConfig()
        {
            base.LoadConfig();

            try
            {
                _config = Config.ReadObject<Configuration>();

                if (_config == null)
                {
                    PrintWarning("Config was empty. Creating a new default config.");
                    LoadDefaultConfig();
                    return;
                }

                EnsureConfigIsValid();
            }
            catch
            {
                PrintWarning("Config could not be loaded. Creating a new default config.");
                LoadDefaultConfig();
            }
        }

        protected override void SaveConfig()
        {
            Config.WriteObject(_config, true);
        }

        private void Init()
        {
            permission.RegisterPermission(PermissionUse, this);
            LoadData();

            PrintWarning("LootGoblin loaded.");
        }

        private void OnServerInitialized()
        {
            timer.Once(1f, SeedKnownItemsForActivePlayers);
        }

        private void Unload()
        {
            SaveData();
        }

        private void OnServerSave()
        {
            SaveData();
        }

        private void OnPlayerInit(BasePlayer player)
        {
            timer.Once(1f, () => SeedKnownItemsForPlayer(player));
        }

        private void OnPlayerDisconnected(BasePlayer player, string reason)
        {
            if (player == null)
            {
                return;
            }

            _knownPlayerInventoryItems.Remove(player.userID);
            _pendingInventoryRemovals.Remove(player.userID);
            _lastNotifications.Remove(player.userID);
        }

        #endregion

        #region Chat Commands

        [ChatCommand("lg")]
        private void LgCommand(BasePlayer player, string command, string[] args)
        {
            if (player == null)
            {
                return;
            }

            if (!HasAccess(player))
            {
                SendChatMessage(player, "You do not have permission to use LootGoblin.");
                return;
            }

            if (args == null || args.Length == 0 || args[0].Equals("help", StringComparison.OrdinalIgnoreCase))
            {
                SendHelp(player);
                return;
            }

            if (args[0].Equals("on", StringComparison.OrdinalIgnoreCase))
            {
                SetPlayerEnabledChoice(player, true);
                SendChatMessage(player, "LootGoblin has been enabled for you.");
                return;
            }

            if (args[0].Equals("off", StringComparison.OrdinalIgnoreCase))
            {
                SetPlayerEnabledChoice(player, false);
                SendChatMessage(player, "LootGoblin has been disabled for you.");
                return;
            }

            if (args[0].Equals("status", StringComparison.OrdinalIgnoreCase))
            {
                SendStatus(player);
                return;
            }

            SendChatMessage(player, "Unknown command. Use /lg help.");
        }

        [ChatCommand("lgchat")]
        private void LgChatCommand(BasePlayer player, string command, string[] args)
        {
            if (player == null)
            {
                return;
            }

            if (!HasAccess(player))
            {
                SendChatMessage(player, "You do not have permission to use LootGoblin.");
                return;
            }

            if (args == null || args.Length == 0 || args[0].Equals("status", StringComparison.OrdinalIgnoreCase))
            {
                SendChatStatus(player);
                return;
            }

            if (args[0].Equals("on", StringComparison.OrdinalIgnoreCase) || args[0].Equals("1", StringComparison.OrdinalIgnoreCase))
            {
                SetPlayerChatChoice(player, true);
                SendChatMessage(player, "LootGoblin chat notifications have been enabled for you.");
                return;
            }

            if (args[0].Equals("off", StringComparison.OrdinalIgnoreCase) || args[0].Equals("0", StringComparison.OrdinalIgnoreCase))
            {
                SetPlayerChatChoice(player, false);
                SendChatMessage(player, "LootGoblin chat notifications have been disabled for you.");
                return;
            }

            SendChatMessage(player, "Unknown command. Use /lgchat on or /lgchat off.");
        }

        [ChatCommand("lgsound")]
        private void LgSoundCommand(BasePlayer player, string command, string[] args)
        {
            if (player == null)
            {
                return;
            }

            if (!HasAccess(player))
            {
                SendChatMessage(player, "You do not have permission to use LootGoblin.");
                return;
            }

            if (args == null || args.Length == 0 || args[0].Equals("list", StringComparison.OrdinalIgnoreCase))
            {
                SendSoundOptions(player);
                return;
            }

            if (args[0].Equals("off", StringComparison.OrdinalIgnoreCase))
            {
                SetPlayerSoundChoice(player, 0);
                SendChatMessage(player, "LootGoblin sound has been turned off for you.");
                return;
            }

            if (args[0].Equals("on", StringComparison.OrdinalIgnoreCase))
            {
                SetPlayerSoundChoice(player, _config.DefaultSoundOption);

                SoundOption defaultSoundOption = GetSoundOption(_config.DefaultSoundOption);

                SendChatMessage(player, $"LootGoblin sound has been turned on: <color=#ffd479>{defaultSoundOption.Name}</color>");
                PlaySound(player, defaultSoundOption.Effect);
                return;
            }

            if (args[0].Equals("test", StringComparison.OrdinalIgnoreCase))
            {
                if (IsPlayerSoundOff(player))
                {
                    SendChatMessage(player, "Your LootGoblin sound is turned off. Use /lgsound 1-10 to select a sound.");
                    return;
                }

                PlaySound(player);
                SendChatMessage(player, "Played your current LootGoblin sound.");
                return;
            }

            int selectedOption;

            if (!int.TryParse(args[0], out selectedOption))
            {
                SendChatMessage(player, $"Invalid sound option. Use /lgsound 1-{_config.SoundOptions.Count}, /lgsound off, or /lgsound list.");
                return;
            }

            if (!IsValidSoundOption(selectedOption))
            {
                SendChatMessage(player, $"Invalid sound option. Use /lgsound 1-{_config.SoundOptions.Count}, /lgsound off, or /lgsound list.");
                return;
            }

            SoundOption soundOption = GetSoundOption(selectedOption);

            SetPlayerSoundChoice(player, selectedOption);

            SendChatMessage(player, $"Sound option {selectedOption} selected: <color=#ffd479>{soundOption.Name}</color>");
            PlaySound(player, soundOption.Effect);
        }

        #endregion

        #region Item Hooks

        private void OnItemRemovedFromContainer(ItemContainer container, Item item)
        {
            if (container == null || item == null)
            {
                return;
            }

            BasePlayer player = ResolvePlayerFromContainer(container, item);

            DebugItemContainerContext("OnItemRemovedFromContainer", container, item, player);

            if (player == null)
            {
                return;
            }

            if (!IsPlayerInventoryContainer(player, container, item))
            {
                return;
            }

            ulong playerId = player.userID;
            string itemUid = GetItemUid(item);

            RememberKnownPlayerInventoryItem(playerId, itemUid);
            MarkPendingInventoryRemoval(playerId, itemUid);

            timer.Once(InventoryTransferGraceSeconds, () =>
            {
                FinalizePendingInventoryRemoval(playerId, itemUid);
            });
        }

        private void OnItemAddedToContainer(ItemContainer container, Item item)
        {
            if (container == null || item == null)
            {
                return;
            }

            BasePlayer player = ResolvePlayerFromContainer(container, item);

            DebugItemContainerContext("OnItemAddedToContainer", container, item, player);

            if (player == null || !player.IsConnected)
            {
                return;
            }

            if (!IsPlayerInventoryContainer(player, container, item))
            {
                return;
            }

            string itemUid = GetItemUid(item);
            bool wasAlreadyInPlayerInventory = IsKnownPlayerInventoryItem(player.userID, itemUid);

            RememberKnownPlayerInventoryItem(player.userID, itemUid);
            ClearPendingInventoryRemoval(player.userID, itemUid);

            if (wasAlreadyInPlayerInventory)
            {
                DebugLog($"Ignoring internal inventory transfer for {player.displayName}: {item.info?.shortname}");
                return;
            }

            if (!HasAccess(player))
            {
                DebugLog($"Ignoring item for {player.displayName}: missing permission.");
                return;
            }

            if (!IsPlayerLootGoblinEnabled(player))
            {
                DebugLog($"Ignoring item for {player.displayName}: LootGoblin is disabled.");
                return;
            }

            if (!HasAnyNotificationChannelEnabled(player))
            {
                DebugLog($"Ignoring item for {player.displayName}: no notification channel enabled.");
                return;
            }

            ItemDefinition itemDefinition = item.info;

            if (!IsUnknownResearchableItem(player, itemDefinition))
            {
                return;
            }

            if (IsOnCooldown(player.userID, itemDefinition.shortname))
            {
                DebugLog($"Ignoring item for {player.displayName}: cooldown active for {itemDefinition.shortname}.");
                return;
            }

            NotifyUnknownItem(player, itemDefinition);
        }

        #endregion

        #region Config Handling

        private void EnsureConfigIsValid()
        {
            Configuration defaults = new Configuration();

            if (string.IsNullOrWhiteSpace(_config.ChatPrefix))
            {
                _config.ChatPrefix = defaults.ChatPrefix;
            }

            if (string.IsNullOrWhiteSpace(_config.UnknownItemMessage) || !_config.UnknownItemMessage.Contains("{0}"))
            {
                _config.UnknownItemMessage = defaults.UnknownItemMessage;
            }

            if (_config.NotificationCooldownSeconds < 0)
            {
                _config.NotificationCooldownSeconds = defaults.NotificationCooldownSeconds;
            }

            if (_config.SoundOptions == null || _config.SoundOptions.Count != 10)
            {
                _config.SoundOptions = defaults.SoundOptions;
            }

            for (int i = 0; i < _config.SoundOptions.Count; i++)
            {
                SoundOption soundOption = _config.SoundOptions[i];

                if (soundOption == null || string.IsNullOrWhiteSpace(soundOption.Name) || string.IsNullOrWhiteSpace(soundOption.Effect))
                {
                    _config.SoundOptions = defaults.SoundOptions;
                    break;
                }
            }

            if (!IsValidSoundOption(_config.DefaultSoundOption))
            {
                _config.DefaultSoundOption = defaults.DefaultSoundOption;
            }

            SaveConfig();
        }

        #endregion

        #region Data Handling

        private void LoadData()
        {
            try
            {
                _storedData = Interface.Oxide.DataFileSystem.ReadObject<StoredData>(DataFileName);

                if (_storedData == null)
                {
                    _storedData = new StoredData();
                }

                EnsureDataIsValid();
            }
            catch
            {
                _storedData = new StoredData();
            }
        }

        private void EnsureDataIsValid()
        {
            if (_storedData.PlayerEnabledChoices == null)
            {
                _storedData.PlayerEnabledChoices = new Dictionary<string, bool>();
            }

            if (_storedData.PlayerChatChoices == null)
            {
                _storedData.PlayerChatChoices = new Dictionary<string, bool>();
            }

            if (_storedData.PlayerSoundChoices == null)
            {
                _storedData.PlayerSoundChoices = new Dictionary<string, int>();
            }
        }

        private void SaveData()
        {
            Interface.Oxide.DataFileSystem.WriteObject(DataFileName, _storedData);
        }

        #endregion

        #region Player And Container Resolution

        /// <summary>
        /// Resolves the player that owns an inventory container without scanning all players.
        /// This supports normal player containers and item-backed nested containers such as backpacks.
        /// </summary>
        private BasePlayer ResolvePlayerFromContainer(ItemContainer container, Item item = null)
        {
            if (container == null)
            {
                return null;
            }

            if (container.playerOwner != null)
            {
                return container.playerOwner;
            }

            if (item != null)
            {
                BasePlayer itemOwner = item.GetOwnerPlayer();

                if (itemOwner != null)
                {
                    return itemOwner;
                }
            }

            return ResolvePlayerFromContainerParentChain(container, MaxContainerParentDepth);
        }

        /// <summary>
        /// Walks upward through item-backed container ownership.
        /// Example:
        /// looted item -> backpack container -> smallbackpack item -> wear/main container -> player.
        /// </summary>
        private BasePlayer ResolvePlayerFromContainerParentChain(ItemContainer container, int remainingDepth)
        {
            if (container == null || remainingDepth <= 0)
            {
                return null;
            }

            if (container.playerOwner != null)
            {
                return container.playerOwner;
            }

            Item parentItem = container.parent;

            if (parentItem == null)
            {
                return null;
            }

            BasePlayer parentItemOwner = parentItem.GetOwnerPlayer();

            if (parentItemOwner != null)
            {
                return parentItemOwner;
            }

            ItemContainer parentItemContainer = parentItem.parent;

            if (parentItemContainer == null)
            {
                return null;
            }

            if (parentItemContainer.playerOwner != null)
            {
                return parentItemContainer.playerOwner;
            }

            return ResolvePlayerFromContainerParentChain(parentItemContainer, remainingDepth - 1);
        }

        /// <summary>
        /// Returns true when the container belongs to the player's inventory tree.
        /// This intentionally walks upward through parent references instead of scanning every active player.
        /// </summary>
        private bool IsPlayerInventoryContainer(BasePlayer player, ItemContainer container, Item item = null)
        {
            if (player == null || player.inventory == null || container == null)
            {
                return false;
            }

            if (IsDirectPlayerInventoryContainer(player, container))
            {
                return true;
            }

            if (IsSamePlayer(player, container.playerOwner))
            {
                return true;
            }

            BasePlayer resolvedPlayer = ResolvePlayerFromContainer(container, item);

            if (!IsSamePlayer(player, resolvedPlayer))
            {
                return false;
            }

            return HasPlayerInventoryRootInParentChain(player, container, MaxContainerParentDepth);
        }

        private bool IsDirectPlayerInventoryContainer(BasePlayer player, ItemContainer container)
        {
            if (player == null || player.inventory == null || container == null)
            {
                return false;
            }

            return container == player.inventory.containerMain ||
                   container == player.inventory.containerBelt ||
                   container == player.inventory.containerWear;
        }

        /// <summary>
        /// Verifies that a nested container eventually points back to the player's main, belt or wear container.
        /// This prevents unrelated containers from being treated as inventory just because another plugin exposes an owner.
        /// </summary>
        private bool HasPlayerInventoryRootInParentChain(BasePlayer player, ItemContainer container, int remainingDepth)
        {
            if (player == null || player.inventory == null || container == null || remainingDepth <= 0)
            {
                return false;
            }

            if (IsDirectPlayerInventoryContainer(player, container))
            {
                return true;
            }

            Item parentItem = container.parent;

            if (parentItem == null)
            {
                return false;
            }

            ItemContainer parentContainer = parentItem.parent;

            if (parentContainer == null)
            {
                return false;
            }

            return HasPlayerInventoryRootInParentChain(player, parentContainer, remainingDepth - 1);
        }

        private bool IsSamePlayer(BasePlayer firstPlayer, BasePlayer secondPlayer)
        {
            if (firstPlayer == null || secondPlayer == null)
            {
                return false;
            }

            return firstPlayer.userID == secondPlayer.userID;
        }

        #endregion

        #region Inventory State Tracking

        private void SeedKnownItemsForActivePlayers()
        {
            foreach (BasePlayer player in BasePlayer.activePlayerList)
            {
                SeedKnownItemsForPlayer(player);
            }
        }

        private void SeedKnownItemsForPlayer(BasePlayer player)
        {
            if (player == null || player.inventory == null)
            {
                return;
            }

            HashSet<ItemContainer> visitedContainers = new HashSet<ItemContainer>();

            SeedKnownItemsFromContainer(player, player.inventory.containerMain, visitedContainers);
            SeedKnownItemsFromContainer(player, player.inventory.containerBelt, visitedContainers);
            SeedKnownItemsFromContainer(player, player.inventory.containerWear, visitedContainers);
        }

        /// <summary>
        /// Seeds known item UIDs from the player's inventory tree.
        /// This includes nested item containers such as backpacks.
        /// </summary>
        private void SeedKnownItemsFromContainer(BasePlayer player, ItemContainer container, HashSet<ItemContainer> visitedContainers)
        {
            if (player == null || container == null || container.itemList == null)
            {
                return;
            }

            if (visitedContainers == null)
            {
                visitedContainers = new HashSet<ItemContainer>();
            }

            if (visitedContainers.Contains(container))
            {
                return;
            }

            visitedContainers.Add(container);

            foreach (Item item in container.itemList)
            {
                if (item == null)
                {
                    continue;
                }

                RememberKnownPlayerInventoryItem(player.userID, GetItemUid(item));

                if (item.contents != null)
                {
                    SeedKnownItemsFromContainer(player, item.contents, visitedContainers);
                }
            }
        }

        private string GetItemUid(Item item)
        {
            if (item == null)
            {
                return string.Empty;
            }

            return item.uid.ToString();
        }

        private bool IsKnownPlayerInventoryItem(ulong playerId, string itemUid)
        {
            if (string.IsNullOrWhiteSpace(itemUid))
            {
                return false;
            }

            HashSet<string> knownItems;

            if (!_knownPlayerInventoryItems.TryGetValue(playerId, out knownItems))
            {
                return false;
            }

            return knownItems.Contains(itemUid);
        }

        private void RememberKnownPlayerInventoryItem(ulong playerId, string itemUid)
        {
            if (string.IsNullOrWhiteSpace(itemUid))
            {
                return;
            }

            HashSet<string> knownItems;

            if (!_knownPlayerInventoryItems.TryGetValue(playerId, out knownItems))
            {
                knownItems = new HashSet<string>();
                _knownPlayerInventoryItems[playerId] = knownItems;
            }

            knownItems.Add(itemUid);
        }

        private void RemoveKnownPlayerInventoryItem(ulong playerId, string itemUid)
        {
            if (string.IsNullOrWhiteSpace(itemUid))
            {
                return;
            }

            HashSet<string> knownItems;

            if (!_knownPlayerInventoryItems.TryGetValue(playerId, out knownItems))
            {
                return;
            }

            knownItems.Remove(itemUid);

            if (knownItems.Count == 0)
            {
                _knownPlayerInventoryItems.Remove(playerId);
            }
        }

        private void MarkPendingInventoryRemoval(ulong playerId, string itemUid)
        {
            if (string.IsNullOrWhiteSpace(itemUid))
            {
                return;
            }

            HashSet<string> pendingItems;

            if (!_pendingInventoryRemovals.TryGetValue(playerId, out pendingItems))
            {
                pendingItems = new HashSet<string>();
                _pendingInventoryRemovals[playerId] = pendingItems;
            }

            pendingItems.Add(itemUid);
        }

        private void ClearPendingInventoryRemoval(ulong playerId, string itemUid)
        {
            if (string.IsNullOrWhiteSpace(itemUid))
            {
                return;
            }

            HashSet<string> pendingItems;

            if (!_pendingInventoryRemovals.TryGetValue(playerId, out pendingItems))
            {
                return;
            }

            pendingItems.Remove(itemUid);

            if (pendingItems.Count == 0)
            {
                _pendingInventoryRemovals.Remove(playerId);
            }
        }

        private bool IsPendingInventoryRemoval(ulong playerId, string itemUid)
        {
            if (string.IsNullOrWhiteSpace(itemUid))
            {
                return false;
            }

            HashSet<string> pendingItems;

            if (!_pendingInventoryRemovals.TryGetValue(playerId, out pendingItems))
            {
                return false;
            }

            return pendingItems.Contains(itemUid);
        }

        private void FinalizePendingInventoryRemoval(ulong playerId, string itemUid)
        {
            if (!IsPendingInventoryRemoval(playerId, itemUid))
            {
                return;
            }

            ClearPendingInventoryRemoval(playerId, itemUid);
            RemoveKnownPlayerInventoryItem(playerId, itemUid);
        }

        #endregion

        #region Research Detection

        private bool IsUnknownResearchableItem(BasePlayer player, ItemDefinition itemDefinition)
        {
            if (player == null || itemDefinition == null)
            {
                return false;
            }

            if (IsIgnoredBaseItem(itemDefinition))
            {
                DebugLog($"Ignoring base item: {itemDefinition.shortname}");
                return false;
            }

            if (player.blueprints == null)
            {
                return false;
            }

            if (itemDefinition.Blueprint == null)
            {
                return false;
            }

            if (!itemDefinition.Blueprint.isResearchable)
            {
                return false;
            }

            if (itemDefinition.Blueprint.defaultBlueprint)
            {
                return false;
            }

            return !player.blueprints.IsUnlocked(itemDefinition);
        }

        private bool IsIgnoredBaseItem(ItemDefinition itemDefinition)
        {
            if (itemDefinition == null)
            {
                return true;
            }

            if (_config.IgnoreScrap && itemDefinition.shortname.Equals("scrap", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (_config.IgnoreComponents)
            {
                string categoryName = itemDefinition.category.ToString();

                if (categoryName.Equals("Component", StringComparison.OrdinalIgnoreCase) ||
                    categoryName.Equals("Components", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        #endregion

        #region Notification Logic

        private bool IsOnCooldown(ulong userId, string itemShortName)
        {
            float now = Time.realtimeSinceStartup;

            Dictionary<string, float> playerCooldowns;

            if (!_lastNotifications.TryGetValue(userId, out playerCooldowns))
            {
                playerCooldowns = new Dictionary<string, float>();
                _lastNotifications[userId] = playerCooldowns;
            }

            float lastNotification;

            if (playerCooldowns.TryGetValue(itemShortName, out lastNotification))
            {
                if (now - lastNotification < _config.NotificationCooldownSeconds)
                {
                    return true;
                }
            }

            playerCooldowns[itemShortName] = now;
            return false;
        }

        private void NotifyUnknownItem(BasePlayer player, ItemDefinition itemDefinition)
        {
            string itemName = GetItemDisplayName(itemDefinition);

            if (_config.EnableChatMessage && IsPlayerChatEnabled(player))
            {
                SendChatMessage(player, string.Format(_config.UnknownItemMessage, itemName));
            }

            if (_config.EnableSound && !IsPlayerSoundOff(player))
            {
                PlaySound(player);
            }

            DebugLog($"Unknown researchable item for {player.displayName}: {itemDefinition.shortname}");
        }

        private bool HasAnyNotificationChannelEnabled(BasePlayer player)
        {
            bool chatEnabled = _config.EnableChatMessage && IsPlayerChatEnabled(player);
            bool soundEnabled = _config.EnableSound && !IsPlayerSoundOff(player);

            return chatEnabled || soundEnabled;
        }

        private string GetItemDisplayName(ItemDefinition itemDefinition)
        {
            if (itemDefinition == null)
            {
                return "Unknown Item";
            }

            if (itemDefinition.displayName != null && !string.IsNullOrEmpty(itemDefinition.displayName.english))
            {
                return itemDefinition.displayName.english;
            }

            return itemDefinition.shortname;
        }

        #endregion

        #region Player Preferences

        private bool HasAccess(BasePlayer player)
        {
            if (!_config.RequirePermission)
            {
                return true;
            }

            return permission.UserHasPermission(player.UserIDString, PermissionUse);
        }

        private bool IsPlayerLootGoblinEnabled(BasePlayer player)
        {
            bool enabled;

            if (_storedData.PlayerEnabledChoices.TryGetValue(player.UserIDString, out enabled))
            {
                return enabled;
            }

            return _config.EnableLootGoblinByDefault;
        }

        private void SetPlayerEnabledChoice(BasePlayer player, bool enabled)
        {
            _storedData.PlayerEnabledChoices[player.UserIDString] = enabled;
            SaveData();
        }

        private bool IsPlayerChatEnabled(BasePlayer player)
        {
            bool enabled;

            if (_storedData.PlayerChatChoices.TryGetValue(player.UserIDString, out enabled))
            {
                return enabled;
            }

            return _config.EnableChatByDefault;
        }

        private void SetPlayerChatChoice(BasePlayer player, bool enabled)
        {
            _storedData.PlayerChatChoices[player.UserIDString] = enabled;
            SaveData();
        }

        private int GetPlayerSoundChoice(BasePlayer player)
        {
            int selectedOption;

            if (_storedData.PlayerSoundChoices.TryGetValue(player.UserIDString, out selectedOption))
            {
                if (selectedOption == 0 || IsValidSoundOption(selectedOption))
                {
                    return selectedOption;
                }
            }

            return _config.DefaultSoundOption;
        }

        private void SetPlayerSoundChoice(BasePlayer player, int selectedOption)
        {
            _storedData.PlayerSoundChoices[player.UserIDString] = selectedOption;
            SaveData();
        }

        private bool IsPlayerSoundOff(BasePlayer player)
        {
            return GetPlayerSoundChoice(player) == 0;
        }

        #endregion

        #region Chat Output

        private void SendHelp(BasePlayer player)
        {
            SendChatMessage(player, "Available commands:");
            SendChatMessage(player, "/lg on - Enable LootGoblin notifications.");
            SendChatMessage(player, "/lg off - Disable LootGoblin notifications.");
            SendChatMessage(player, "/lg status - Show your current LootGoblin settings.");
            SendChatMessage(player, "/lgchat on - Enable chat notifications.");
            SendChatMessage(player, "/lgchat off - Disable chat notifications.");
            SendChatMessage(player, "/lgsound list - Show available sound options.");
            SendChatMessage(player, "/lgsound off - Disable sound notifications.");
            SendChatMessage(player, "/lgsound 1-10 - Select a sound notification.");
            SendChatMessage(player, "/lgsound test - Preview your current sound.");
        }

        private void SendStatus(BasePlayer player)
        {
            string enabledStatus = IsPlayerLootGoblinEnabled(player) ? "enabled" : "disabled";
            string chatStatus = IsPlayerChatEnabled(player) ? "enabled" : "disabled";
            string soundStatus = IsPlayerSoundOff(player)
                ? "disabled"
                : $"enabled ({GetSoundOption(GetPlayerSoundChoice(player)).Name})";

            SendChatMessage(player, $"LootGoblin: <color=#ffd479>{enabledStatus}</color>");
            SendChatMessage(player, $"Chat notifications: <color=#ffd479>{chatStatus}</color>");
            SendChatMessage(player, $"Sound notifications: <color=#ffd479>{soundStatus}</color>");
        }

        private void SendChatStatus(BasePlayer player)
        {
            string chatStatus = IsPlayerChatEnabled(player) ? "enabled" : "disabled";
            SendChatMessage(player, $"Chat notifications are currently <color=#ffd479>{chatStatus}</color>.");
        }

        private void SendChatMessage(BasePlayer player, string message)
        {
            if (player == null)
            {
                return;
            }

            player.ChatMessage($"{_config.ChatPrefix} {message}");
        }

        #endregion

        #region Sound Output

        private void SendSoundOptions(BasePlayer player)
        {
            int currentOption = GetPlayerSoundChoice(player);

            SendChatMessage(player, "Available sound options:");

            string offMarker = currentOption == 0 ? " <color=#8cc63f>(current)</color>" : string.Empty;
            SendChatMessage(player, $"off. <color=#ffd479>Off</color>{offMarker}");

            for (int i = 0; i < _config.SoundOptions.Count; i++)
            {
                int optionNumber = i + 1;
                SoundOption soundOption = _config.SoundOptions[i];
                string currentMarker = optionNumber == currentOption ? " <color=#8cc63f>(current)</color>" : string.Empty;

                SendChatMessage(player, $"{optionNumber}. <color=#ffd479>{soundOption.Name}</color>{currentMarker}");
            }

            SendChatMessage(player, $"Use /lgsound 1-{_config.SoundOptions.Count} to select a sound, /lgsound off to disable sound, or /lgsound test to preview your current sound.");
        }

        private SoundOption GetSoundOption(int optionNumber)
        {
            return _config.SoundOptions[optionNumber - 1];
        }

        private string GetPlayerSoundEffect(BasePlayer player)
        {
            int selectedOption = GetPlayerSoundChoice(player);

            if (selectedOption == 0)
            {
                return null;
            }

            SoundOption soundOption = GetSoundOption(selectedOption);

            return soundOption.Effect;
        }

        private bool IsValidSoundOption(int optionNumber)
        {
            return _config != null &&
                   _config.SoundOptions != null &&
                   optionNumber >= 1 &&
                   optionNumber <= _config.SoundOptions.Count;
        }

        private void PlaySound(BasePlayer player)
        {
            string effectPath = GetPlayerSoundEffect(player);

            if (string.IsNullOrWhiteSpace(effectPath))
            {
                return;
            }

            PlaySound(player, effectPath);
        }

        private void PlaySound(BasePlayer player, string effectPath)
        {
            if (player == null)
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(effectPath))
            {
                return;
            }

            Effect.server.Run(effectPath, player.transform.position);
        }

        #endregion

        #region Debug

        private void DebugLog(string message)
        {
            if (!_config.Debug)
            {
                return;
            }

            Puts($"[Debug] {message}");
        }

        private void DebugItemContainerContext(string hookName, ItemContainer container, Item item, BasePlayer resolvedPlayer)
        {
            if (!_config.Debug)
            {
                return;
            }

            Puts("========== LootGoblin Item Context Debug ==========");
            Puts($"Hook: {hookName}");
            Puts($"Resolved player: {FormatPlayer(resolvedPlayer)}");

            if (container == null)
            {
                Puts("Container: null");
            }
            else
            {
                Puts($"Container UID: {container.uid}");
                Puts($"Container capacity: {container.capacity}");
                Puts($"Container playerOwner: {FormatPlayer(container.playerOwner)}");
                Puts($"Container entityOwner: {container.entityOwner}");
                Puts($"Container item count: {(container.itemList == null ? -1 : container.itemList.Count)}");

                DebugContainerParentChain(container);
            }

            if (item == null)
            {
                Puts("Item: null");
                Puts("===================================================");
                return;
            }

            Puts($"Item UID: {item.uid}");
            Puts($"Item shortname: {item.info?.shortname}");
            Puts($"Item display name: {GetItemDisplayName(item.info)}");
            Puts($"Item amount: {item.amount}");
            Puts($"Item.GetOwnerPlayer(): {FormatPlayer(item.GetOwnerPlayer())}");

            if (item.parent == null)
            {
                Puts("Item parent: null");
            }
            else
            {
                Puts($"Item parent UID: {item.parent.uid}");
                Puts($"Item parent capacity: {item.parent.capacity}");
                Puts($"Item parent playerOwner: {FormatPlayer(item.parent.playerOwner)}");
                Puts($"Item parent entityOwner: {item.parent.entityOwner}");
                Puts($"Item parent equals hook container: {ReferenceEquals(item.parent, container)}");
            }

            if (item.contents == null)
            {
                Puts("Item contents: null");
            }
            else
            {
                Puts($"Item contents UID: {item.contents.uid}");
                Puts($"Item contents capacity: {item.contents.capacity}");
                Puts($"Item contents playerOwner: {FormatPlayer(item.contents.playerOwner)}");
                Puts($"Item contents entityOwner: {item.contents.entityOwner}");
                Puts($"Item contents item count: {(item.contents.itemList == null ? -1 : item.contents.itemList.Count)}");
            }

            Puts("===================================================");
        }

        private void DebugContainerParentChain(ItemContainer container)
        {
            if (container == null)
            {
                return;
            }

            Item parentItem = container.parent;

            if (parentItem == null)
            {
                Puts("Container parent item: null");
                return;
            }

            Puts($"Container parent item: {parentItem.info?.shortname}");
            Puts($"Container parent item UID: {parentItem.uid}");
            Puts($"Container parent item display name: {GetItemDisplayName(parentItem.info)}");
            Puts($"Container parent item owner player: {FormatPlayer(parentItem.GetOwnerPlayer())}");

            ItemContainer parentItemContainer = parentItem.parent;

            if (parentItemContainer == null)
            {
                Puts("Parent item parent container: null");
                return;
            }

            Puts($"Parent item parent container UID: {parentItemContainer.uid}");
            Puts($"Parent item parent container capacity: {parentItemContainer.capacity}");
            Puts($"Parent item parent container playerOwner: {FormatPlayer(parentItemContainer.playerOwner)}");
            Puts($"Parent item parent container entityOwner: {parentItemContainer.entityOwner}");
        }

        private string FormatPlayer(BasePlayer player)
        {
            if (player == null)
            {
                return "null";
            }

            return $"{player.displayName} ({player.UserIDString})";
        }

        #endregion
    }
}