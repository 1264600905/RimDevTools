using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using LogSyncMod.AutoTest.Scenarios;
using RimWorld;
using UnityEngine;
using Verse;

namespace LogSyncMod.AutoTest
{
    internal sealed class Dialog_CharacterLibrary : Window
    {
        private readonly CharacterLibraryStore store;
        private readonly CharacterLibraryCatalog catalog;
        private string search = string.Empty;
        private string notice;
        private Vector2 scroll;
        private int selectedCharacter = -1;
        private int selectedGroup = -1;
        private List<Pawn> pendingPawns;
        private bool pendingGroup;
        private string pendingGroupName = "新战斗组";
        private CharacterEditorReflectionAdapter pendingAdapter;

        internal Dialog_CharacterLibrary(CharacterLibraryStore store)
        {
            this.store = store;
            catalog = new CharacterLibraryCatalog(store.Path);
            doCloseX = true;
            closeOnAccept = false;
            absorbInputAroundWindow = true;
            forcePause = true;
        }

        private Dialog_CharacterLibrary(CharacterLibraryStore store, List<Pawn> pawns, bool group, CharacterEditorReflectionAdapter adapter) : this(store)
        { pendingPawns = pawns; pendingGroup = group; pendingAdapter = adapter; }

        public override Vector2 InitialSize => new(Math.Min(1180, UI.screenWidth - 24), Math.Min(820, UI.screenHeight - 24));

        public override void DoWindowContents(Rect rect)
        {
            var status = catalog.Refresh();
            var result = catalog.Search(search);
            Widgets.Label(new Rect(0, 0, rect.width, 32), "LogSyncMod · 角色库管理");
            Widgets.Label(new Rect(0, 34, rect.width, 22), store.Path + " · " + (status.IsValid ? "有效" : status.Exists ? status.Error : "尚未初始化") + " · 角色 " + status.CharacterCount + " · 战斗组 " + status.GroupCount);
            search = Widgets.TextField(new Rect(0, 64, rect.width - 320, 30), search);
            if (Widgets.ButtonText(new Rect(rect.width - 310, 64, 150, 30), "刷新")) { catalog.Refresh(true); notice = "已重新读取角色库。"; }
            if (Widgets.ButtonText(new Rect(rect.width - 470, 64, 150, 30), "选择目录")) Find.WindowStack.Add(new Dialog_CharacterLibraryPath(Path.GetDirectoryName(store.Path), ReopenSelectedLibrary));
            if (Widgets.ButtonText(new Rect(rect.width - 150, 64, 150, 30), "复制路径")) GUIUtility.systemCopyBuffer = store.Path;
            var list = new Rect(0, 104, rect.width * .46f, rect.height - 154);
            var view = new Rect(0, 0, list.width - 18, Math.Max(list.height, (result.Characters.Count + result.Groups.Count) * 42 + 20));
            Widgets.BeginScrollView(list, ref scroll, view);
            var y = 4f;
            Widgets.Label(new Rect(8, y, view.width - 16, 24), "角色模板"); y += 28;
            for (var i = 0; i < result.Characters.Count; i++)
            {
                var item = result.Characters[i];
                if (Widgets.ButtonText(new Rect(8, y, view.width - 16, 36), item.Name + " · " + item.Id)) { selectedCharacter = store.Document.Characters.IndexOf(item); selectedGroup = -1; }
                y += 40;
            }
            Widgets.Label(new Rect(8, y, view.width - 16, 24), "战斗组"); y += 28;
            for (var i = 0; i < result.Groups.Count; i++)
            {
                var item = result.Groups[i];
                if (Widgets.ButtonText(new Rect(8, y, view.width - 16, 36), item.Name + " · " + item.Id + " · " + item.Members.Count + " 人")) { selectedGroup = store.Document.Groups.IndexOf(item); selectedCharacter = -1; }
                y += 40;
            }
            Widgets.EndScrollView();
            var detail = new Rect(rect.width * .46f + 16, 104, rect.width * .54f - 16, rect.height - 154);
            DrawDetail(detail);
            GUI.color = Color.gray;
            Widgets.Label(new Rect(0, rect.height - 38, rect.width - 390, 30), notice ?? "角色库记录只读，编辑角色请回到游戏后重新导出。");
            GUI.color = Color.white;
            if (pendingPawns != null)
            {
                if (pendingGroup) pendingGroupName = Widgets.TextField(new Rect(0, rect.height - 38, rect.width - 410, 30), pendingGroupName);
                if (Widgets.ButtonText(new Rect(rect.width - 400, rect.height - 38, 190, 30), "取消导出预览")) { pendingPawns = null; pendingAdapter = null; notice = "已取消导出。"; }
                if (Widgets.ButtonText(new Rect(rect.width - 200, rect.height - 38, 190, 30), "确认并写入角色库")) ConfirmExport();
            }
            else
            {
                if (Widgets.ButtonText(new Rect(rect.width - 380, rect.height - 38, 180, 30), "框选导出模板角色")) BeginCapture(false);
                if (Widgets.ButtonText(new Rect(rect.width - 190, rect.height - 38, 180, 30), "框选导出战斗组")) BeginCapture(true);
            }
        }

