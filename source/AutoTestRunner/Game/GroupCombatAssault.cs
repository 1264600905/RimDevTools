using HarmonyLib;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.AI.Group;
using LogSyncMod.AutoTest.Scenarios;

namespace LogSyncMod.AutoTest
{
    internal static class ArenaHealthIndicators
    {
        private static readonly Mesh triangle = CreateMesh(true);
        private static readonly Mesh circle = CreateMesh(false);
        private static readonly Mesh innerTriangle = CreateMesh(true, .84f);
        private static readonly Mesh innerCircle = CreateMesh(false, .84f);
        private static readonly Material[] healthMaterials = new Material[101];
        private static readonly HashSet<Pawn> injuredPawns = new();
        private static Material outlineMaterial;

        internal static void Reset() => injuredPawns.Clear();

        internal static Color HealthColor(float health)
        {
            health = Mathf.Clamp01(health);
            if (health >= .8f) return Color.Lerp(new Color(.15f, 1f, .08f), new Color(.55f, 1f, .02f), (health - .8f) * 5f);
            if (health >= .6f) return Color.Lerp(new Color(1f, .92f, .02f), new Color(.15f, 1f, .08f), (health - .6f) * 5f);
            if (health >= .4f) return Color.Lerp(new Color(1f, .35f, .01f), new Color(1f, .92f, .02f), (health - .4f) * 5f);
            if (health >= .18f) return Color.Lerp(new Color(.95f, .01f, .01f), new Color(1f, .35f, .01f), (health - .18f) / .22f);
            return Color.Lerp(new Color(.05f, 0f, 0f), new Color(.95f, .01f, .01f), health / .18f);
        }

        internal static void Draw(Pawn pawn)
        {
            if (!CombatFightService.Busy || !CombatFightService.IsArena || !CombatFightService.Measuring
                || pawn == null || !pawn.Spawned || pawn.Map != CombatFightService.Map || pawn.Dead || pawn.Downed || pawn.Destroyed
                || CombatFightService.RosterId(pawn) == null) return;
            var health = pawn.health?.summaryHealth?.SummaryHealthPercent ?? 0f;
            var mode = CombatFightService.ArenaHealthIndicator;
            var wasInjured = injuredPawns.Contains(pawn);
            if (mode == ArenaHealthIndicatorPolicy.Injured && health < .9999f)
                wasInjured = injuredPawns.Add(pawn) || wasInjured;
            if (!ArenaHealthIndicatorPolicy.ShouldDisplay(mode, health, wasInjured)) return;
            var team = CombatFightService.Team(pawn.Faction);
            if (team != "A" && team != "B") return;
            var teamA = team == "A";
            var level = Mathf.RoundToInt(Mathf.Clamp01(health) * 100f);
            healthMaterials[level] ??= MaterialPool.MatFrom(BaseContent.WhiteTex, ShaderDatabase.Transparent,
                HealthColor(level / 100f));
            outlineMaterial ??= MaterialPool.MatFrom(BaseContent.WhiteTex, ShaderDatabase.Transparent, new Color(.035f, .045f, .055f, 1f));
            var drawPos = pawn.DrawPos;
            drawPos.y = Altitudes.AltitudeFor((AltitudeLayer)39, 1f);
            drawPos.z += pawn.def.size.z + .2f + (1f - health) * (teamA ? .8f : -.8f);
            Graphics.DrawMesh(teamA ? triangle : circle, drawPos, Quaternion.identity, outlineMaterial, 0);
            Graphics.DrawMesh(teamA ? innerTriangle : innerCircle, drawPos + Vector3.up * .001f, Quaternion.identity, healthMaterials[level], 0);
        }

