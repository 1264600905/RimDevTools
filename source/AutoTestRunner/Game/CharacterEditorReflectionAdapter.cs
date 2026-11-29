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
        private readonly MethodInfo savePawn;
        private readonly MethodInfo getUsedModIds;
        private readonly MethodInfo loadString;
        private readonly MethodInfo generatePawn;
        private readonly MethodInfo spawnPawn;
        private readonly FieldInfo pawnField;
        internal bool IsEnabled { get; private set; }
        internal string Status { get; private set; }
        internal bool IsAvailable => IsEnabled && savePawn != null && getUsedModIds != null && loadString != null && generatePawn != null && spawnPawn != null && pawnField != null;

        private CharacterEditorReflectionAdapter(Type preset, MethodInfo save, MethodInfo used, MethodInfo load, MethodInfo generate, MethodInfo spawn, FieldInfo pawn, bool enabled, string status)
        { presetPawnType = preset; savePawn = save; getUsedModIds = used; loadString = load; generatePawn = generate; spawnPawn = spawn; pawnField = pawn; IsEnabled = enabled; Status = status; }

        internal static CharacterEditorReflectionAdapter TryCreate()
        {
            var mod = ModLister.GetModWithIdentifier("void.charactereditor", false);
            if (mod == null) return new CharacterEditorReflectionAdapter(null, null, null, null, null, null, null, false, "CHARACTER_EDITOR_NOT_INSTALLED");
            if (!mod.Active) return new CharacterEditorReflectionAdapter(null, null, null, null, null, null, null, false, "CHARACTER_EDITOR_NOT_ENABLED");
            var preset = AccessTools.TypeByName("CharacterEditor.PresetPawn");
            var tool = AccessTools.TypeByName("CharacterEditor.PawnxTool");
            if (preset == null || tool == null) return new CharacterEditorReflectionAdapter(preset, null, null, null, null, null, null, true, "CHARACTER_EDITOR_REFLECTION_MISSING");
            var save = Find(preset, "SavePawn", typeof(Pawn), typeof(int));
            var used = Find(tool, "GetUsedModIds", typeof(Pawn));
            var load = Find(preset, "LoadString", typeof(string));
            var generate = Find(preset, "GeneratePawn", typeof(bool), typeof(bool));
            var spawn = Find(tool, "SpawnPawn", typeof(Pawn), preset, typeof(IntVec3));
            var field = AccessTools.Field(preset, "pawn");
            return new CharacterEditorReflectionAdapter(preset, save, used, load, generate, spawn, field, true, save != null && used != null && load != null && generate != null && spawn != null && field != null ? "OK" : "CHARACTER_EDITOR_REFLECTION_MISSING");
        }

        private static MethodInfo Find(Type type, string name, params Type[] parameters)
            => type?.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance).FirstOrDefault(method => method.Name == name && method.GetParameters().Select(p => p.ParameterType).SequenceEqual(parameters));

        internal CharacterEditorExport Export(Pawn pawn)
        {
            EnsureAvailable();
            if (pawn == null || pawn.Destroyed) throw new InvalidDataException("CHARACTER_EDITOR_DATA_INVALID: pawn is null or destroyed");
            var preset = Activator.CreateInstance(presetPawnType, true);
            var data = savePawn.Invoke(preset, new object[] { pawn, -1 }) as string;
            if (string.IsNullOrWhiteSpace(data)) throw new InvalidDataException("CHARACTER_EDITOR_DATA_INVALID: SavePawn returned no data");
            var mods = ParseMods(getUsedModIds.Invoke(null, new object[] { pawn }) as string);
            return new CharacterEditorExport { Data = data, Format = presetPawnType.Assembly.GetName().Version?.ToString() ?? "unknown", RequiredMods = mods };
        }

        internal Pawn Spawn(CharacterLibraryRecord record, IntVec3 cell, Faction faction, Map map)
        {
            EnsureAvailable();
            if (record == null || string.IsNullOrWhiteSpace(record.CharacterEditorData)) throw new InvalidDataException("CHARACTER_EDITOR_DATA_INVALID: empty record");
            var missing = record.RequiredMods.Where(id => !LoadedModManager.RunningModsListForReading.Any(mod => string.Equals(mod.PackageId, id, StringComparison.OrdinalIgnoreCase))).ToList();
            if (missing.Count > 0) throw new InvalidOperationException("CHARACTER_LIBRARY_REQUIRED_MOD_MISSING: " + string.Join(",", missing));
            var preset = Activator.CreateInstance(presetPawnType, true);
            using (CharacterEditorGenerationContext.Enter())
            {
                if (!(loadString.Invoke(preset, new object[] { record.CharacterEditorData }) is bool parsed) || !parsed) throw new InvalidDataException("CHARACTER_EDITOR_DATA_INVALID: LoadString returned false");
                generatePawn.Invoke(preset, new object[] { true, true });
                var pawn = pawnField.GetValue(preset) as Pawn;
                if (pawn == null) throw new InvalidOperationException("CHARACTER_EDITOR_SPAWN_FAILED: generated pawn field is null");
                pawn.SetFaction(faction);
                spawnPawn.Invoke(null, new object[] { pawn, preset, cell });
                if (!pawn.Spawned || pawn.Map != map) throw new InvalidOperationException("CHARACTER_EDITOR_SPAWN_FAILED: pawn was not spawned on target map");
                PrepareGraphics(pawn);
                Verse.Find.Selector?.ClearSelection();
                return pawn;
            }
        }

        private void EnsureAvailable()
        { if (!IsAvailable) throw new InvalidOperationException(Status + ": Character Editor reflection interface unavailable"); }

        private static List<string> ParseMods(string value)
            => string.IsNullOrWhiteSpace(value) ? new List<string>() : value.Trim('[', ']').Split(new[] { '|', ',' }, StringSplitOptions.RemoveEmptyEntries).Select(id => id.Trim()).Where(id => id.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        private static void PrepareGraphics(Pawn pawn)
        {
            if (pawn?.Drawer?.renderer == null) return;
            try { PortraitsCache.SetDirty(pawn); pawn.Drawer.renderer.EnsureGraphicsInitialized(); pawn.Drawer.renderer.SetAllGraphicsDirty(); }
            catch (Exception ex) { Log.Warning("[LogSyncMod] Character Editor graphics refresh failed: " + ex.Message); }
        }
    }

    internal static class CharacterEditorGenerationContext
    {
        [ThreadStatic] private static int depth;
        internal static bool IsActive => depth > 0;
        internal static IDisposable Enter() { depth++; return new Scope(); }
        private sealed class Scope : IDisposable
        {
            private bool disposed;
            public void Dispose() { if (disposed) return; disposed = true; if (depth > 0) depth--; }
        }
    }
}
