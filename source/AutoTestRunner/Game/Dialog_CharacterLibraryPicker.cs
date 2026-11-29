using System;
using System.Collections.Generic;
using System.Linq;
using LogSyncMod.AutoTest.Scenarios;
using UnityEngine;
using Verse;

namespace LogSyncMod.AutoTest
{
    internal sealed class Dialog_CharacterLibraryPicker : Window
    {
        private readonly Action<List<ArenaWorkbenchMember>> selected;
        private readonly CharacterLibraryStore store;
        private readonly List<ArenaWorkbenchMember> choices = new List<ArenaWorkbenchMember>();
        private string search = string.Empty;
        private Vector2 scroll;
        private bool groups;

        internal Dialog_CharacterLibraryPicker(Action<List<ArenaWorkbenchMember>> selected)
        { this.selected = selected; store = CharacterLibraryManager.Open(); doCloseX = true; closeOnAccept = false; absorbInputAroundWindow = true; forcePause = true; }

        public override Vector2 InitialSize => new(Math.Min(1000, UI.screenWidth - 24), Math.Min(720, UI.screenHeight - 24));

        public override void DoWindowContents(Rect rect)
        {
            var catalog = new CharacterLibraryCatalog(store.Path); catalog.Refresh();
            var result = catalog.Search(search);
            Widgets.Label(new Rect(0, 0, rect.width, 30), "从角色库选择 · 只读引用");
            search = Widgets.TextField(new Rect(0, 36, rect.width - 250, 30), search);
            if (Widgets.ButtonText(new Rect(rect.width - 240, 36, 115, 30), "单角色")) groups = false;
            if (Widgets.ButtonText(new Rect(rect.width - 120, 36, 115, 30), "战斗组")) groups = true;
            var area = new Rect(0, 78, rect.width, rect.height - 126);
            var items = groups ? result.Groups.Select(group => new PickerItem(group.Id, group.Name, group.Members.Count + " 人", true)).ToList()
                : result.Characters.Select(character => new PickerItem(character.Id, character.Name, character.DefName + " · " + character.PawnKindDefName, false)).ToList();
            var view = new Rect(0, 0, area.width - 18, Math.Max(area.height, items.Count * 44));
            Widgets.BeginScrollView(area, ref scroll, view);
            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i];
                if (Widgets.ButtonText(new Rect(8, i * 44, view.width - 16, 38), item.Name + " · " + item.Id + " · " + item.Detail))
                {
                    choices.Add(item.IsGroup
                        ? new ArenaWorkbenchMember { Name = item.Name ?? item.Id, Count = 1, CharacterLibraryGroupId = item.Id, CharacterLibraryProjectPath = store.Path, PawnXml = "<PawnTemplate id='characterGroupReference'><basePawnKind>Colonist</basePawnKind></PawnTemplate>" }
                        : new ArenaWorkbenchMember { Name = item.Name ?? item.Id, Count = 1, CharacterLibraryId = item.Id, CharacterLibraryProjectPath = store.Path, PawnXml = "<PawnTemplate id='characterReference'><basePawnKind>Colonist</basePawnKind></PawnTemplate>" });
                }
            }
            Widgets.EndScrollView();
            GUI.color = Color.gray;
            Widgets.Label(new Rect(0, rect.height - 40, rect.width - 300, 30), "已选择 " + choices.Count + " 项。战斗组作为整体引用，不能在工作台拆分。");
            GUI.color = Color.white;
            if (Widgets.ButtonText(new Rect(rect.width - 290, rect.height - 40, 135, 30), "取消")) Close();
            if (Widgets.ButtonText(new Rect(rect.width - 145, rect.height - 40, 135, 30), "添加到编队")) { selected(choices.ToList()); Close(); }
        }

        private readonly struct PickerItem
        {
            internal readonly string Id, Name, Detail; internal readonly bool IsGroup;
            internal PickerItem(string id, string name, string detail, bool isGroup) { Id = id; Name = name; Detail = detail; IsGroup = isGroup; }
        }
    }
}
