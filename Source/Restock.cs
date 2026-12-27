using System;
using System.Collections.Generic;
using Il2Cpp;
using Il2CppIronNest.Multiplayer;
using UnityEngine;
using UnityEngine.InputSystem;
using UObj = UnityEngine.Object;

namespace IronNest.BudgetCuts;

public sealed partial class BudgetCutsMod
{
    // A watch is created only for a real in-play card observed with positive remaining uses.
    // It becomes a restock ticket only after the native game has reduced that definition to zero.
    private sealed class SpendWatch
    {
        public readonly string Id;
        public readonly int MaxUses;
        public readonly PunchcardDefinitionV2 Definition;
        public SpendWatch(PunchcardDefinitionV2 definition)
        {
            Id = definition.ID;
            MaxUses = definition.MaxUses;
            Definition = definition;
        }
    }

    private static readonly Dictionary<int, SpendWatch> Watches = new();
    private static readonly Dictionary<string, SpendWatch> Exhausted = new(StringComparer.Ordinal);
    private static bool _restockReady;
    private static IntPtr _missionIdentity;
    private static int _consoleIdentity;

    private void InitializeRestock()
    {
        int installedBefore = _installed;
        int expectedBefore = _expected;
        bool complete = Install(typeof(RequisitionSlot), "CompleteRequisition", nameof(CompleteBefore), alsoPostfix: nameof(UseAfter));
        // An additional hook for builds that call the non-inlined OnCardUsed implementation.
        Install(typeof(PunchcardRuntime), "OnCardUsed", nameof(UseBefore), alsoPostfix: nameof(UseAfter));
        bool setup = Install(typeof(MissionManager), "SetupMissionPunchcards", nameof(ResetLedgerHook));
        bool clear = Install(typeof(RequisitionConsoleManager), "ClearAllCards", nameof(ResetLedgerHook));
        bool phase = Install(typeof(MissionManager), "SetPhase", nameof(PhaseBefore));
        _restockReady = complete && setup && clear && phase;
        LoggerInstance.Msg($"F7 restock: {_installed - installedBefore}/{_expected - expectedBefore} lifecycle guards installed; {(_restockReady ? "enabled (active solo missions only)" : "disabled (missing essential lifecycle hook)") }.");
    }

    public override void OnUpdate()
    {
        // The game's existing Unity Input System; no global keyboard hooks or polling native assets every frame.
        if (!_restockReady) return;
        try
        {
            var keyboard = Keyboard.current;
            if (!Application.isFocused || keyboard == null) return;
            if (keyboard.f7Key != null && keyboard.f7Key.wasPressedThisFrame) RestockExhausted();
            if (_unlimitedAtmcReady && keyboard.lKey != null && keyboard.lKey.wasPressedThisFrame) SpawnUnlimitedAtmc();
        }
        catch (Exception ex) { LogError("Budget Cuts key input", ex); }
    }

    private static void ResetLedgerHook() => ResetLedger();
    private static void PhaseBefore(MissionManager.GamePhase __0)
    {
        if (__0 != MissionManager.GamePhase.MissionActive) ResetLedger();
    }

    private static void ResetLedger()
    {
        Watches.Clear();
        Exhausted.Clear();
        _unlimitedAtmcSpawned = false;
        _missionIdentity = IntPtr.Zero;
        _consoleIdentity = 0;
    }

    private static bool TryGetContext(out RequisitionConsoleManager console)
    {
        console = null;
        if (!_restockReady) return false;
        var mission = MissionManager.Instance;
        var multiplayer = MultiplayerMission.Instance;
        if (mission == null || mission.CurrentPhase != MissionManager.GamePhase.MissionActive ||
            mission.CurrentMission == null || (multiplayer != null && multiplayer.IsActive))
        {
            ResetLedger();
            return false;
        }
        console = RequisitionConsoleManager.Instance;
        if (console == null || console.DeckArea == null || console.DragSurface == null) return false;
        var missionId = mission.CurrentMission.Pointer;
        int consoleId = console.GetInstanceID();
        if (missionId != _missionIdentity || consoleId != _consoleIdentity)
        {
            ResetLedger();
            _missionIdentity = missionId;
            _consoleIdentity = consoleId;
        }
        return true;
    }

    private static void CompleteBefore(PunchcardRuntime __0) => WatchBefore(__0);
    private static void UseBefore(PunchcardRuntime __instance) => WatchBefore(__instance);
    private static void UseAfter()
    {
        try { if (TryGetContext(out _)) PromoteExhausted(); }
        catch (Exception ex) { LogError("Confirm consumed card", ex); }
    }

