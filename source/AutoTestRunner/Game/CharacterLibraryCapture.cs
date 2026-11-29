using System;
using System.Collections.Generic;
using System.Linq;
using LogSyncMod.AutoTest.Scenarios;
using Verse;

namespace LogSyncMod.AutoTest
{
    internal static class CharacterLibraryCapture
    {
        internal static List<CharacterLibraryRecord> ExportRecords(IEnumerable<Pawn> pawns, CharacterEditorReflectionAdapter adapter)
        {
            if (adapter == null || !adapter.IsAvailable) throw new InvalidOperationException(adapter?.Status ?? "CHARACTER_EDITOR_REFLECTION_MISSING");
            var records = new List<CharacterLibraryRecord>();
            foreach (var pawn in pawns ?? Enumerable.Empty<Pawn>())
            {
                var exported = adapter.Export(pawn);
                var defName = pawn.kindDef?.defName ?? pawn.def?.defName;
                if (string.IsNullOrWhiteSpace(defName)) throw new InvalidOperationException("CHARACTER_LIBRARY_PAWN_KIND_DEF_MISSING: " + pawn.LabelShort);
                var record = new CharacterLibraryRecord
                {
                    DefName = defName,
                    Name = pawn.Name?.ToStringShort ?? pawn.LabelShort,
                    RaceDefName = pawn.def?.defName,
                    PawnKindDefName = pawn.kindDef?.defName,
                    SourceMod = pawn.kindDef?.modContentPack?.PackageId ?? pawn.def?.modContentPack?.PackageId,
                    RequiredMods = exported.RequiredMods,
                    CapturedUtc = DateTime.UtcNow.ToString("O"),
                    CharacterEditorData = exported.Data,
                    ObservedPawnXml = CaptureObservedPawn(pawn)
                };
                record.Uuid = CharacterLibraryFile.NewUuid();
                record.Id = CharacterLibraryFile.ReadableId(record.DefName, record.Uuid);
                record.Fingerprint = CharacterLibraryCodec.Fingerprint(record);
                records.Add(record);
            }
            return records;
        }

        private static string CaptureObservedPawn(Pawn pawn)
        {
            try { return TemporaryPawnCapture.Capture(pawn)?.TemplateXml; }
            catch (Exception ex) { Log.Warning("[LogSyncMod] Character library observed details unavailable for " + pawn.LabelShort + ": " + ex.Message); return null; }
        }

        internal static CharacterLibraryRecord ExportTemplate(IEnumerable<Pawn> pawns, CharacterLibraryStore store, CharacterEditorReflectionAdapter adapter)
        {
            var records = ExportRecords(pawns, adapter);
            if (records.Count != 1) throw new InvalidOperationException("模板角色导出必须逐个创建角色记录。");
            return store.AddTemplate(records[0]);
        }

        internal static CharacterLibraryGroup ExportGroup(IEnumerable<Pawn> pawns, CharacterLibraryStore store, CharacterEditorReflectionAdapter adapter, string name)
        {
            var records = ExportRecords(pawns, adapter);
            if (records.Count == 0) throw new InvalidOperationException("框选区域内没有可导出的存活角色。");
            return store.AddGroup(name, records);
        }
    }
}
