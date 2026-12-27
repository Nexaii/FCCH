using System;
using System.Globalization;
using System.Text.RegularExpressions;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Component.GUI;
using FCCH.Common;
using FCCH.Diagnostics;
using FCCH.Localization;

namespace FCCH.Managers.Gil
{
    public unsafe class GilManager : IDisposable
    {
        private readonly Configuration _configuration;
        private readonly ChestManager _chestManager;
        private readonly GilExecutor _executor;

        private bool _debugMode;
        private PendingGilTransaction? _pendingTransaction;

        private delegate byte FireCallbackDelegate(AtkUnitBase* addon, int valueCount, AtkValue* values, byte updateState);
        private Hook<FireCallbackDelegate>? _fireCallbackHook;

        private const int PendingTransactionTimeoutMs = 5000;

        private static readonly Regex AmountPattern = new(@"^((?:\d{1,3}(?:,\d{3})+|\d+)(?:\.\d{1,2})?)([km%])?$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public GilManager(Configuration configuration, ChestManager chestManager, MoveManager moveManager)
        {
            _configuration = configuration;
            _chestManager = chestManager;
            _executor = new GilExecutor(configuration, chestManager, moveManager, SetPendingTransaction);

            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostSetup, Constants.InputNumericAddonName, OnInputNumericSetup);
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostSetup, "Bank", OnBankSetup);
        }

        private void SetPendingTransaction(PendingGilTransaction transaction)
        {
            _pendingTransaction = transaction;
        }

        private static string ResultText(PendingGilTransaction transaction)
        {
            var key = (transaction.IsDeposit, transaction.RequestedAmount > transaction.Amount) switch
            {
                (true, false) => nameof(Strings.Chat_GilDeposited),
                (true, true) => nameof(Strings.Chat_GilDepositedClamped),
                (false, false) => nameof(Strings.Chat_GilWithdrew),
                _ => nameof(Strings.Chat_GilWithdrewClamped),
            };
            return Loc.GameFormat(key, transaction.Amount, transaction.RequestedAmount);
        }

        private void OnInputNumericSetup(AddonEvent type, AddonArgs args)
        {
            var pending = _pendingTransaction;
            if (pending == null) return;

            var transaction = pending.Value;
            if (Environment.TickCount64 - transaction.TimestampMs > PendingTransactionTimeoutMs)
            {
                _pendingTransaction = null;
                return;
            }

            var addon = (AtkUnitBase*)(nint)args.Addon;
            if (addon == null) return;

            try
            {
                var values = stackalloc AtkValue[2];
                values[0] = new AtkValue() { Type = FFXIVClientStructs.FFXIV.Component.GUI.AtkValueType.Int, Int = (int)transaction.Amount };
                values[1] = new AtkValue() { Type = FFXIVClientStructs.FFXIV.Component.GUI.AtkValueType.Int, Int = 0 };

                addon->FireCallback(1, values);

                _pendingTransaction = null;
                Chat.Result(ResultText(transaction));
            }
            catch (Exception ex)
            {
                Log.Error(ex, "[GilManager] Failed to handle InputNumeric");
                _pendingTransaction = null;
            }
        }

        private void OnBankSetup(AddonEvent type, AddonArgs args)
        {
            var pending = _pendingTransaction;
            if (pending == null) return;

            var transaction = pending.Value;
            if (!transaction.IsDeposit) return;
            if (Environment.TickCount64 - transaction.TimestampMs > PendingTransactionTimeoutMs)
            {
                _pendingTransaction = null;
                return;
            }

            var addon = (AtkUnitBase*)(nint)args.Addon;
            if (addon == null) return;

            try
            {
                Callback.Fire(addon, true, 3, (uint)transaction.Amount);
                Callback.Fire(addon, true, 0);
                _pendingTransaction = null;
                Chat.Result(ResultText(transaction));
            }
            catch (Exception ex)
            {
                Log.Error(ex, "[GilManager] Failed to handle Bank deposit");
                _pendingTransaction = null;
            }
        }

        private bool TryResolveDebugHook()
        {
            if (_fireCallbackHook != null) return true;
            try
            {
                var ptr = Plugin.SigScanner.ScanText(Callback.Sig);
                _fireCallbackHook = Plugin.GameInteropProvider.HookFromAddress<FireCallbackDelegate>(ptr, FireCallbackDetour);
                Log.Info("[GilManager] Debug hook resolved for FireCallback");
                return true;
            }
            catch (Exception ex)
            {
                Log.Error(ex, "[GilManager] Failed to resolve debug hook");
                return false;
            }
        }

