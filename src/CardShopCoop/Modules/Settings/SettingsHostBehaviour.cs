using System;
using System.Collections;
using System.Collections.Generic;
using CardShopCoop.Api;
using CardShopCoop.Attributes;
using CardShopCoop.Modules.Catalog;
using CardShopCoop.Net;
using CardShopCoop.Net.Connection;
using CardShopCoop.Runtime;
using CoopBehaviour = CardShopCoop.Runtime.CoopBehaviour;
using HarmonyLib;
using UnityEngine;

namespace CardShopCoop.Modules.Settings
{
    /// <summary>Host authority for the non-decoration shop settings channel.</summary>
    [ServerBehaviour]
    public sealed class SettingsHostBehaviour : CoopBehaviour
    {
        private const byte OpGameEvent = 3;
        private const byte OpGameEventFee = 4;
        private const byte OpCashier = 5;
        private const byte OpTableNumber = 6;
        private const int MaxWireListCount = 255;

        /// <summary>Vanilla's set-event-price screen only clamps the fee to non-negative (it lets
        /// the player type any value the input field can hold), so the host applies the same
        /// non-negative floor plus a generous absolute ceiling. This keeps a hostile client from
        /// storing an absurd or precision-breaking fee in the shared price list.</summary>
        private const float GameEventFeeMax = 1_000_000f;

        private static SettingsHostBehaviour _active;
        private static bool _applyingRemote;

        private bool _shutdown;
        private bool _initialized;

        private void OnEnable()
        {
            if (_shutdown || _initialized)
            {
                return;
            }

            try
            {
                _active = this;
                Patch(typeof(GameEventFormatPatch));
                Patch(typeof(GameEventResetPatch));
                Patch(typeof(GameEventFeePatch));
                Patch(typeof(CashierCheckoutPatch));
                Patch(typeof(CashierTradePatch));
                Patch(typeof(TableNumberPatch));
                Patch(typeof(DelayGoNextDayPatch));
                CEventManager.AddListener<CEventPlayer_OnMoneyCurrencyUpdated>(OnCurrencyUpdated);
            }
            catch (Exception error)
            {
                CoopPlugin.Log.LogError("Settings host initialization failed: " + error);
                CEventManager.RemoveListener<CEventPlayer_OnMoneyCurrencyUpdated>(OnCurrencyUpdated);

                if (ReferenceEquals(_active, this))
                {
                    _active = null;
                }

                throw;
            }
            _initialized = true;
        }

        private void Patch(Type patchType)
        {
            Harmony.CreateClassProcessor(patchType).Patch();
        }

        [OnFullyJoined]
        private void SendJoinBaseline(PeerConnection connection)
        {
            if (_shutdown || connection == null || !IsJoinPhase(connection.State)
                || !RuntimeContext.InGame() || !SettingsInterop.IsSceneReady)
            {
                return;
            }

            PeerHandle.ForConnection(connection)?.Send(BuildFullState());
        }

