using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace FellSellBows;

// Mad: a bow has a price in the hand. Every bow slows the hero (more while the string is drawn),
// the Heavy Bow lowers max health, the Swift Bow makes hits hurt more. Each effect is read from what
// is in the hand at that moment, so it ends with the unequip and nothing is stored in the save.
internal static class BowDebuffs
{
    internal const float MoveCut = 0.10f, DrawMoveCut = 0.50f;

    internal static float MoveFactor(Bows.Def d) => d == null ? 1f : (1f - MoveCut) * (BowDraw.Drawing ? 1f - DrawMoveCut : 1f);

    // Max health the mod last wrote; anything else in the field means the game recalculated it.
    static float _cutTo = -1f;

    // The game does not always recalculate stats when the hands change: ask for it when the cut in
    // force does not match the bow in the hand.
    internal static void Tick()
    {
        var ps = PlayerStats.Instance;
        if (ps == null) return;
        bool want = (Bows.Equipped?.HealthCut ?? 0f) > 0f;
        bool has = _cutTo > 0f && Mathf.Abs(ps._maxHealth - _cutTo) < 0.01f;
        if (want != has) ps.RecalculateAllStats();
    }

    // Runs on the freshly recalculated (uncut) max health. Current health is only capped, never
    // scaled: swapping the bow in and out can lose the health above the cap but cannot gain any.
    internal static void AfterRecalculate(PlayerStats ps)
    {
        float cut = Bows.Equipped?.HealthCut ?? 0f;
        if (cut <= 0f) { _cutTo = -1f; return; }
        float max = Mathf.Max(1f, Mathf.Round(ps._maxHealth * (1f - cut)));
        ps._maxHealth = max;
        _cutTo = max;
        if (ps._currentHealth > max) ps._currentHealth = max;
        try { ps.OnHealthChanged?.Invoke(ps._currentHealth, max); } catch { }
    }
}

[HarmonyPatch(typeof(PlayerStats), nameof(PlayerStats.RecalculateAllStats))]
internal static class BowMaxHealthPatch
{
    static int _depth; // the method re-enters itself; only the outermost call has the final value
    static void Prefix() => _depth++;
    static void Postfix(PlayerStats __instance)
    {
        if (--_depth != 0) return;
        try { BowDebuffs.AfterRecalculate(__instance); } catch (Exception e) { Plugin.L.Warning("Bow max health: " + e.Message); }
    }
}

[HarmonyPatch(typeof(FirstPersonController), "CurrentSpeed", MethodType.Getter)]
internal static class BowMoveSpeedPatch
{
    static void Postfix(ref float __result) => __result *= BowDebuffs.MoveFactor(Bows.Equipped);
}

[HarmonyPatch]
internal static class BowDamageTakenPatch
{
    static IEnumerable<MethodBase> TargetMethods()
    {
        foreach (var m in typeof(PlayerStats).GetMethods(BindingFlags.Public | BindingFlags.Instance))
            if (m.Name == nameof(PlayerStats.TakeDamage) || m.Name == nameof(PlayerStats.TakeBombDamage)) yield return m;
    }

    static int _depth; // the overloads call one another; only the outermost blow is raised
    static void Prefix(ref float amount)
    {
        if (_depth++ != 0) return;
        float more = Bows.Equipped?.DamageTaken ?? 0f;
        if (more > 0f && amount > 0f) amount *= 1f + more;
    }
    static void Finalizer() => _depth = Math.Max(0, _depth - 1);
}

// The Heavy Bow's slow: the enemy's animator (its moves and attacks; Emerald AI walks by root
// motion) and its NavMeshAgent run slower until the timer ends. A new hit only restarts the timer.
internal static class ArrowSlow
{
    sealed class Entry
    {
        public Il2CppEmeraldAI.EmeraldHealth Health;
        public Animator Anim;
        public UnityEngine.AI.NavMeshAgent Agent;
        public float Factor, Until, AnimBase, AnimSet, AgentBase, AgentSet;
    }

    static readonly Dictionary<IntPtr, Entry> Active = new();
    static readonly List<IntPtr> Done = new();

    internal static void Apply(Il2CppEmeraldAI.EmeraldHealth health, float share, float seconds)
    {
        if (health == null || health.CurrentHealth <= 0) return;
        if (Active.TryGetValue(health.Pointer, out var e)) { e.Until = Time.time + seconds; return; }
        var sys = health.GetComponent<Il2CppEmeraldAI.EmeraldSystem>();
        if (sys == null) return;
        e = new Entry { Health = health, Anim = sys.AIAnimator, Agent = sys.m_NavMeshAgent, Factor = 1f - share, Until = Time.time + seconds };
        if (e.Anim != null) { e.AnimBase = e.Anim.speed; e.AnimSet = e.AnimBase * e.Factor; e.Anim.speed = e.AnimSet; }
        if (e.Agent != null) { e.AgentBase = e.Agent.speed; e.AgentSet = e.AgentBase * e.Factor; e.Agent.speed = e.AgentSet; }
        Active[health.Pointer] = e;
    }

    internal static void Tick()
    {
        if (Active.Count == 0) return;
        foreach (var kv in Active)
        {
            var e = kv.Value;
            if (e.Health == null) { Done.Add(kv.Key); continue; } // destroyed with its scene
            bool end = Time.time >= e.Until || e.Health.CurrentHealth <= 0;
            // A speed that is no longer ours was set by the game (a new state): slow that one instead,
            // and at the end give back the game's value, not a stale one.
            if (e.Anim != null)
            {
                if (Mathf.Abs(e.Anim.speed - e.AnimSet) > 0.001f) { e.AnimBase = e.Anim.speed; e.AnimSet = e.AnimBase * e.Factor; }
                e.Anim.speed = end ? e.AnimBase : e.AnimSet;
            }
            if (e.Agent != null)
            {
                if (Mathf.Abs(e.Agent.speed - e.AgentSet) > 0.001f) { e.AgentBase = e.Agent.speed; e.AgentSet = e.AgentBase * e.Factor; }
                e.Agent.speed = end ? e.AgentBase : e.AgentSet;
            }
            if (end)
            {
                Done.Add(kv.Key);
            }
        }
        foreach (var k in Done) Active.Remove(k);
        Done.Clear();
    }
}
