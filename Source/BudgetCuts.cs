using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Il2Cpp;
using Il2CppInterop.Runtime;
using MelonLoader;
using UnityEngine;
using UObj = UnityEngine.Object;

[assembly: MelonInfo(typeof(IronNest.BudgetCuts.BudgetCutsMod), "Budget Cuts", "1.2.0", "Director")]
[assembly: MelonGame("Iron Nest", "Iron Nest Heavy Turret Simulator")]

namespace IronNest.BudgetCuts;

/// <summary>
/// A runtime price and manual exhausted-card restock modification. Normal redemption remains intact.
/// No save/edit/IO, RQ balance manipulation, or unlock manipulation.
/// </summary>
public sealed partial class BudgetCutsMod : MelonMod
{
    private const int FixedCost = 1;
    private static BudgetCutsMod _instance;
    private static readonly HashSet<string> LoggedCards = new(StringComparer.Ordinal);
    private static readonly HashSet<string> LoggedErrors = new(StringComparer.Ordinal);
    private int _installed;
    private int _expected;

    public override void OnInitializeMelon()
    {
        _instance = this;
        // Guard at the actual game entry points, not just the managed Cost getter.
        // These methods exist in the installed IL2CPP assembly. Native code reads the field directly.
        Install(typeof(PunchcardDocumentLibrary), "CreateDefinition", nameof(DefinitionCreated), true);
        Install(typeof(RequisitionConsoleManager), "RefreshDefinitions", nameof(DefinitionsRefreshed), true);
        Install(typeof(RequisitionConsoleManager), "SpawnIntoDeck", nameof(DeckSpawnPrefix));
        Install(typeof(PunchcardRuntime), "Initialize", nameof(InitializeCardPrefix));
        Install(typeof(PunchcardRuntime), "UpdateVisuals", nameof(PhysicalVisualPrefix));
        Install(typeof(UIPunchcard), "Initialize", nameof(InitializeCardPrefix));
        Install(typeof(UIPunchcard), "UpdateVisuals", nameof(UiVisualPrefix));
        Install(typeof(RequisitionSlot), "PlaceCard", nameof(PlaceCardPrefix));
        Install(typeof(RequisitionSlot), "AttemptRequisition", nameof(RedeemPrefix));
        LoggerInstance.Msg($"Budget Cuts 1.2.0: {_installed}/{_expected} price guards installed; target {FixedCost} RQ per card.");
        if (_installed != _expected)
            LoggerInstance.Warning("One or more game hooks failed; scene sweeps remain active, but full price coverage is not guaranteed. Check the log before playing.");
        InitializeRestock();
        InitializeUnlimitedAtmc();
    }

    public override void OnSceneWasLoaded(int buildIndex, string sceneName) => Sweep(false);
    public override void OnSceneWasInitialized(int buildIndex, string sceneName) => Sweep(true);

