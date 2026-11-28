using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace FellSellBows;

// Mad: bows can be crafted, and the better the bow, the more it asks for: 4 different materials for
// the Hunter's Bow, 7 for the Swift Bow, 10 for the Heavy Bow. The materials are picked from what
// vanilla weapon recipes of the bow's rarity use (dearest first), so they follow the game's own
// tiers; the Heavy Bow takes the rarest materials in the game, in double quantities, and the gold
// cost of the dearest weapon recipe. Recipes are known from the start.
internal static class BowRecipes
{
    static readonly List<RecipeData> Made = new();

    // Puts our recipes into the manager's lists (idempotent; runs after Awake and after a save loads).
    internal static void Ensure(CraftingManager cm)
    {
        if (cm == null || cm.allRecipes == null) return;
        Bows.Ensure();
        if (Made.Count == 0) Build(cm);
        foreach (var r in Made)
        {
            if (!cm.allRecipes.Contains(r)) cm.allRecipes.Add(r);
            try { if (cm._unlockedRecipes != null && !cm._unlockedRecipes.Contains(r)) cm._unlockedRecipes.Add(r); } catch { }
        }
    }

    static void Build(CraftingManager cm)
    {
        var all = cm.allRecipes;
        foreach (var d in Bows.Defs)
        {
            var item = Bows.Made.FirstOrDefault(m => m.name == d.Id);
            if (item == null) continue;
            // The model gives the crafting tab: a staff of the rarity first (the bow is built from one), then any weapon.
            RecipeData model = null;
            for (int pass = 0; pass < 2 && model == null; pass++)
                for (int i = 0; i < all.Count; i++)
                {
                    var r = all[i];
                    var res = r?.resultItem;
                    if (res == null || !res.IsWeapon || res.rarity != d.Rarity || res.upgradeLevel != 0) continue;
                    if (res.name != null && res.name.StartsWith("FSB_")) continue;
                    if (pass == 0 && (res.subTypes == null || !res.subTypes.Contains(ItemSubType.Staff))) continue;
                    model = r; break;
                }
            if (model == null) { Plugin.L.Warning($"{d.Id}: no vanilla {d.Rarity} weapon recipe to copy; not craftable."); continue; }

            var rec = ScriptableObject.CreateInstance<RecipeData>();
            rec.name = d.Id + "_Recipe";
            rec.hideFlags = HideFlags.DontUnloadUnusedAsset;
            rec.resultItem = item;
            rec.resultQuantity = 1;
            rec.ingredients = new Il2CppSystem.Collections.Generic.List<RecipeIngredient>();
            foreach (var (mat, qty) in Materials(all, d))
            {
                var ing = new RecipeIngredient();
                ing.item = mat;
                ing.quantity = qty;
                rec.ingredients.Add(ing);
            }
            // Vanilla weapon recipes ask for no gold at all, so "like the dearest weapon" is its price.
            rec.goldCost = d.TopPrice ? Math.Max(Gold(all, d, model.goldCost), item.idealPrice) : Gold(all, d, model.goldCost);
            rec.category = model.category;
            rec.subCategory = model.subCategory;
            rec.unlockedByDefault = true;
            rec.excludeFromRandomDrop = true;
            rec.localizedName = item.localizedName;
            rec.localizedDescription = item.localizedDescription;
            Made.Add(rec);
            var list = new List<string>();
            for (int k = 0; k < rec.ingredients.Count; k++) list.Add($"{rec.ingredients[k].quantity}x {rec.ingredients[k].item.GetDisplayName()} [{rec.ingredients[k].item.name}]");
            Plugin.L.Msg($"Recipe for {d.Id}: gold {rec.goldCost}, {rec.ingredients.Count} material(s): {string.Join(", ", list)}.");
        }
    }

    static bool VanillaWeaponRecipe(RecipeData r) =>
        r?.resultItem != null && r.resultItem.IsWeapon && (r.resultItem.name == null || !r.resultItem.name.StartsWith("FSB_"));

