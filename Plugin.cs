using Dalamud.Game.Command;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Dalamud.Game;
using System.IO;
using FCCH.Common;
using FCCH.Diagnostics;
using FCCH.IPC;
using FCCH.Localization;
using FCCH.Managers;
using FCCH.UI;
using FCCH.GameData;
using FCCH.Managers.Gil;
using FCCH.Managers.Organizer;

namespace FCCH
{
    public sealed class Plugin : IDalamudPlugin
    {
        [PluginService] public static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
        [PluginService] public static ICommandManager CommandManager { get; private set; } = null!;
        [PluginService] public static IClientState ClientState { get; private set; } = null!;
        [PluginService] public static IFramework Framework { get; private set; } = null!;
        [PluginService] public static IGameGui GameGui { get; private set; } = null!;
        [PluginService] public static IGameInteropProvider GameInteropProvider { get; private set; } = null!;
        [PluginService] public static IDataManager Data { get; private set; } = null!;
        [PluginService] public static IObjectTable ObjectTable { get; private set; } = null!;
        [PluginService] public static IPluginLog PluginLog { get; private set; } = null!;
        [PluginService] public static IChatGui Chat { get; private set; } = null!;
        [PluginService] public static ISigScanner SigScanner { get; private set; } = null!;
        [PluginService] public static IAddonLifecycle AddonLifecycle { get; private set; } = null!;
        [PluginService] public static IContextMenu ContextMenu { get; private set; } = null!;
        [PluginService] public static IKeyState KeyState { get; private set; } = null!;
        [PluginService] public static ITextureProvider TextureProvider { get; private set; } = null!;
        [PluginService] public static IGamepadState GamepadState { get; private set; } = null!;

        private ChestHelper ChestHelper { get; init; }
        private OverlayManager OverlayManager { get; init; }
        private SearchBarManager SearchBarManager { get; init; }
        private SettingsWindow SettingsWindow { get; init; }
        private InfoWindow InfoWindow { get; init; }
        private WorkshopCache WorkshopCache { get; init; }
        private Dalamud.Interface.Windowing.WindowSystem WindowSystem { get; init; }
        private OpLockManager OpLockManager { get; init; }
        private GilManager GilManager { get; init; }
        private OrgService OrgService { get; init; }
        private ContextMenuManager ItemContextMenu { get; init; }
        private WorkshoppaIPC WorkshoppaIPC { get; init; }
        private IPCProvider IPC { get; init; }

        public static Configuration Configuration { get; private set; } = null!;
        private readonly CommandInfo _command;
        private int _commandHelpVersion;

        public Plugin()
        {
            var savedConfig = PluginInterface.GetPluginConfig() as Configuration;
            Configuration = savedConfig ?? new Configuration();
            Configuration.Initialize(PluginInterface);
            if (Configuration.Migrate()) Configuration.Save();
            Log.Init(
                "FCCH",
                PluginLog,
                () => Configuration.LogToFile,
                () => Configuration.LogFilePath,
                Path.Combine(PluginInterface.ConfigDirectory.FullName, "FCCH.log"));
            Loc.Apply();
            PluginInterface.LanguageChanged += OnLanguageChanged;
            FCCH.Common.Chat.Init("FCCH", Chat, () => Configuration.QuietMode);
            if (Configuration.GilMode == GilDepositMode.Disabled)
            {
                Configuration.GilMode = GilDepositMode.Percentage;
                Configuration.Save();
            }
            var ineligible = ItemListEligibility.RemoveIneligible(Configuration);
            if (ineligible.Count > 0)
            {
                Configuration.Save();
                Log.Info($"Removed {ineligible.Count} entries that cannot be stored in an FC chest: {string.Join(", ", ineligible)}");
            }

            WorkshopCache = new WorkshopCache(Data, PluginLog);
            ChestHelper = new ChestHelper(Configuration);
            WorkshoppaIPC = new WorkshoppaIPC(PluginInterface);

            OpLockManager = new OpLockManager();
            GilManager = new GilManager(Configuration, ChestHelper.ChestManager, ChestHelper.MoveManager);
            ChestHelper.Gil = GilManager;
            IPC = new IPCProvider(PluginInterface, ChestHelper, GilManager);
            
            WindowSystem = new Dalamud.Interface.Windowing.WindowSystem("FCCH");

            OrgService = new OrgService(ChestHelper.ChestManager, ChestHelper.MoveManager, Configuration,
                tabs => ChestHelper.RefreshTabs(tabs),
                tab => ChestHelper.SwitchToTab(tab));
            ChestHelper.ExternalOperationActive = () => OrgService.JobStatus == OrgJobStatus.Running;
            ChestHelper.CompanyChestClosedDuringOperation += OnCompanyChestClosedDuringOperation;
            ItemContextMenu = new ContextMenuManager(ContextMenu, Configuration, ChestHelper, KeyState);
            
            OverlayManager = new OverlayManager(ChestHelper, GameGui, Configuration, WindowSystem, OrgService);
            SearchBarManager = new SearchBarManager(ChestHelper, GameGui, KeyState, Configuration, WindowSystem);

            InfoWindow = new InfoWindow();
            SettingsWindow = new SettingsWindow(ChestHelper, WorkshopCache, GameGui, Configuration, OrgService, WorkshoppaIPC, InfoWindow);

            WindowSystem.AddWindow(InfoWindow);
            WindowSystem.AddWindow(SettingsWindow);
            
            _command = new CommandInfo(OnCommand) { HelpMessage = Loc.GameText(nameof(Strings.Command_Help)) };
            _commandHelpVersion = Loc.Version;
            CommandManager.AddHandler("/fcch", _command);

            PluginInterface.UiBuilder.Draw += DrawUI;
            PluginInterface.UiBuilder.OpenConfigUi += DrawConfig;
            PluginInterface.UiBuilder.OpenMainUi += DrawMain;
            
            Framework.Update += OnUpdate;

            ShowChangelogIfRevisionUnseen();
        }