        private void EnableDebugHook()
        {
            if (!TryResolveDebugHook()) return;
            if (_fireCallbackHook == null || _fireCallbackHook.IsEnabled) return;
            try
            {
                _fireCallbackHook.Enable();
                Log.Info("[GilManager] Debug hook enabled");
            }
            catch (Exception ex)
            {
                Log.Error(ex, "[GilManager] Failed to enable debug hook");
            }
        }

        private void DisableDebugHook()
        {
            if (_fireCallbackHook == null || !_fireCallbackHook.IsEnabled) return;
            try
            {
                _fireCallbackHook.Disable();
                Log.Info("[GilManager] Debug hook disabled");
            }
            catch (Exception ex)
            {
                Log.Error(ex, "[GilManager] Failed to disable debug hook");
            }
        }

        private byte FireCallbackDetour(AtkUnitBase* addon, int valueCount, AtkValue* values, byte updateState)
        {
            try
            {
                var addonName = addon->NameString;
                if (_debugMode && (addonName == Constants.InputNumericAddonName || addonName == Constants.FreeCompanyChestAddonName || addonName == "Bank"))
                {
                    Log.Debug($"{addonName} callback intercepted", "Gil");
                    Log.Debug($"valueCount={valueCount} updateState={updateState}", "Gil");

                    for (int i = 0; i < valueCount && i < 10; i++)
                    {
                        var val = values[i];
                        string valStr = val.Type switch
                        {
                            FFXIVClientStructs.FFXIV.Component.GUI.AtkValueType.Int => $"Int={val.Int}",
                            FFXIVClientStructs.FFXIV.Component.GUI.AtkValueType.UInt => $"UInt={val.UInt}",
                            FFXIVClientStructs.FFXIV.Component.GUI.AtkValueType.Bool => $"Bool={val.Byte}",
                            FFXIVClientStructs.FFXIV.Component.GUI.AtkValueType.Float => $"Float={val.Float}",
                            _ => $"Type={val.Type}"
                        };
                        Log.Debug($"values[{i}]={valStr}", "Gil");
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex, "[GilManager] FireCallbackDetour threw.");
            }

            return _fireCallbackHook!.Original(addon, valueCount, values, updateState);
        }

        public void EnableDebugMode()
        {
            _debugMode = true;
            EnableDebugHook();
            Log.Info("Gil debug mode on", "Gil");
        }

        public void DisableDebugMode()
        {
            _debugMode = false;
            DisableDebugHook();
            Log.Info("Gil debug mode off", "Gil");
        }

        public string GetPermissionString() => GilValidator.GetPermissionString(_chestManager);

        public void AutoDeposit() => _executor.AutoDeposit();

        public bool HasPendingTransaction => _pendingTransaction != null;

        public void CancelPendingTransaction()
        {
            _pendingTransaction = null;
        }

        public bool TryCompleteWithdraw()
        {
            var pending = _pendingTransaction;
            if (pending == null || pending.Value.IsDeposit) return false;

            var transaction = pending.Value;
            _pendingTransaction = null;
            Chat.Result(ResultText(transaction));
            return true;
        }

        public void TickPendingTransaction()
        {
            var pending = _pendingTransaction;
            if (pending == null) return;
            if (Environment.TickCount64 - pending.Value.TimestampMs <= PendingTransactionTimeoutMs) return;

            _pendingTransaction = null;
            Chat.Warn(Loc.GameText(nameof(Strings.Chat_GilTimeout)));
        }

        public bool IsValidAmountSyntax(string args)
        {
            if (string.IsNullOrWhiteSpace(args)) return false;

            var input = args.Trim().ToLower();
            return input == "all" || AmountPattern.IsMatch(input);
        }

        public void HandleDepositCommand(string args)
        {
            if (string.IsNullOrWhiteSpace(args))
            {
                Chat.Error(Loc.GameText(nameof(Strings.Chat_GdUsage)));
                return;
            }

            uint playerGil = GilValidator.GetPlayerGil();
            uint fcGil = GilValidator.GetFCGilHeader();

            var access = _chestManager.GetChestAccess(FFXIVClientStructs.FFXIV.Client.Game.InventoryType.FreeCompanyGil);
            if (access != Constants.FCPermissions.FullAccess && access != Constants.FCPermissions.DepositOnly)
            {
                Chat.Result(Loc.GameText(nameof(Strings.Chat_SkippedGd)));
                return;
            }

            if (!TryParseAmount(args, playerGil, fcGil, true, out uint amount, out string error))
            {
                Chat.Error(error);
                return;
            }

            _executor.ExecuteDeposit(amount);
        }

        public void HandleWithdrawCommand(string args)
        {
            if (string.IsNullOrWhiteSpace(args))
            {
                Chat.Error(Loc.GameText(nameof(Strings.Chat_GwUsage)));
                return;
            }

            uint playerGil = GilValidator.GetPlayerGil();
            uint fcGil = GilValidator.GetFCGilHeader(); 

            if (_chestManager.GetChestAccess(FFXIVClientStructs.FFXIV.Client.Game.InventoryType.FreeCompanyGil) != Constants.FCPermissions.FullAccess)
            {
                Chat.Result(Loc.GameText(nameof(Strings.Chat_SkippedGw)));
                return;
            }

            if (!TryParseAmount(args, playerGil, fcGil, false, out uint amount, out string error))
            {
                Chat.Error(error);
                return;
            }

            _executor.ExecuteWithdraw(amount);
        }

        internal bool TryParseAmount(string input, uint playerGil, uint fcGil, bool isDeposit, out uint amount, out string error)
        {
            amount = 0;
            error = "";

            if (string.IsNullOrWhiteSpace(input))
            {
                error = Loc.GameText(nameof(Strings.Chat_GilAmountRequired));
                return false;
            }

            input = input.Trim().ToLower();

            if (input == "all")
            {
                if (isDeposit)
                {
                    uint alwaysKeep = _configuration.GilAlwaysKeep;
                    if (playerGil <= alwaysKeep)
                    {
                        error = Loc.GameFormat(nameof(Strings.Chat_GilAtAlwaysKeep), playerGil, alwaysKeep);
                        return false;
                    }
                    amount = playerGil - alwaysKeep;
                    uint fcRoom = GilValidator.MaxGil - fcGil;
                    amount = Math.Min(amount, fcRoom);
                }
                else
                {
                    amount = fcGil;
                    uint playerRoom = GilValidator.MaxGil - playerGil;
                    amount = Math.Min(amount, playerRoom);
                }
                return true;
            }

            var match = AmountPattern.Match(input);
            if (!match.Success)
            {
                error = Loc.GameText(nameof(Strings.Chat_GilInvalidFormat));
                return false;
            }

            string numPart = match.Groups[1].Value.Replace(",", "");
            string suffix = match.Groups[2].Value.ToLower();

            if (!double.TryParse(numPart, NumberStyles.Float, CultureInfo.InvariantCulture, out double baseValue))
            {
                error = Loc.GameText(nameof(Strings.Chat_GilParseFailed));
                return false;
            }

            if (suffix == "%")
            {
                if (baseValue < 1 || baseValue > 100)
                {
                    error = Loc.GameText(nameof(Strings.Chat_GilPercentRange));
                    return false;
                }

                double source = isDeposit ? playerGil : fcGil;
                amount = (uint)Math.Floor(source * baseValue / 100);

                if (amount < 1)
                {
                    error = Loc.GameFormat(nameof(Strings.Chat_GilPercentRoundsToZero), baseValue, source);
                    return false;
                }
                return true;
            }

            double multiplier = suffix switch
            {
                "k" => 1_000,
                "m" => 1_000_000,
                _ => 1
            };

            double result = baseValue * multiplier;

            if (result != Math.Floor(result))
            {
                error = Loc.GameFormat(nameof(Strings.Chat_GilNotWhole), result, (uint)Math.Floor(result));
                return false;
            }

            if (result < 1 || result > GilValidator.MaxGil)
            {
                error = Loc.GameFormat(nameof(Strings.Chat_GilAmountRange), GilValidator.MaxGil);
                return false;
            }

            amount = (uint)result;
            return true;
        }

        public void Dispose()
        {
            try
            {
                if (_fireCallbackHook != null)
                {
                    if (_fireCallbackHook.IsEnabled) _fireCallbackHook.Disable();
                    _fireCallbackHook.Dispose();
                    _fireCallbackHook = null;
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex, "[GilManager] Error disposing debug hook");
            }
            Plugin.AddonLifecycle.UnregisterListener(OnInputNumericSetup);
            Plugin.AddonLifecycle.UnregisterListener(OnBankSetup);
        }
    }
}
