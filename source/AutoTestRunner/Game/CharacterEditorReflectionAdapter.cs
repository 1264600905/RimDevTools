using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using LogSyncMod.AutoTest.Scenarios;
using RimWorld;
using Verse;

namespace LogSyncMod.AutoTest
{
    internal sealed class CharacterEditorExport
    {
        internal string Data;
        internal string Format;
        internal List<string> RequiredMods = new List<string>();
    }

    internal sealed class CharacterEditorReflectionAdapter
    {
        private readonly Type presetPawnType;
        private readonly Type pawnToolType;
        private readonly MethodInfo savePawn;
        private readonly MethodInfo loadString;
        private readonly MethodInfo generatePawn;
        private readonly MethodInfo spawnPawn;

        private CharacterEditorReflectionAdapter(Type presetPawnType, Type pawnToolType, MethodInfo savePawn, MethodInfo loadString, MethodInfo generatePawn, MethodInfo spawnPawn)
        { this.presetPawnType = presetPawnType; this.pawnToolType = pawnToolType; this.savePawn = savePawn; this.loadString = loadString; this.generatePawn = generatePawn; this.spawnPawn = spawnPawn; }

        internal bool IsAvailable => savePawn != null && loadString != null && generatePawn != null && spawnPawn != null;

        internal static CharacterEditorReflectionAdapter TryCreate()
        {
            var preset = AccessTools.TypeByName("CharacterEditor.PresetPawn");
            var tool = AccessTools.TypeByName("CharacterEditor.PawnxTool");
            if (preset == null || tool == null) return new CharacterEditorReflectionAdapter(preset, tool, null, null, null, null);
            return new CharacterEditorReflectionAdapter(preset, tool,
                Find(preset, "SavePawn"), Find(tool, "LoadString"), Find(tool, "GeneratePawn"), Find(tool, "SpawnPawn"));
        }

        internal CharacterEditorExport Export(Pawn pawn)
        {
            if (!IsAvailable) throw new InvalidOperationException("Character Editor reflection interface is unavailable.");
            var value = savePawn.IsStatic ? savePawn.Invoke(null, new object[] { pawn }) : savePawn.Invoke(Activator.CreateInstance(presetPawnType), new object[] { pawn });
            if (!(value is string data) || string.IsNullOrWhiteSpace(data)) throw new InvalidDataException("Character Editor SavePawn returned no data.");
            return new CharacterEditorExport { Data = data, Format = presetPawnType.Assembly.GetName().Version?.ToString() ?? "unknown" };
        }

        internal Pawn Spawn(CharacterLibraryRecord record, IntVec3 cell, Faction faction, Map map)
        {
            if (!IsAvailable) throw new InvalidOperationException("Character Editor reflection interface is unavailable.");
            var target = loadString.IsStatic ? loadString.Invoke(null, new object[] { record.CharacterEditorData }) : loadString.Invoke(Activator.CreateInstance(pawnToolType), new object[] { record.CharacterEditorData });
            var generated = generatePawn.IsStatic ? generatePawn.Invoke(null, new[] { target }) : generatePawn.Invoke(Activator.CreateInstance(pawnToolType), new[] { target });
            var args = spawnPawn.GetParameters().Length == 3 ? new object[] { generated, cell, map } : new object[] { generated };
            var pawn = spawnPawn.IsStatic ? spawnPawn.Invoke(null, args) : spawnPawn.Invoke(Activator.CreateInstance(pawnToolType), args);
            if (!(pawn is Pawn result)) throw new InvalidOperationException("Character Editor SpawnPawn returned no Pawn.");
            result.SetFaction(faction);
            if (result.Position != cell && cell.InBounds(map)) GenSpawn.Spawn(result, cell, map, WipeMode.Vanish);
            return result;
        }

        private static MethodInfo Find(Type type, string name) => type?.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance).FirstOrDefault(method => method.Name == name);
    }
}
