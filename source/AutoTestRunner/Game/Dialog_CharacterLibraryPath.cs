using System;
using RimWorld;
using UnityEngine;
using Verse;

namespace LogSyncMod.AutoTest
{
    internal sealed class Dialog_CharacterLibraryPath : Window
    {
        private string value;
        private readonly Action applied;
        internal Dialog_CharacterLibraryPath(string current, Action applied) { value = current; this.applied = applied; doCloseX = true; closeOnAccept = false; absorbInputAroundWindow = true; forcePause = true; }
        public override Vector2 InitialSize => new(Math.Min(900, UI.screenWidth - 24), 180);
        public override void DoWindowContents(Rect rect)
        {
            Widgets.Label(new Rect(0, 0, rect.width, 28), "选择当前项目角色库目录");
            Widgets.Label(new Rect(0, 32, rect.width, 24), "程序将在该目录读取固定文件名 LogSyncMod.CharacterLibrary.xml。路径设置只属于当前项目。");
            value = Widgets.TextField(new Rect(0, 64, rect.width, 30), value ?? string.Empty);
            if (Widgets.ButtonText(new Rect(rect.width - 290, 112, 135, 30), "取消")) Close();
            if (Widgets.ButtonText(new Rect(rect.width - 145, 112, 135, 30), "应用"))
            {
                try { CharacterLibraryManager.SelectDirectory(value); Close(); applied?.Invoke(); }
                catch (Exception ex) { Messages.Message("角色库目录不可用：" + ex.Message, MessageTypeDefOf.RejectInput, false); }
            }
        }
    }
}