    static bool IsMaterial(ItemData i) => i != null && i.itemType == ItemType.Other && !i.IsWeapon && !i.IsArmor && !i.IsFurniture;

    // The first `d.Ingredients` different materials, walking the rarities of vanilla weapon recipes:
    // the bow's own rarity first and then lower ones (the top-priced bow starts from the highest
    // rarity instead); inside a rarity the dearest material first. The quantity is the average the
    // game asks for that material at that rarity.
    static List<(ItemData, int)> Materials(Il2CppSystem.Collections.Generic.List<RecipeData> all, Bows.Def d)
    {
        var order = new List<int>();
        int top = (int)ItemRarity.Blasphemous, own = (int)d.Rarity;
        for (int r = d.TopPrice ? top : own; r >= 0; r--) order.Add(r);
        for (int r = own + 1; r <= top; r++) if (!order.Contains(r)) order.Add(r);

        var picked = new List<(ItemData, int)>();
        var seen = new HashSet<string>();
        foreach (int rarity in order)
        {
            var uses = new Dictionary<string, (ItemData item, int sum, int n)>();
            for (int i = 0; i < all.Count; i++)
            {
                var r = all[i];
                if (!VanillaWeaponRecipe(r) || (int)r.resultItem.rarity != rarity || r.ingredients == null) continue;
                for (int k = 0; k < r.ingredients.Count; k++)
                {
                    var ing = r.ingredients[k];
                    if (ing == null || !IsMaterial(ing.item) || ing.quantity <= 0) continue;
                    uses.TryGetValue(ing.item.name, out var u);
                    uses[ing.item.name] = (ing.item, u.sum + ing.quantity, u.n + 1);
                }
            }
            foreach (var u in uses.Values.OrderByDescending(u => u.item.idealPrice).ThenBy(u => u.item.name, StringComparer.Ordinal))
            {
                if (picked.Count >= d.Ingredients) return picked;
                if (!seen.Add(u.item.name)) continue;
                picked.Add((u.item, Math.Max(1, Mathf.RoundToInt((float)u.sum / u.n)) * d.QuantityMul));
            }
        }
        if (picked.Count < d.Ingredients) Plugin.L.Warning($"{d.Id}: only {picked.Count} of {d.Ingredients} materials found in vanilla weapon recipes.");
        return picked;
    }

    // Gold like vanilla weapons of the rarity (the median recipe); the top-priced bow pays the dearest recipe's.
    static int Gold(Il2CppSystem.Collections.Generic.List<RecipeData> all, Bows.Def d, int fallback)
    {
        var costs = new List<int>();
        for (int i = 0; i < all.Count; i++)
        {
            var r = all[i];
            if (!VanillaWeaponRecipe(r) || r.goldCost <= 0) continue;
            if (d.TopPrice || r.resultItem.rarity == d.Rarity && r.resultItem.upgradeLevel == 0) costs.Add(r.goldCost);
        }
        if (costs.Count == 0) return fallback;
        costs.Sort();
        return d.TopPrice ? costs[costs.Count - 1] : costs[costs.Count / 2];
    }
}

[HarmonyPatch(typeof(CraftingManager), nameof(CraftingManager.Awake))]
internal static class RecipesAwakePatch
{
    static void Postfix(CraftingManager __instance)
    {
        try { BowRecipes.Ensure(__instance); } catch (Exception e) { Plugin.L.Error("Bow recipes: " + e.Message); }
    }
}

[HarmonyPatch(typeof(CraftingManager), nameof(CraftingManager.RestoreData))]
internal static class RecipesRestorePatch
{
    static void Postfix(CraftingManager __instance)
    {
        try { BowRecipes.Ensure(__instance); } catch (Exception e) { Plugin.L.Error("Bow recipes: " + e.Message); }
    }
}
