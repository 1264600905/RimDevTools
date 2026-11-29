using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace LogSyncMod.AutoTest
{
    // Combat presentation owns the screen while an arena or group-combat session is active.
    // Keep received letters intact for mod logic, but prevent combat-time notifications from
    // entering the message stack or being rendered over the fight UI.
    internal static class CombatNotificationSuppression
    {
        internal static bool Active => CombatFightService.Busy || ArenaService.Busy || GroupCombatService.Busy;

        internal static IEnumerable<MethodBase> MessageMethods()
            => typeof(Messages).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
                .Where(method => method.Name == nameof(Messages.Message));

        internal static bool AllowNotification() => !Active;
    }

    [HarmonyPatch]
    internal static class CombatNotificationMessagePatch
    {
        private static IEnumerable<MethodBase> TargetMethods() => CombatNotificationSuppression.MessageMethods();
        private static bool Prefix() => CombatNotificationSuppression.AllowNotification();
    }

    [HarmonyPatch(typeof(Messages), nameof(Messages.MessagesDoGUI))]
    internal static class CombatNotificationMessageGuiPatch
    {
        private static bool Prefix() => CombatNotificationSuppression.AllowNotification();
    }

    [HarmonyPatch(typeof(LetterStack), nameof(LetterStack.LettersOnGUI))]
    internal static class CombatNotificationLetterGuiPatch
    {
        private static bool Prefix() => CombatNotificationSuppression.AllowNotification();
    }

    [HarmonyPatch(typeof(LetterStack), nameof(LetterStack.OpenAutomaticLetters))]
    internal static class CombatNotificationAutomaticLetterPatch
    {
        private static bool Prefix() => CombatNotificationSuppression.AllowNotification();
    }
}