        private void DrawDetail(Rect rect)
        {
            Widgets.DrawBoxSolid(rect, new Color(.09f, .1f, .11f));
            if (selectedCharacter >= 0 && selectedCharacter < store.Document.Characters.Count)
            {
                var item = store.Document.Characters[selectedCharacter];
                Widgets.Label(new Rect(rect.x + 14, rect.y + 14, rect.width - 28, 30), item.Name ?? item.Id);
                Widgets.Label(new Rect(rect.x + 14, rect.y + 52, rect.width - 28, 26), "ID: " + item.Id);
                Widgets.Label(new Rect(rect.x + 14, rect.y + 80, rect.width - 28, 26), "UUID: " + item.Uuid);
                Widgets.Label(new Rect(rect.x + 14, rect.y + 108, rect.width - 28, 26), "DefName: " + item.DefName + " · Race: " + item.RaceDefName);
                Widgets.Label(new Rect(rect.x + 14, rect.y + 136, rect.width - 28, 26), "PawnKind: " + item.PawnKindDefName + " · Mod: " + item.SourceMod);
                Widgets.Label(new Rect(rect.x + 14, rect.y + 164, rect.width - 28, 44), "Required Mods: " + string.Join(", ", item.RequiredMods));
                if (!string.IsNullOrWhiteSpace(item.ObservedPawnXml)) { GUI.color = Color.gray; Widgets.Label(new Rect(rect.x + 14, rect.y + 210, rect.width - 28, 38), "已保存可观察角色详情：装备、服装、技能、特性等。"); GUI.color = Color.white; }
                if (Widgets.ButtonText(new Rect(rect.x + 14, rect.yMax - 44, 140, 30), "复制可读 ID")) GUIUtility.systemCopyBuffer = item.Id;
                if (Widgets.ButtonText(new Rect(rect.x + 164, rect.yMax - 44, 100, 30), "删除"))
                    Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation("确认删除角色“" + item.Name + "”？已有引用会保留并标记为缺失。", () => { store.Delete(item.Id); selectedCharacter = -1; notice = "角色记录已删除，已有引用保留为缺失状态。"; }));
            }
            else if (selectedGroup >= 0 && selectedGroup < store.Document.Groups.Count)
            {
                var group = store.Document.Groups[selectedGroup];
                Widgets.Label(new Rect(rect.x + 14, rect.y + 14, rect.width - 28, 30), group.Name ?? group.Id);
                Widgets.Label(new Rect(rect.x + 14, rect.y + 52, rect.width - 28, 26), "ID: " + group.Id + " · UUID: " + group.Uuid);
                Widgets.Label(new Rect(rect.x + 14, rect.y + 82, rect.width - 28, 26), "成员顺序");
                for (var i = 0; i < Math.Min(group.Members.Count, 12); i++) Widgets.Label(new Rect(rect.x + 28, rect.y + 110 + i * 22, rect.width - 42, 22), (i + 1) + ". " + group.Members[i].CharacterId);
                if (Widgets.ButtonText(new Rect(rect.x + 14, rect.yMax - 44, 140, 30), "复制可读 ID")) GUIUtility.systemCopyBuffer = group.Id;
                if (Widgets.ButtonText(new Rect(rect.x + 164, rect.yMax - 44, 100, 30), "删除"))
                    Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation("确认删除战斗组“" + group.Name + "”？其独立角色记录不会被删除。", () => { store.DeleteGroup(group.Id); selectedGroup = -1; notice = "战斗组记录已删除，独立角色记录未级联删除。"; }));
            }
            else { GUI.color = Color.gray; Widgets.Label(new Rect(rect.x + 14, rect.y + 14, rect.width - 28, 50), "选择角色或战斗组查看详情。"); GUI.color = Color.white; }
        }

        private void BeginCapture(bool group)
        {
            var adapter = CharacterEditorReflectionAdapter.TryCreate();
            if (!adapter.IsAvailable) { notice = adapter.Status + "，当前只能管理已有角色库。"; return; }
            var map = Find.CurrentMap;
            Find.WindowStack.TryRemove(this, false);
            Messages.Message("在地图上选择矩形区域，右键或 Esc 取消。", MessageTypeDefOf.NeutralEvent, false);
            DebugToolsGeneral.GenericRectTool(group ? "导出角色战斗组" : "导出角色模板角色", rect =>
            {
                try
                {
                    var pawns = map.mapPawns.AllPawnsSpawned.Where(p => p.Map == map && !p.Dead && rect.Contains(p.Position)).OrderBy(p => p.thingIDNumber).ToList();
                    if (pawns.Count == 0) throw new InvalidOperationException("框选区域内没有可导出的存活角色。");
                    Find.WindowStack.Add(new Dialog_CharacterLibrary(store, pawns, group, adapter));
                }
                catch (Exception ex) { Log.Error("[LogSyncMod] Character library export failed: " + ex); Find.WindowStack.Add(new Dialog_CharacterLibrary(store)); }
            }, closeOnComplete: true);
        }

        private void ConfirmExport()
        {
            try
            {
                if (pendingPawns == null || pendingAdapter == null) throw new InvalidOperationException("导出预览已失效。");
                if (pendingGroup)
                {
                    var records = CharacterLibraryCapture.ExportRecords(pendingPawns, pendingAdapter);
                    var group = store.AddGroup(pendingGroupName, records);
                    notice = "已写入战斗组 " + group.Id;
                }
                else
                {
                    var errors = new List<string>();
                    foreach (var pawn in pendingPawns)
                    {
                        try
                        {
                            var record = CharacterLibraryCapture.ExportTemplate(new[] { pawn }, store, pendingAdapter);
                        }
                        catch (Exception ex) { errors.Add(pawn.LabelShort + "：" + ex.Message); }
                    }
                    notice = "已完成 " + pendingPawns.Count + " 个角色的导出。" + (errors.Count == 0 ? "" : " 失败 " + errors.Count + " 个。" + string.Join("；", errors.Take(3)));
                }
                pendingPawns = null; pendingAdapter = null; catalog.Refresh(true);
            }
            catch (Exception ex) { notice = ex.Message; }
        }

        private void ReopenSelectedLibrary()
        {
            try { Find.WindowStack.Add(new Dialog_CharacterLibrary(CharacterLibraryManager.Open())); }
            catch (Exception ex) { notice = ex.Message; }
        }
    }
}