        private void ShowChangelogIfRevisionUnseen()
        {
            if (Common.Changelog.Revision <= Configuration.LastSeenWhatsNewRevision) return;

            Configuration.LastSeenWhatsNewRevision = Common.Changelog.Revision;
            Configuration.Save();
            InfoWindow.OpenTo(InfoTab.Changelog);
        }

        private bool _wasSettingsOpen = false;
        private bool _wasChestOpen = false;

        private void OnCompanyChestClosedDuringOperation()
        {
            OrgService.AbortForClosedChest();
            GilManager.CancelPendingTransaction();
        }

        private unsafe void OnUpdate(IFramework framework)
        {
            Log.Tick();
            if (_commandHelpVersion != Loc.Version)
            {
                _command.HelpMessage = Loc.GameText(nameof(Strings.Command_Help));
                _commandHelpVersion = Loc.Version;
            }
            OrgService.UpdateSortWatch();
            OrgService.UpdateMergeWatch();
            OverlayManager.Update();
            SearchBarManager.Update();

            if (_wasSettingsOpen && !SettingsWindow.IsOpen)
            {
                ChestHelper.IsSettingsVisible = false;
            }
            
            if (ChestHelper.IsSettingsVisible && !SettingsWindow.IsOpen)
            {
                SettingsWindow.IsOpen = true;
            }

            _wasSettingsOpen = SettingsWindow.IsOpen;

            var addon = Common.ChestAddon.GetOpen();
            bool isChestOpen = addon != null;

            if (_wasChestOpen && !isChestOpen)
            {
                ChestHelper.IsSettingsVisible = false;
                SettingsWindow.IsOpen = false;
            }
            _wasChestOpen = isChestOpen;
        }