        [MessageHandler]
        private ActionOutcome HandleOperation(CoopMessageContext context, SettingsOpMessage message)
        {
            if (!IsFullyJoinedSender(context))
            {
                return ActionOutcome.Reject("settings operation from a sender that is not fully joined");
            }

            if (message == null)
            {
                CoopPlugin.Log.LogWarning("Settings: rejected null authenticated operation from "
                    + (context.Peer == null ? "?" : context.Peer.Name) + ".");
                return ActionOutcome.Reject("settings operation payload is missing");
            }

            if (!TryValidateOperation(message, out var reason))
            {
                CoopPlugin.Log.LogWarning("Settings: rejected malformed authenticated operation from "
                    + context.Peer.Name + ": " + reason);
                return RejectOperation(context, reason);
            }

            switch (message.Op)
            {
                case OpGameEvent:
                    CPlayerData.m_PendingGameEventFormat = (EGameEventFormat)message.Index;
                    CPlayerData.m_PendingGameEventExpansionType = message.Expansion;
                    return ApplyAndAnswer(context, BuildGameEventState());
                case OpGameEventFee:
                    _applyingRemote = true;
                    try
                    {
                        PriceChangeManager.SetGameEventPrice((EGameEventFormat)message.Index,
                            Mathf.Clamp(message.Fee, 0f, GameEventFeeMax));
                    }
                    finally
                    {
                        _applyingRemote = false;
                    }

                    return ApplyAndAnswer(context, BuildGameEventFeeState(
                        (EGameEventFormat)message.Index));
                case OpCashier:
                    {
                        // The intent names the live counter. A null means the entity is not live on
                        // this peer; log and drop instead of resolving any fallback identity.
                        var counter = message.Cashier;
                        if (counter == null)
                        {
                            CoopPlugin.Log.LogWarning("Settings: dropped cashier intent with no live "
                                + "counter from " + context.Peer.Name + ".");
                            return RejectOperation(context, "cashier is not live on the host");
                        }

                        ApplyCashier(counter, message.CashierFlags);
                        return ApplyAndAnswer(context, BuildCashierState(counter));
                    }
                case OpTableNumber:
                    {
                        var table = message.Table;
                        if (table == null)
                        {
                            CoopPlugin.Log.LogWarning("Settings: dropped table intent with no live "
                                + "table from " + context.Peer.Name + ".");
                            return RejectOperation(context, "play table is not live on the host");
                        }

                        ApplyTableNumber(table, message.TableNumber);
                        return ApplyAndAnswer(context, BuildTableState(table));
                    }
                default:
                    CoopPlugin.Log.LogWarning("Settings: unknown sub-op " + message.Op);
                    return ActionOutcome.Reject("unknown settings operation");
            }
        }

        /// <summary>Publishes the resulting state to every other peer and answers the actor with
        /// the same authoritative state.</summary>
        private ActionOutcome ApplyAndAnswer(CoopMessageContext context,
            SettingsStateMessage state)
        {
            if (state == null)
            {
                return ActionOutcome.Applied();
            }

            if (context?.Peer != null)
            {
                Context.BroadcastExcept(context.Peer, state);
            }

            return ActionOutcome.Applied(new SettingsOpResponse { State = state });
        }

        /// <summary>A refusal still answers with the host's authoritative settings so the actor's
        /// optimistic local mutation settles to what the host actually holds.</summary>
        private static ActionOutcome RejectOperation(CoopMessageContext context, string reason)
        {
            var active = _active;
            if (active == null || context?.Peer == null || !SettingsInterop.IsSceneReady)
            {
                return ActionOutcome.Reject(reason);
            }

            return ActionOutcome.Reject(reason, new SettingsOpResponse
            {
                State = BuildFullState(),
            });
        }

        private static bool IsValidEventIndex(int index, bool allowNone)
        {
            return index >= (allowNone ? (int)EGameEventFormat.None : 0)
                && index < (int)EGameEventFormat.MAX;
        }

        private static bool IsValidExpansion(ECardExpansionType expansion)
        {
            var value = (int)expansion;
            // The loaded enum is the membership truth (EPL mints its expansions into it at
            // prepatch), so this accepts vanilla and modded expansions alike. Exclude the MAX
            // sentinel, which is a real member but not a usable expansion.
            return value >= (int)ECardExpansionType.None
                && value != (int)ECardExpansionType.MAX
                && CatalogApi.IsDefinedEnumValue(EnumKind.CardExpansion, value);
        }

        private static bool IsFinite(float value)
            => !float.IsNaN(value) && !float.IsInfinity(value);

        private static bool TryValidateOperation(SettingsOpMessage message, out string reason)
        {
            reason = null;
            switch (message.Op)
            {
                case OpGameEvent:
                    if (!IsValidEventIndex(message.Index, allowNone: true))
                    {
                        reason = "game event format is outside the enum range";
                    }
                    else if (message.Index >= 0 && (CPlayerData.m_SetGameEventPriceList == null
                        || message.Index >= CPlayerData.m_SetGameEventPriceList.Count
                        || message.Index >= MaxWireListCount))
                    {
                        reason = "game event format list index is out of bounds";
                    }
                    else if (!IsValidExpansion(message.Expansion))
                    {
                        reason = "game event expansion is outside the enum range";
                    }

                    return reason == null;

                case OpGameEventFee:
                    if (!IsValidEventIndex(message.Index, allowNone: false))
                    {
                        reason = "game event fee format is outside the enum range";
                    }
                    else if (!IsFinite(message.Fee) || message.Fee < 0f)
                    {
                        reason = "game event fee is not a finite non-negative value";
                    }
                    else if (CPlayerData.m_SetGameEventPriceList == null
                        || message.Index >= CPlayerData.m_SetGameEventPriceList.Count
                        || message.Index >= MaxWireListCount)
                    {
                        reason = "game event fee list index is out of bounds";
                    }

                    return reason == null;

                case OpCashier:
                    // The live object is checked in HandleOperation; here only the payload's own
                    // range is checked.
                    if ((message.CashierFlags & ~3) != 0)
                    {
                        reason = "cashier flags contain unknown bits";
                    }

                    return reason == null;

                case OpTableNumber:
                    if (message.TableNumber < 0 || message.TableNumber > byte.MaxValue)
                    {
                        reason = "table number is outside the wire range";
                    }

                    return reason == null;

                default:
                    reason = "unknown settings operation";
                    return false;
            }
        }

