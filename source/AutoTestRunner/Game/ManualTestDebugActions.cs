using System;
using System.Collections.Generic;
using System.Linq;
using LudeonTK;
using LogSyncMod.AutoTest.Scenarios;
using RimWorld;
using Verse;

namespace LogSyncMod.AutoTest
{
    internal static class ManualTestDebugActions
    {
        private static ManualTestCatalog catalog;
        internal static ManualTestCatalog Catalog => catalog ??= new ManualTestCatalog(Find.CurrentMap);

        [DebugAction("LogSyncMod", "群战工作台", allowedGameStates = AllowedGameStates.PlayingOnMap)]
        internal static void OpenArenaWorkbench()
        {
            try { Find.WindowStack.Add(new Dialog_ArenaWorkbench(ArenaWorkbenchStorage.Load())); }
            catch (Exception ex) { Messages.Message("群战工作台打开失败：" + ex.Message, MessageTypeDefOf.RejectInput, false); }
        }

        [DebugAction("LogSyncMod", "自动测试", allowedGameStates = AllowedGameStates.PlayingOnMap)]
        internal static void OpenTests()
        {
            void Open(ManualProjectContext project) { Catalog.RefreshInstances(ManualTestService.SourceMap ?? Find.CurrentMap); Find.WindowStack.Add(new Dialog_ManualAutoTests(Catalog, project)); }
            ManualProjectContext context;
            try { context = ManualProjectBinding.Resolve(); }
            catch (Exception ex) { Find.WindowStack.Add(new Dialog_BindTestProject(Open, ex.Message)); return; }
            try { Open(context); }
            catch (Exception ex) { Messages.Message("自动测试窗口打开失败：" + ex.Message, MessageTypeDefOf.RejectInput, false); }
        }
        [DebugAction("LogSyncMod", "导出角色", allowedGameStates = AllowedGameStates.PlayingOnMap)]
        internal static void CaptureSelectedPawn()
        {
            try { EnsureExportAllowed(); Find.WindowStack.Add(new Dialog_CharacterLibrary(CharacterLibraryManager.Open())); }
            catch (Exception ex) { Messages.Message("角色库管理窗口打开失败：" + ex.Message, MessageTypeDefOf.RejectInput, false); }
        }

        private static void EnsureExportAllowed()
        {
            if (ManualTestService.Busy || ArenaService.Busy || GroupCombatService.Busy || CombatFightService.Busy || global::LogSyncMod.LogSyncMod.settings is { testSessionActive: true } settings && settings.testSessionKind != "manual")
                throw new InvalidOperationException("已有测试会话正在运行，请在结束后导出角色。");
        }

        internal static List<Pawn> PawnsInRectangle(Map map, CellRect rect) => map == null ? new List<Pawn>() : map.mapPawns.AllPawnsSpawned
            .Where(p => p.Spawned && p.Map == map && !p.Dead && !p.Destroyed && p.kindDef != null && rect.Contains(p.Position))
            .OrderBy(p => p.thingIDNumber).ToList();

        internal static PawnTemplateExportResult ExportRectangle(Map map, CellRect rect, ManualProjectContext project)
        {
            EnsureExportAllowed();
            if (map == null || map != Find.CurrentMap) throw new InvalidOperationException("请在当前地图框选角色。");
            var pawns = PawnsInRectangle(map, rect);
            if (pawns.Count == 0) throw new InvalidOperationException("框选区域内没有可导出的存活角色，未导出任何模板。");
            var result = new PawnTemplateExportResult();
            foreach (var pawn in pawns)
            {
                try { result.Paths.Add(TemporaryPawnData.Export(project.Root, TemporaryPawnCapture.Capture(pawn), pawn.LabelShort)); }
                catch (Exception ex) { result.Errors.Add(pawn.LabelShort + "：" + ex.Message); }
            }
            return result;
        }
        internal static string CaptureForProject(Pawn pawn, ManualProjectContext project)
        {
            if (ManualTestService.Busy) throw new InvalidOperationException("A manual test invocation is active");
            return TemporaryPawnCapture.CaptureAndSave(pawn, project.Root);
        }
    }

    internal sealed class PawnTemplateExportResult
    {
        internal readonly List<string> Paths = new List<string>();
        internal readonly List<string> Errors = new List<string>();
    }
}