    private bool Install(Type type, string targetName, string patchName, bool postfix = false, string alsoPostfix = null)
    {
        _expected++;
        try
        {
            // Reject ambiguous overloads instead of patching a different method after an update.
            MethodInfo target = null;
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance))
            {
                if (method.Name != targetName) continue;
                if (target != null) throw new AmbiguousMatchException(targetName);
                target = method;
            }
            if (target == null) throw new MissingMethodException(type.FullName, targetName);
            var patch = typeof(BudgetCutsMod).GetMethod(patchName, BindingFlags.Static | BindingFlags.NonPublic)
                ?? throw new MissingMethodException(nameof(BudgetCutsMod), patchName);
            var hm = new HarmonyMethod(patch);
            if (postfix) HarmonyInstance.Patch(target, postfix: hm);
            else if (alsoPostfix != null)
            {
                var after = typeof(BudgetCutsMod).GetMethod(alsoPostfix, BindingFlags.Static | BindingFlags.NonPublic)
                    ?? throw new MissingMethodException(nameof(BudgetCutsMod), alsoPostfix);
                HarmonyInstance.Patch(target, prefix: hm, postfix: new HarmonyMethod(after));
            }
            else HarmonyInstance.Patch(target, prefix: hm);
            _installed++;
            return true;
        }
        catch (Exception ex)
        {
            LoggerInstance.Warning($"Could not hook {type.Name}.{targetName}: {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    // Normalize only the price; the restock feature sets uses on a NEW definition clone.
    private static bool Normalize(PunchcardDefinitionV2 def)
    {
        try
        {
            if (def == null || def.Cost == FixedCost) return false;
            int previous = def.Cost;
            def.Cost = FixedCost;
            string id = def.ID;
            if (string.IsNullOrEmpty(id)) id = def.name;
            if (string.IsNullOrEmpty(id)) id = "(unnamed card)";
            if (LoggedCards.Add(id))
                _instance?.LoggerInstance.Msg($"Card {id}: {previous} -> {FixedCost} RQ");
            return true;
        }
        catch (Exception ex)
        {
            LogError("Card price", ex);
            return false;
        }
    }

    private static void LogError(string location, Exception ex)
    {
        if (LoggedErrors.Add(location))
            _instance?.LoggerInstance.Warning($"{location}: {ex.GetType().Name}: {ex.Message}");
    }

    // Include ScriptableObject assets as well as runtime clones, including those not yet unlocked.
    // This changes only the in-memory field; it does not add entries to the player's deck.
    private static void Sweep(bool refreshVisuals)
    {
        try
        {
            // Use the non-generic native Unity search overloads to avoid requiring
            // game-generated generic method instantiations for the mod's type arguments.
            var defs = Resources.FindObjectsOfTypeAll(Il2CppType.Of<PunchcardDefinitionV2>());
            foreach (var obj in defs)
                if (obj != null) Normalize(obj.TryCast<PunchcardDefinitionV2>());
            if (!refreshVisuals) return;
            foreach (var obj in UObj.FindObjectsByType(Il2CppType.Of<PunchcardRuntime>(), FindObjectsSortMode.None))
            {
                if (obj == null) continue;
                var card = obj.TryCast<PunchcardRuntime>();
                if (card != null && card.CurrentDefinition != null) card.UpdateVisuals();
            }
            foreach (var obj in UObj.FindObjectsByType(Il2CppType.Of<UIPunchcard>(), FindObjectsSortMode.None))
            {
                if (obj == null) continue;
                var card = obj.TryCast<UIPunchcard>();
                if (card != null && card.CurrentDefinition != null) card.UpdateVisuals();
            }
        }
        catch (Exception ex) { LogError("Scene price sweep", ex); }
    }

    private static void DefinitionCreated(PunchcardDefinitionV2 __result) => Normalize(__result);
    private static void DefinitionsRefreshed() => Sweep(false);
    private static void InitializeCardPrefix(PunchcardDefinitionV2 __0) => Normalize(__0);

    private static void DeckSpawnPrefix(Il2CppSystem.Collections.Generic.List<PunchcardDefinitionV2> __0)
    {
        try
        {
            if (__0 == null) return;
            for (int i = 0; i < __0.Count; i++) Normalize(__0[i]);
        }
        catch (Exception ex) { LogError("Deck prices", ex); }
    }

    private static void PhysicalVisualPrefix(PunchcardRuntime __instance)
    {
        try { if (__instance != null) Normalize(__instance.CurrentDefinition); }
        catch (Exception ex) { LogError("Physical card visuals", ex); }
    }

    private static void UiVisualPrefix(UIPunchcard __instance)
    {
        try { if (__instance != null) Normalize(__instance.CurrentDefinition); }
        catch (Exception ex) { LogError("UI card visuals", ex); }
    }

    private static void PlaceCardPrefix(PunchcardRuntime __0) => PhysicalVisualPrefix(__0);

    // Before the game's balance/requirement/use checks, update the same definition it reads.
    // The base game performs normal deduction, consumes uses, applies unlocks, and awards RQ.
    private static void RedeemPrefix(RequisitionSlot __instance)
    {
        try { if (__instance != null) { PhysicalVisualPrefix(__instance.CurrentCard); WatchBefore(__instance.CurrentCard); } }
        catch (Exception ex) { LogError("Requisition price", ex); }
    }
}




