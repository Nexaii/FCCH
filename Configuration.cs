using Dalamud.Configuration;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Plugin;
using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace FCCH
{
    [Serializable]
    public class Configuration : IPluginConfiguration
    {
        public const int CurrentVersion = 2;

        public int Version { get; set; } = 0;

        public class IgnoredItem
        {
            public uint ItemId { get; set; }
            public string Name { get; set; } = "";
            public bool IgnoreEntrust { get; set; }
            public bool IgnoreWithdraw { get; set; }

            public IgnoredItem Clone()
            {
                return new IgnoredItem
                {
                    ItemId = ItemId,
                    Name = Name,
                    IgnoreEntrust = IgnoreEntrust,
                    IgnoreWithdraw = IgnoreWithdraw
                };
            }
        }

        public List<IgnoredItem> IgnoreList { get; set; } = new();
        public bool LeaveOneItemPerStack { get; set; } = true;
        public bool DisableAskDepositAll { get; set; } = false;
        public bool DisableAskWithdrawAll { get; set; } = false;
        
        public List<WithdrawItem> WithdrawItems { get; set; } = new();
        public List<Models.ShoppingItem> ShoppingItems { get; set; } = new();
        
        public Dictionary<string, List<IgnoredItem>> IgnorePresets { get; set; } = new();
        public Dictionary<string, List<WithdrawItem>> SinglePresets { get; set; } = new();
        public Dictionary<string, List<PresetShoppingItem>> WorkshopPresets { get; set; } = new();
        
        public Dictionary<string, PresetData> WithdrawPresets { get; set; } = new();

        public int LastSeenWhatsNewRevision { get; set; } = 0;

        public bool QuietMode { get; set; } = false;
        public string Language { get; set; } = "";
        public bool CompactItemNames { get; set; } = true;
        public bool EnableItemContextMenuEntries { get; set; } = false;
        public bool FastMoveEnabled { get; set; } = false;
        public VirtualKey FastMoveModifier { get; set; } = VirtualKey.CONTROL;
        public bool SearchBarEnabled { get; set; } = true;
        public bool SearchBarControllerFocus { get; set; } = false;
        public bool ListsOnRightSide { get; set; } = false;
        public bool IsWindowLocked { get; set; } = true;
        public float SettingsPosX { get; set; } = -1f;
        public float SettingsPosY { get; set; } = -1f;

        public bool ToolbarLocked { get; set; } = true;
        public float ToolbarPosX { get; set; } = -1f;
        public float ToolbarPosY { get; set; } = -1f;
        public bool ToolbarSnapToGrid { get; set; } = false;
        [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
        public List<ToolbarButtonConfig> ToolbarButtons { get; set; } = CreateDefaultToolbarButtons();

        public bool LogToFile { get; set; } = false;
        public string LogFilePath { get; set; } = "";

        public bool LowerQualityOnDeposit { get; set; } = false;
        public bool PlayCompletionSound { get; set; } = false;
        public string CustomSoundPath { get; set; } = "";

        public int MoveDelayInMs { get; set; } = 700;
        public int IndexingDelayInMs { get; set; } = 100;
        public int WithdrawDelayInMs { get; set; } = 700;
        public double IndexingTimeoutSeconds { get; set; } = 3.0;

        public GilDepositMode GilMode { get; set; } = GilDepositMode.Disabled;
        public int GilPercentage { get; set; } = 100;
        public uint GilFixedAmount { get; set; } = 0;
        public uint GilAlwaysKeep { get; set; } = 0;
        public uint GilMinimumDeposit { get; set; } = 0;
        public bool GilDepositOnChestOpen { get; set; } = false;

        public bool ManualDepositEnabled { get; set; } = false;
        public bool ManualDepositSkipConfirm { get; set; } = false;
        public GilDepositMode ManualDepositMode { get; set; } = GilDepositMode.Custom;
        public int ManualDepositPercentage { get; set; } = 25;
        public uint ManualDepositFixedAmount { get; set; } = 0;
        public int ManualDepositLastPercent { get; set; } = 0;
        public string ManualDepositLastInput { get; set; } = "";

        public CrystalConfig CrystalConfig { get; set; } = new();


        [NonSerialized]
        private IDalamudPluginInterface? PluginInterface;

        public void Initialize(IDalamudPluginInterface pluginInterface)
        {
            this.PluginInterface = pluginInterface;
        }

        public bool Migrate()
        {
            if (Version >= CurrentVersion) return false;
            Version = CurrentVersion;
            LastSeenWhatsNewRevision = Common.Changelog.Revision;
            return true;
        }

        public void Save()
        {
            this.PluginInterface!.SavePluginConfig(this);
        }

        private static readonly ToolbarButtonId[] DefaultToolbarOrder =
        [
            ToolbarButtonId.Settings, ToolbarButtonId.Deposit, ToolbarButtonId.DepositCustom,
            ToolbarButtonId.DepositDuplicates, ToolbarButtonId.Crystals, ToolbarButtonId.DepositGil,
            ToolbarButtonId.Withdraw, ToolbarButtonId.WithdrawCustom, ToolbarButtonId.WithdrawWorkshop,
            ToolbarButtonId.Sort,
        ];

        public bool EnsureToolbarButtons()
        {
            ToolbarButtons ??= new List<ToolbarButtonConfig>();
            if (ToolbarButtonsMatchDefaults()) return false;

            var normalized = new List<ToolbarButtonConfig>(DefaultToolbarOrder.Length);
            foreach (var button in ToolbarButtons)
            {
                if (Array.IndexOf(DefaultToolbarOrder, button.Id) < 0) continue;
                if (normalized.Exists(b => b.Id == button.Id)) continue;
                normalized.Add(button);
            }

            for (var i = 0; i < DefaultToolbarOrder.Length; i++)
            {
                var id = DefaultToolbarOrder[i];
                if (normalized.Exists(b => b.Id == id)) continue;
                var neighbor = i == 0 ? -1 : normalized.FindIndex(b => b.Id == DefaultToolbarOrder[i - 1]);
                var at = i == 0 ? 0 : neighbor < 0 ? normalized.Count : neighbor + 1;
                normalized.Insert(at, new ToolbarButtonConfig { Id = id, IsVisible = true });
            }

            ToolbarButtons = normalized;
            return true;
        }

        private bool ToolbarButtonsMatchDefaults()
        {
            if (ToolbarButtons.Count != DefaultToolbarOrder.Length) return false;
            foreach (var id in DefaultToolbarOrder)
            {
                var count = 0;
                foreach (var button in ToolbarButtons)
                {
                    if (button.Id == id) count++;
                }
                if (count != 1) return false;
            }
            return true;
        }

        public void ResetToolbarButtons()
        {
            ToolbarButtons = CreateDefaultToolbarButtons();
        }

        public static List<ToolbarButtonConfig> CreateDefaultToolbarButtons()
        {
            var buttons = new List<ToolbarButtonConfig>(DefaultToolbarOrder.Length);
            foreach (var id in DefaultToolbarOrder)
                buttons.Add(new ToolbarButtonConfig { Id = id, IsVisible = true });
            return buttons;
        }
    }

    public class ToolbarButtonConfig
    {
        public ToolbarButtonId Id { get; set; }
        public bool IsVisible { get; set; } = true;
    }

    public enum ToolbarButtonId
    {
        Settings = 0,
        Deposit = 1,
        DepositCustom = 2,
        DepositDuplicates = 3,
        Crystals = 4,
        Withdraw = 5,
        WithdrawCustom = 6,
        WithdrawWorkshop = 7,
        Sort = 8,
        DepositGil = 9
    }

    public class WithdrawItem
    {
        public uint ItemId { get; set; }
        public int Quantity { get; set; } = 1;
        public CustomItemMode Mode { get; set; } = CustomItemMode.Withdraw;
        public bool AlwaysMax { get; set; } = false;

        public bool CanDeposit => Mode == CustomItemMode.Deposit || Mode == CustomItemMode.Both;
        public bool CanWithdraw => Mode == CustomItemMode.Withdraw || Mode == CustomItemMode.Both;

        public void CycleMode()
        {
            Mode = NextMode(Mode);
        }

        public static CustomItemMode NextMode(CustomItemMode mode)
        {
            return mode switch
            {
                CustomItemMode.Withdraw => CustomItemMode.Deposit,
                CustomItemMode.Deposit => CustomItemMode.Both,
                _ => CustomItemMode.Withdraw
            };
        }

        public WithdrawItem Clone()
        {
            return new WithdrawItem
            {
                ItemId = ItemId,
                Quantity = Quantity,
                Mode = Mode,
                AlwaysMax = AlwaysMax
            };
        }
    }

    public enum CustomItemMode
    {
        Withdraw = 0,
        Deposit = 1,
        Both = 2
    }

    public class PresetData
    {
        public List<WithdrawItem> WithdrawItems { get; set; } = new();
        public List<PresetShoppingItem> ShoppingList { get; set; } = new();
    }

    public class PresetShoppingItem
    {
        public uint WorkshopItemId { get; set; }
        public int Quantity { get; set; }
    }

    public enum GilDepositMode
    {
        Disabled = 0,
        Percentage = 1,
        FixedAmount = 2,
        Custom = 3
    }

    public class CrystalConfig
    {
        public int GlobalKeepAmount { get; set; } = 0;
        public bool IncludeInDepositAll { get; set; } = true;
        public bool IncludeInWithdrawAll { get; set; } = false;
        public HashSet<uint> EnabledIds { get; set; } = new();
        public Dictionary<uint, int> CustomKeepAmounts { get; set; } = new();
    }
}
