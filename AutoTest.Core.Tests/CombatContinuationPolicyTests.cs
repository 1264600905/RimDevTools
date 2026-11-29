internal static class CombatContinuationPolicyTests
{
    public static void Run(Action<bool, string> check)
    {
        var member = LogSyncMod.AutoTest.CombatContinuationPolicy.MemberFailure("A", "CHARACTER_EDITOR_SPAWN_FAILED", "pawn failed");
        check(member.Outcome == LogSyncMod.AutoTest.CombatContinuationOutcome.SkipMember && member.ResponsibleTeam == "A", "member generation failure is isolated for continuation");
        check(LogSyncMod.AutoTest.CombatContinuationPolicy.AfterGeneration(3, 2).Outcome == LogSyncMod.AutoTest.CombatContinuationOutcome.Continue, "two nonempty generated teams continue combat");
        var leftEmpty = LogSyncMod.AutoTest.CombatContinuationPolicy.AfterGeneration(0, 2);
        check(leftEmpty.Outcome == LogSyncMod.AutoTest.CombatContinuationOutcome.TechnicalLoss && leftEmpty.ResponsibleTeam == "A", "empty left team becomes a technical loss");
        check(LogSyncMod.AutoTest.CombatContinuationPolicy.AfterGeneration(0, 0).Outcome == LogSyncMod.AutoTest.CombatContinuationOutcome.TechnicalNoResult, "both empty teams become a technical no-result");
        var attributable = LogSyncMod.AutoTest.CombatContinuationPolicy.BattleFailure("B", "NATIVE_GENERATION_FAILED", "right failed", false);
        check(attributable.Outcome == LogSyncMod.AutoTest.CombatContinuationOutcome.TechnicalLoss && LogSyncMod.AutoTest.CombatContinuationPolicy.CanAdvance(attributable), "attributable battle failures advance as technical losses");
        var shared = LogSyncMod.AutoTest.CombatContinuationPolicy.BattleFailure(null, "MAP_CORRUPTED", "shared map unavailable", true);
        check(shared.Outcome == LogSyncMod.AutoTest.CombatContinuationOutcome.StopSharedState && !LogSyncMod.AutoTest.CombatContinuationPolicy.CanAdvance(shared), "shared state corruption is the only stop condition");
    }
}