    private static void WatchBefore(PunchcardRuntime card)
    {
        try
        {
            if (card == null || !TryGetContext(out _)) return;
            var definition = card.CurrentDefinition;
            if (definition == null || definition.MaxUses <= 0 || definition.RemainingUses <= 0 || string.IsNullOrEmpty(definition.ID)) return;
            int key = definition.GetInstanceID();
            if (!Watches.ContainsKey(key)) Watches.Add(key, new SpendWatch(definition));
        }
        catch (Exception ex) { LogError("Watch limited card", ex); }
    }

    private static void PromoteExhausted()
    {
        // A single ticket per card ID; repeated callbacks cannot duplicate an exhausted card.
        List<int> done = new();
        foreach (var entry in Watches)
        {
            var watch = entry.Value;
            if (watch.Definition == null || watch.Definition.MaxUses <= 0)
            {
                done.Add(entry.Key);
                continue;
            }
            if (watch.Definition.RemainingUses > 0) continue;
            if (!Exhausted.ContainsKey(watch.Id))
            {
                Exhausted.Add(watch.Id, watch);
                _instance?.LoggerInstance.Msg($"Limited card exhausted: {watch.Id} (F7 to restock).");
            }
            done.Add(entry.Key);
        }
        foreach (int key in done) Watches.Remove(key);
    }

    private static void AddUsableCard(HashSet<string> usable, PunchcardRuntime card)
    {
        if (card == null) return;
        var def = card.CurrentDefinition;
        if (def != null && !string.IsNullOrEmpty(def.ID) && (def.MaxUses <= 0 || def.RemainingUses > 0)) usable.Add(def.ID);
    }

    private static HashSet<string> GetUsableIds(RequisitionConsoleManager console)
    {
        var usable = new HashSet<string>(StringComparer.Ordinal);
        foreach (var card in console.GetAllCards()) AddUsableCard(usable, card);
        // Explicitly account for a card currently in the redemption slot too.
        if (console.RequisitionSlot != null) AddUsableCard(usable, console.RequisitionSlot.CurrentCard);
        return usable;
    }

    private static PunchcardDefinitionV2 MakeReplacement(RequisitionConsoleManager console, SpendWatch ticket)
    {
        var template = ticket.Definition;
        if (template == null)
        {
            // A native definition can be destroyed with its physical card. Recover only the same
            // known card ID from the current console, never browse locked/different cards for additions.
            var all = console.AllDefinitions;
            if (all == null || !all.ContainsKey(ticket.Id)) return null;
            template = all[ticket.Id];
        }
        if (template == null || template.ID != ticket.Id || template.MaxUses != ticket.MaxUses || ticket.MaxUses <= 0) return null;
        var created = UObj.Instantiate((UObj)template);
        var copy = created == null ? null : created.TryCast<PunchcardDefinitionV2>();
        if (copy == null || copy.ID != ticket.Id || copy.MaxUses != ticket.MaxUses) return null;
        // Only the newly cloned definition is refilled. No existing object's use count is changed.
        copy.RemainingUses = ticket.MaxUses;
        Normalize(copy);
        return copy;
    }

    private static void RestockExhausted()
    {
        if (!TryGetContext(out var console))
        {
            _instance?.LoggerInstance.Msg("F7: restock is available only during an active solo mission.");
            return;
        }
        PromoteExhausted();
        if (Exhausted.Count == 0)
        {
            _instance?.LoggerInstance.Msg("F7: no exhausted limited-use cards to restock.");
            return;
        }
        var usable = GetUsableIds(console);
        var ready = new List<string>(Exhausted.Keys);
        int spawned = 0;
        foreach (string id in ready)
        {
            if (!Exhausted.TryGetValue(id, out var ticket) || usable.Contains(id)) continue;
            try
            {
                var copy = MakeReplacement(console, ticket);
                if (copy == null)
                {
                    _instance?.LoggerInstance.Warning($"F7: cannot safely recreate {id}; no card spawned.");
                    continue;
                }
                var single = new Il2CppSystem.Collections.Generic.List<PunchcardDefinitionV2>();
                single.Add(copy);
                // Use the game's own normal physical-card creation/layout path, not a deck rebuild.
                console.SpawnIntoDeck(single);
                Exhausted.Remove(id);
                usable.Add(id);
                spawned++;
                _instance?.LoggerInstance.Msg($"F7 restocked {id}: {ticket.MaxUses} use(s), {FixedCost} RQ per redemption.");
            }
            catch (Exception ex) { LogError("F7 spawn " + id, ex); }
        }
        _instance?.LoggerInstance.Msg($"F7: {spawned} replacement card(s) spawned; {Exhausted.Count} exhausted type(s) still pending.");
    }
}