        private void ApplyCashier(InteractableCashierCounter counter, byte flags)
        {
            if (counter == null)
            {
                return;
            }

            var checkout = (flags & 1) != 0;
            var trade = (flags & 2) != 0;
            _applyingRemote = true;
            try
            {
                if (counter.CanCheckout() != checkout)
                {
                    counter.SetCanCheckout(checkout);
                }

                if (counter.CanTradeCard() != trade)
                {
                    counter.SetCanTradeCard(trade);
                }
            }
            finally
            {
                _applyingRemote = false;
            }

        }

        private void ApplyTableNumber(InteractablePlayTable table, int number)
        {
            if (table == null)
            {
                return;
            }

            _applyingRemote = true;
            try
            {
                if (table.GetTournamentPlayTableNumber() != number)
                {
                    table.SetTournamentPlayTableNumber(Mathf.Max(0, number));
                }
            }
            finally
            {
                _applyingRemote = false;
            }

        }

        private bool IsFullyJoinedSender(CoopMessageContext context)
        {
            return !_shutdown && RuntimeContext.InGame()
                && context?.Peer != null
                && context.Peer.State == ConnectionState.FullyJoined;
        }

        private static bool IsJoinPhase(ConnectionState state)
        {
            return state == ConnectionState.Transferring || state == ConnectionState.FullyJoined;
        }

        private void Broadcast(SettingsStateMessage message)
        {
            if (_shutdown || !RuntimeContext.InGame() || message == null)
            {
                return;
            }

            Context.Broadcast(message);
        }

        /// <summary>The host's display currency changed. Clients follow it for the session so
        /// every register uses the same denomination list and values.</summary>
        private static void OnCurrencyUpdated(CEventPlayer_OnMoneyCurrencyUpdated _)
        {
            var active = _active;
            if (active == null || active._shutdown || _applyingRemote)
            {
                return;
            }

            var state = BuildCurrencyState();
            if (state != null)
            {
                CoopPlugin.Log.LogInfo("Settings host: currency changed to "
                    + (EMoneyCurrencyType)state.CurrencyType + "; broadcasting it.");
            }
            active.Broadcast(state);
        }

        private static SettingsStateMessage BuildCurrencyState()
        {
            var manager = SettingsInterop.FindGameManager();
            return manager == null ? null : new SettingsStateMessage
            {
                Full = false,
                Index = 8,
                CurrencyType = (int)manager.m_CurrencyType,
            };
        }

        private static SettingsStateMessage BuildGameEventState()
        {
            return new SettingsStateMessage
            {
                Full = false,
                Index = 4,
                GameEventFormat = (int)CPlayerData.m_GameEventFormat,
                PendingGameEventFormat = (int)CPlayerData.m_PendingGameEventFormat,
                GameEventExpansion = CPlayerData.m_GameEventExpansionType,
                PendingGameEventExpansion = CPlayerData.m_PendingGameEventExpansionType,
            };
        }

        private static SettingsStateMessage BuildGameEventFeeState(EGameEventFormat format)
        {
            var index = (int)format;
            var fees = CPlayerData.m_SetGameEventPriceList;
            var message = new SettingsStateMessage
            {
                Full = false,
                Index = 5,
                ItemIndex = index,
                GameEventPriceCount = Math.Min(fees?.Count ?? 0, MaxWireListCount),
            };
            if (fees != null && index >= 0 && index < fees.Count)
            {
                message.GameEventPrices.Add(fees[index]);
            }

            if (index >= message.GameEventPriceCount)
            {
                message.Tombstone = true;
            }

            return message;
        }

