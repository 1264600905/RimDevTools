using HarmonyLib;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace LogSyncMod.AutoTest
{
    internal static class ArenaHealthIndicators
    {
        private static readonly Mesh triangle = CreateMesh(true);
        private static readonly Mesh circle = CreateMesh(false);
        private static readonly Material[] triangleMaterials = new Material[101];
        private static readonly Material[] circleMaterials = new Material[101];

        internal static Color HealthColor(float health, bool teamA)
        {
            health = Mathf.Clamp01(health);
            if (teamA) return health >= .5f
                ? Color.Lerp(Color.yellow, Color.green, (health - .5f) * 2f)
                : Color.Lerp(Color.red, Color.yellow, health * 2f);
            return health >= .5f
                ? Color.Lerp(new Color(.62f, 0f, 1f), Color.blue, (health - .5f) * 2f)
                : Color.Lerp(Color.red, new Color(.62f, 0f, 1f), health * 2f);
        }

        internal static void Draw(Pawn pawn)
        {
            if (!CombatFightService.Busy || !CombatFightService.IsArena || !CombatFightService.Measuring
                || pawn == null || !pawn.Spawned || pawn.Map != CombatFightService.Map || pawn.Dead || pawn.Downed || pawn.Destroyed
                || CombatFightService.RosterId(pawn) == null) return;
            var team = CombatFightService.Team(pawn.Faction);
            if (team != "A" && team != "B") return;
            var teamA = team == "A";
            var health = pawn.health?.summaryHealth?.SummaryHealthPercent ?? 0f;
            var level = Mathf.RoundToInt(Mathf.Clamp01(health) * 100f);
            var materials = teamA ? triangleMaterials : circleMaterials;
            var material = materials[level] ?? (materials[level] = MaterialPool.MatFrom(
                BaseContent.WhiteTex, ShaderDatabase.Transparent, HealthColor(level / 100f, teamA)));
            var drawPos = pawn.DrawPos;
            drawPos.y = Altitudes.AltitudeFor((AltitudeLayer)39, 1f);
            drawPos.z += pawn.def.size.z + .2f + (1f - health) * (teamA ? .8f : -.8f);
            Graphics.DrawMesh(teamA ? triangle : circle, drawPos, Quaternion.identity, material, 0);
        }

        private static Mesh CreateMesh(bool isTriangle)
        {
            var vertices = new List<Vector3>();
            var triangles = new List<int>();
            if (isTriangle)
            {
                vertices.AddRange(new[] { new Vector3(0, 0, -.35f), new Vector3(-.28f, 0, .22f), new Vector3(.28f, 0, .22f) });
                triangles.AddRange(new[] { 0, 1, 2 });
            }
            else
            {
                const int segments = 24;
                vertices.Add(Vector3.zero);
                for (var i = 0; i < segments; i++)
                {
                    var angle = i * Mathf.PI * 2f / segments;
                    vertices.Add(new Vector3(Mathf.Cos(angle) * .25f, 0, Mathf.Sin(angle) * .25f));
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