        private static Mesh CreateMesh(bool isTriangle, float scale = 1f)
        {
            var vertices = new List<Vector3>();
            var triangles = new List<int>();
            if (isTriangle)
            {
                vertices.AddRange(new[] { new Vector3(0, 0, -.25f) * scale, new Vector3(-.21f, 0, .17f) * scale, new Vector3(.21f, 0, .17f) * scale });
                triangles.AddRange(new[] { 0, 1, 2 });
            }
            else
            {
                const int segments = 24;
                vertices.Add(Vector3.zero);
                for (var i = 0; i < segments; i++)
                {
                    var angle = i * Mathf.PI * 2f / segments;
                    vertices.Add(new Vector3(Mathf.Cos(angle) * .17f, 0, Mathf.Sin(angle) * .17f) * scale);
                    triangles.AddRange(new[] { 0, (i + 1) % segments + 1, i + 1 });
                }
            }
            var mesh = new Mesh { vertices = vertices.ToArray(), triangles = triangles.ToArray() };
            mesh.RecalculateNormals();
            return mesh;
        }
    }

    [HarmonyPatch(typeof(PawnRenderer), "RenderPawnAt")]
    internal static class ArenaHealthIndicators_PawnRenderer_Patch
    {
        private static void Postfix(Pawn ___pawn) => ArenaHealthIndicators.Draw(___pawn);
    }

    // Use the original immediate-assault graph and AssaultColony duty. Only
    // departures are removed; targeting, positioning and pawn jobs stay native.
    internal sealed class LordJob_GroupCombatAssault : LordJob_AssaultColony
    {
        public LordJob_GroupCombatAssault() : this(null) { }
        public LordJob_GroupCombatAssault(Faction faction)
            : base(faction, canKidnap: false, canTimeoutOrFlee: false, canSteal: false) { }

        public override bool AddFleeToil => false;
        public override StateGraph CreateGraph()
        {
            var graph = base.CreateGraph();
            // The native graph also has exits for diplomacy/game-ending signals.
            // A benchmark must keep fighting its opponent until its end rule fires.
            graph.transitions.RemoveAll(t => t.target is LordToil_ExitMap);
            graph.lordToils.RemoveAll(t => t is LordToil_ExitMap);
            return graph;
        }
    }

    [HarmonyPatch(typeof(LordToil), nameof(LordToil.AllowSelfTend), MethodType.Getter)]
    internal static class GroupCombat_NoSelfTend_Patch
    {
        private static void Postfix(LordToil __instance, ref bool __result)
        {
            if (CombatFightService.Busy && __instance.lord?.LordJob is LordJob_GroupCombatAssault
                && __instance.lord.Map == CombatFightService.Map) __result = false;
        }
    }

    [HarmonyPatch(typeof(PawnNameColorUtility), nameof(PawnNameColorUtility.PawnNameColorOf))]
    internal static class GroupCombat_NameColor_Patch
    {
        private static void Postfix(Pawn pawn, ref Color __result)
        {
            if (CombatFightService.Busy && CombatFightService.RosterId(pawn) != null)
                __result = GroupCombatOverlay.NameColor(pawn.Dead ? "dead" : pawn.Downed ? "downed" : "standing");
        }
    }

    // Replace only the map overlay's label call. Colonist bars and other UI
    // also call GenMapUI.DrawPawnLabel and must keep their names.
    [HarmonyPatch(typeof(PawnUIOverlay), nameof(PawnUIOverlay.DrawPawnGUIOverlay))]
    internal static class GroupCombat_MapName_Patch
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            => Transpilers.MethodReplacer(instructions,
                AccessTools.Method(typeof(GenMapUI), nameof(GenMapUI.DrawPawnLabel), new[] {
                    typeof(Pawn), typeof(Vector2), typeof(float), typeof(float),
                    typeof(Dictionary<string, string>), typeof(GameFont), typeof(bool), typeof(bool) }),
                AccessTools.Method(typeof(GroupCombat_MapName_Patch), nameof(DrawMapLabel)));

        private static void DrawMapLabel(Pawn pawn, Vector2 pos, float alpha, float truncateToWidth,
            Dictionary<string, string> truncatedLabelsCache, GameFont font, bool alwaysDrawBg, bool alignCenter)
        {
            if (CombatFightService.Busy && pawn.MapHeld == CombatFightService.Map && CombatFightService.RosterId(pawn) != null) return;
            GenMapUI.DrawPawnLabel(pawn, pos, alpha, truncateToWidth, truncatedLabelsCache, font, alwaysDrawBg, alignCenter);
        }
    }
}