        private static SettingsStateMessage BuildFullState()
        {
            var message = new SettingsStateMessage
            {
                GameEventFormat = (int)CPlayerData.m_GameEventFormat,
                PendingGameEventFormat = (int)CPlayerData.m_PendingGameEventFormat,
                GameEventExpansion = CPlayerData.m_GameEventExpansionType,
                PendingGameEventExpansion = CPlayerData.m_PendingGameEventExpansionType,
                GameEventPriceCount = Math.Min(CPlayerData.m_SetGameEventPriceList?.Count ?? 0,
                    MaxWireListCount),
                CashierCount = Math.Min(SettingsInterop.FindShelfManager()?.m_CashierCounterList?.Count ?? 0,
                    MaxWireListCount),
                TableCount = Math.Min(SettingsInterop.FindShelfManager()?.m_PlayTableList?.Count ?? 0,
                    MaxWireListCount),
                CurrencyType = SettingsInterop.FindGameManager() is { } gameManager
                    ? (int)gameManager.m_CurrencyType : -1,
            };

            var fees = CPlayerData.m_SetGameEventPriceList;
            for (var i = 0; fees != null && i < Mathf.Min(fees.Count, 255); i++)
            {
                message.GameEventPrices.Add(fees[i]);
            }

            CopyCashiers(message.CashierFlags, message.Cashiers);
            CopyTables(message.TableNumbers, message.Tables);
            return message;
        }

        /// <summary>Serializes the baseline cashier flags alongside each live counter. The client
        /// applies each flag to the object it names, so a host/client list-order divergence cannot
        /// land a flag on the wrong counter.</summary>
        private static void CopyCashiers(List<byte> destination,
            List<InteractableCashierCounter> counters)
        {
            var list = SettingsInterop.FindShelfManager()?.m_CashierCounterList;
            for (var i = 0; list != null && i < Mathf.Min(list.Count, 255); i++)
            {
                var counter = list[i];
                var flags = (byte)((counter != null && counter.CanCheckout() ? 1 : 0)
                    | (counter != null && counter.CanTradeCard() ? 2 : 0));
                destination.Add(flags);
                counters.Add(counter);
            }
        }

        /// <summary>Serializes the baseline table numbers alongside each live play table, mirroring
        /// <see cref="CopyCashiers"/>.</summary>
        private static void CopyTables(List<byte> destination, List<InteractablePlayTable> tables)
        {
            var list = SettingsInterop.FindShelfManager()?.m_PlayTableList;
            for (var i = 0; list != null && i < Mathf.Min(list.Count, 255); i++)
            {
                var table = list[i];
                var number = table == null ? 0 : table.GetTournamentPlayTableNumber();
                destination.Add((byte)Mathf.Clamp(number, 0, 255));
                tables.Add(table);
            }
        }

        internal void Shutdown()
        {
            if (_shutdown)
            {
                return;
            }

            _shutdown = true;
            CEventManager.RemoveListener<CEventPlayer_OnMoneyCurrencyUpdated>(OnCurrencyUpdated);
            if (ReferenceEquals(_active, this))
            {
                _active = null;
            }

            _applyingRemote = false;
        }

        private void OnDestroy() => Shutdown();

        private static void BroadcastGameEvent()
        {
            if (_applyingRemote || _active == null || _active._shutdown)
            {
                return;
            }

            _active.Broadcast(BuildGameEventState());
        }

        private static void BroadcastGameEventFee(EGameEventFormat format)
        {
            if (_applyingRemote || _active == null || _active._shutdown)
            {
                return;
            }

            _active.Broadcast(BuildGameEventFeeState(format));
        }

        private static void BroadcastCashier(InteractableCashierCounter counter)
        {
            if (_applyingRemote || _active == null || _active._shutdown)
            {
                return;
            }

            _active.PublishCashier(counter, "cashier setting mutation");
        }

        private static void BroadcastTable(InteractablePlayTable table)
        {
            if (_applyingRemote || _active == null || _active._shutdown)
            {
                return;
            }

            _active.PublishTable(table, "table number mutation");
        }