        private void OnCommand(string command, string args)
        {
            ChestHelper.DebugLog($"[Cmd] User executed command: {command} {args}");
            var parts = args.Split(' ', System.StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0)
            {
                ChestHelper.IsSettingsVisible = !ChestHelper.IsSettingsVisible;
                return;
            }

            string subCommand = parts[0].ToLower();
            switch (subCommand)
            {
                case "da":
                    ChestHelper.ProcessCommand(() => ChestHelper.DepositAll());
                    break;
                case "da1": case "da2": case "da3": case "da4": case "da5":
                {
                    int tab = int.Parse(subCommand.Substring(2));
                    ChestHelper.ProcessCommand(() => ChestHelper.DepositToTab(tab));
                    break;
                }
                case "wa1": case "wa2": case "wa3": case "wa4": case "wa5":
                {
                    int tab = int.Parse(subCommand.Substring(2));
                    ChestHelper.ProcessCommand(() => ChestHelper.WithdrawFromTab(tab));
                    break;
                }
                case "dd":
                    ChestHelper.ProcessCommand(() => ChestHelper.DepositDuplicates());
                    break;
                case "ds":
                    ChestHelper.ProcessCommand(() => ChestHelper.DepositCustomItems());
                    break;
                case "wa":
                    ChestHelper.ProcessCommand(() => ChestHelper.WithdrawAll());
                    break;
                case "ws":
                    ChestHelper.ProcessCommand(() => ChestHelper.WithdrawCustomItems());
                    break;
                case "dc":
                    ChestHelper.ProcessCommand(() => ChestHelper.CrystalMgr.Deposit(true));
                    break;
                case "wc":
                    ChestHelper.ProcessCommand(() => ChestHelper.CrystalMgr.Withdraw(true));
                    break;
                case "wp":
                    ChestHelper.ProcessCommand(() => ChestHelper.WithdrawWorkshopItems());
                    break;
                case "help":
                    FCCH.Common.Chat.Reply(Loc.GameText(nameof(Strings.Command_Help)));
                    break;

#if DEBUG
                case "info":
                    ChestHelper.ProcessCommand(() =>
                    {
                        var rank = ChestHelper.GetFCRank();
                        var tabs = ChestHelper.GetAvailableTabs();
                        
                        var tabString = string.Join(", ", System.Linq.Enumerable.Select(tabs, 
                            t => t.ToString().Replace("FreeCompanyPage", "")));
                        FCCH.Common.Chat.Reply($"FC Rank: {rank}. Available Tabs: {tabString}");

                        var sb = new System.Text.StringBuilder();
                        sb.Append($"Permissions: ");
                        
                        foreach (var tab in tabs)
                        {
                            var access = ChestHelper.GetChestAccess(tab);
                            string tabName = tab.ToString().Replace("FreeCompanyPage", "");
                            sb.Append($"{tabName}: {ChestManager.NameAccess(access)} | ");
                        }
                        
                        if (sb.Length > 3) sb.Length -= 3;
                        
                        FCCH.Common.Chat.Reply(sb.ToString());
                        FCCH.Common.Chat.Reply($"Gil: {GilManager.GetPermissionString()}");
                    });
                    break;
#endif
                case "gd":
                    ChestHelper.RunGilCommand(() => GilManager.HandleDepositCommand(parts.Length > 1 ? parts[1] : ""));
                    break;
                case "gw":
                    ChestHelper.RunGilCommand(() => GilManager.HandleWithdrawCommand(parts.Length > 1 ? parts[1] : ""));
                    break;
#if DEBUG
                case "simchat":
                    Managers.ChatSim.Run(ChestHelper.MoveManager);
                    break;
                case "dropnext":
                {
                    var drops = parts.Length > 1 && int.TryParse(parts[1], out var n) && n >= 1 ? n : 1;
                    ChestHelper.MoveManager.DropNextSends = drops;
                    FCCH.Common.Chat.Reply(drops == 1 ? "Dropping the next chest move." : $"Dropping the next {drops} chest moves.");
                    break;
                }
                case "gildebug":
                    GilManager.EnableDebugMode();
                    break;
                case "fcperms":
                    ChestHelper.ProcessCommand(() =>
                    {
                        byte? overrideRank = null;
                        if (parts.Length > 1 && byte.TryParse(parts[1], out var r)) overrideRank = r;
                        ChestHelper.DumpRawPermissions(overrideRank);
                        FCCH.Common.Chat.Reply("FC permission dump written to log (/xllog).");
                    });
                    break;
                case "accessprobe":
                case "aprobe":
                    FCCH.Common.Chat.Reply(ChestHelper.DumpAccessProbe());
                    break;
                case "debug":
                    Common.PerfCounter.Enabled = !Common.PerfCounter.Enabled;
                    FCCH.Common.Chat.Reply($"Perf counters: {(Common.PerfCounter.Enabled ? "ON" : "OFF")}");
                    break;
                case "glossary":
                    FCCH.Common.Chat.Reply(Glossary.Write());
                    break;
                case "whatsnew":
                    InfoWindow.OpenTo(InfoTab.Changelog);
                    break;
#endif
                default:
                    FCCH.Common.Chat.Reply(Loc.GameFormat(nameof(Strings.Command_Unknown), subCommand));
                    break;
            }
        }

        private void DrawUI()
        {
            WindowSystem.Draw();
        }

        private void DrawConfig()
        {
            ChestHelper.IsSettingsVisible = true;
        }

        private void DrawMain()
        {
            ChestHelper.IsSettingsVisible = true;
        }

        private static void OnLanguageChanged(string langCode) => Loc.Apply();

        public void Dispose()
        {
            PluginInterface.LanguageChanged -= OnLanguageChanged;
            CommandManager.RemoveHandler("/fcch");
            PluginInterface.UiBuilder.Draw -= DrawUI;
            PluginInterface.UiBuilder.OpenConfigUi -= DrawConfig;
            PluginInterface.UiBuilder.OpenMainUi -= DrawMain;
            Framework.Update -= OnUpdate;

            try { ChestHelper?.Stop(); } catch (System.Exception e) { try { PluginLog.Error(e, "[FCCH] ChestHelper.Stop during dispose threw."); } catch { } }

            if (ChestHelper != null)
                ChestHelper.CompanyChestClosedDuringOperation -= OnCompanyChestClosedDuringOperation;

            OpLockManager?.Dispose();
            IPC?.Dispose();

            ItemContextMenu?.Dispose();
            OverlayManager?.Dispose();
            SearchBarManager?.Dispose();
            SettingsWindow?.Dispose();
            OrgService?.Dispose();
            GilManager?.Dispose();
            ChestHelper?.Dispose();

            WindowSystem?.RemoveAllWindows();
            Log.Shutdown();
        }
    }
}
