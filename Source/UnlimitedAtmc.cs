using System;
using Il2Cpp;
using UnityEngine;
using UObj = UnityEngine.Object;

namespace IronNest.BudgetCuts;

public sealed partial class BudgetCutsMod
{
    private const string AtmcId = "ATMCShell";
    private const string UnlimitedAtmcId = "BudgetCuts_ATMCShell_Unlimited";
    // Native OnCardUsed/CompleteRequisition only decrement when MaxUses is positive.
    private const int UnlimitedUses = -1;
    private static bool _unlimitedAtmcReady;
    private static bool _unlimitedAtmcSpawned;

    private void InitializeUnlimitedAtmc()
    {
        // Mission checkpoint serialization captures physical cards by ID/use count. Give the
        // synthetic card its own identity and omit it from checkpoint capture; the ordinary
        // ATMC card and all existing save records remain intact. Progression's native save
        // routine only persists globally unlocked IDs; this ID is never unlocked or registered.
        bool checkpointGuard = Install(typeof(MissionSaveManager), "CapturePunchcards", nameof(ExcludeSyntheticAtmc), postfix: true);
        _unlimitedAtmcReady = _restockReady && checkpointGuard;
        LoggerInstance.Msg(_unlimitedAtmcReady
            ? "L: unlimited-use ATMC card enabled (one temporary card per active solo mission; requires an available/used ATMC card)."
            : "L: unlimited-use ATMC disabled (required lifecycle/checkpoint guard unavailable).");
    }

    private static void ExcludeSyntheticAtmc(Il2CppSystem.Collections.Generic.List<PunchcardSaveData> __result)
    {
        try
        {
            if (__result == null) return;
            for (int i = __result.Count - 1; i >= 0; i--)
            {
                var record = __result[i];
                if (record != null && record.Id == UnlimitedAtmcId) __result.RemoveAt(i);
            }
        }
        catch (Exception ex) { LogError("Exclude temporary ATMC from checkpoint", ex); }
    }

    private static void CheckAtmcCard(PunchcardRuntime card, ref PunchcardDefinitionV2 template, ref bool alreadyUnlimited)
    {
        if (card == null) return;
        var definition = card.CurrentDefinition;
        if (definition == null) return;
        if (definition.ID == UnlimitedAtmcId || (definition.ID == AtmcId && definition.MaxUses <= 0))
        {
            alreadyUnlimited = true;
            return;
        }
        // An actual physical ATMC card proves mission availability; do not unlock the demo asset
        // or introduce a new card from the entire catalogue just because L was pressed.
        if (definition.ID == AtmcId && definition.MaxUses > 0) template = definition;
    }

    private static void SpawnUnlimitedAtmc()
    {
        if (!_unlimitedAtmcReady || !TryGetContext(out var console))
        {
            _instance?.LoggerInstance.Msg("L: unlimited ATMC is available only in active solo missions.");
            return;
        }
        try
        {
            if (_unlimitedAtmcSpawned)
            {
                _instance?.LoggerInstance.Msg("L: the temporary unlimited ATMC card was already spawned in this mission.");
                return;
            }
            PunchcardDefinitionV2 template = null;
            bool alreadyUnlimited = false;
            foreach (var card in console.GetAllCards()) CheckAtmcCard(card, ref template, ref alreadyUnlimited);
            if (console.RequisitionSlot != null)
                CheckAtmcCard(console.RequisitionSlot.CurrentCard, ref template, ref alreadyUnlimited);
            if (alreadyUnlimited)
            {
                _instance?.LoggerInstance.Msg("L: an unlimited ATMC card already exists; no duplicate spawned.");
                _unlimitedAtmcSpawned = true;
                return;
            }
            if (template == null)
            {
                // If the ordinary card has already been spent in this mission, use its verified
                // exhaustion ticket rather than unlocking an unavailable/different card.
                PromoteExhausted();
                if (Exhausted.TryGetValue(AtmcId, out var ticket))
                {
                    template = ticket.Definition;
                    if (template == null)
                    {
                        var all = console.AllDefinitions;
                        if (all != null && all.ContainsKey(AtmcId)) template = all[AtmcId];
                    }
                    if (template != null && template.MaxUses != ticket.MaxUses) template = null;
                }
            }
            if (template == null || template.ID != AtmcId || template.MaxUses <= 0 || template.Graph == null)
            {
                _instance?.LoggerInstance.Msg("L: ATMC is not available or recorded as exhausted in this mission; no card created.");
                return;
            }
            // A separate ScriptableObject definition with the same graph, requirements, visuals,
            // shell delivery and storage constraints. Only the new clone changes its uses and ID.
            var created = UObj.Instantiate((UObj)template);
            var copy = created == null ? null : created.TryCast<PunchcardDefinitionV2>();
            if (copy == null || copy.ID != AtmcId || copy.Graph == null)
            {
                _instance?.LoggerInstance.Warning("L: unable to safely clone the ordinary ATMC card.");
                return;
            }
            copy.ID = UnlimitedAtmcId;
            copy.MaxUses = UnlimitedUses;
            copy.RemainingUses = UnlimitedUses;
            Normalize(copy);
            var cards = new Il2CppSystem.Collections.Generic.List<PunchcardDefinitionV2>();
            cards.Add(copy);
            console.SpawnIntoDeck(cards);
            _unlimitedAtmcSpawned = true;
            _instance?.LoggerInstance.Msg("L: spawned a temporary unlimited-use ATMC card; 1 RQ per normal redemption.");
        }
        catch (Exception ex) { LogError("L unlimited ATMC spawn", ex); }
    }
}