        private void PublishCashier(InteractableCashierCounter counter, string source)
        {
            if (counter == null)
            {
                CoopPlugin.Log.LogWarning("Settings host: " + source + " has no live counter.");
                return;
            }

            Broadcast(BuildCashierState(counter));
        }

        private static SettingsStateMessage BuildCashierState(InteractableCashierCounter counter)
        {
            var message = new SettingsStateMessage
            {
                Full = false,
                Index = 6,
                Cashier = counter,
                CashierCount = Math.Min(
                    SettingsInterop.FindShelfManager()?.m_CashierCounterList?.Count ?? 0,
                    MaxWireListCount),
            };
            message.CashierFlags.Add((byte)((counter.CanCheckout() ? 1 : 0)
                | (counter.CanTradeCard() ? 2 : 0)));
            return message;
        }

        private void PublishTable(InteractablePlayTable table, string source)
        {
            if (table == null)
            {
                CoopPlugin.Log.LogWarning("Settings host: " + source + " has no live table.");
                return;
            }

            Broadcast(BuildTableState(table));
        }

        private static SettingsStateMessage BuildTableState(InteractablePlayTable table)
        {
            var message = new SettingsStateMessage
            {
                Full = false,
                Index = 7,
                Table = table,
                TableCount = Math.Min(
                    SettingsInterop.FindShelfManager()?.m_PlayTableList?.Count ?? 0,
                    MaxWireListCount),
            };
            message.TableNumbers.Add((byte)Mathf.Clamp(
                table.GetTournamentPlayTableNumber(), 0, 255));
            return message;
        }

        [HarmonyPatch(typeof(SetGameEventFormatScreen), "OnPressConfirmBtn")]
        private static class GameEventFormatPatch
        {
            [HarmonyPostfix]
            private static void Postfix() => BroadcastGameEvent();
        }

        [HarmonyPatch(typeof(SetGameEventScreen), "OnPressReset")]
        private static class GameEventResetPatch
        {
            [HarmonyPostfix]
            private static void Postfix() => BroadcastGameEvent();
        }

        [HarmonyPatch(typeof(PriceChangeManager), "SetGameEventPrice")]
        private static class GameEventFeePatch
        {
            [HarmonyPostfix]
            private static void Postfix(EGameEventFormat gameEventFormat)
                => BroadcastGameEventFee(gameEventFormat);
        }

        [HarmonyPatch(typeof(InteractableCashierCounter), "SetCanCheckout")]
        private static class CashierCheckoutPatch
        {
            [HarmonyPostfix]
            private static void Postfix(InteractableCashierCounter __instance)
                => BroadcastCashier(__instance);
        }

        [HarmonyPatch(typeof(InteractableCashierCounter), "SetCanTradeCard")]
        private static class CashierTradePatch
        {
            [HarmonyPostfix]
            private static void Postfix(InteractableCashierCounter __instance)
                => BroadcastCashier(__instance);
        }

        [HarmonyPatch(typeof(InteractablePlayTable), "SetTournamentPlayTableNumber")]
        private static class TableNumberPatch
        {
            [HarmonyPostfix]
            private static void Postfix(InteractablePlayTable __instance)
                => BroadcastTable(__instance);
        }

        /// <summary>DelayGoNextDay applies the selected format and expansion after its waits.
        /// Relay the authoritative values at that mutation boundary on both game baselines.</summary>
        [HarmonyPatch(typeof(EndOfDayReportScreen), "DelayGoNextDay")]
        private static class DelayGoNextDayPatch
        {
            [HarmonyPostfix]
            private static void Postfix(ref IEnumerator __result)
            {
                if (__result != null)
                {
                    __result = Relay(__result);
                }
            }

            private static IEnumerator Relay(IEnumerator inner)
            {
                while (true)
                {
                    var format = CPlayerData.m_GameEventFormat;
                    var expansion = CPlayerData.m_GameEventExpansionType;
                    if (!inner.MoveNext())
                    {
                        yield break;
                    }

                    if (format != CPlayerData.m_GameEventFormat
                        || expansion != CPlayerData.m_GameEventExpansionType)
                    {
                        BroadcastGameEvent();
                    }

                    yield return inner.Current;
                }
            }
        }
    }
}
