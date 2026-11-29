using System;

namespace LogSyncMod.AutoTest
{
    public enum CombatContinuationOutcome
    {
        SkipMember,
        Continue,
        TechnicalLoss,
        TechnicalNoResult,
        StopSharedState
    }

    public sealed class CombatContinuationDecision
    {
        public CombatContinuationOutcome Outcome { get; set; }
        public string ResponsibleTeam { get; set; }
        public string Code { get; set; }
        public string Diagnostic { get; set; }
    }

    public static class CombatContinuationPolicy
    {
        public static CombatContinuationDecision MemberFailure(string team, string code, string diagnostic)
            => new CombatContinuationDecision { Outcome = CombatContinuationOutcome.SkipMember, ResponsibleTeam = team, Code = code, Diagnostic = diagnostic };

        public static CombatContinuationDecision AfterGeneration(int leftGenerated, int rightGenerated, string leftTeam = "A", string rightTeam = "B")
        {
            if (leftGenerated > 0 && rightGenerated > 0) return new CombatContinuationDecision { Outcome = CombatContinuationOutcome.Continue };
            if (leftGenerated == 0 && rightGenerated > 0) return new CombatContinuationDecision { Outcome = CombatContinuationOutcome.TechnicalLoss, ResponsibleTeam = leftTeam, Code = "TEAM_EMPTY_AFTER_GENERATION" };
            if (rightGenerated == 0 && leftGenerated > 0) return new CombatContinuationDecision { Outcome = CombatContinuationOutcome.TechnicalLoss, ResponsibleTeam = rightTeam, Code = "TEAM_EMPTY_AFTER_GENERATION" };
            return new CombatContinuationDecision { Outcome = CombatContinuationOutcome.TechnicalNoResult, Code = "BOTH_TEAMS_EMPTY_AFTER_GENERATION" };
        }

        public static CombatContinuationDecision BattleFailure(string responsibleTeam, string code, string diagnostic, bool sharedStateBroken)
            => sharedStateBroken
                ? new CombatContinuationDecision { Outcome = CombatContinuationOutcome.StopSharedState, ResponsibleTeam = responsibleTeam, Code = code, Diagnostic = diagnostic }
                : string.IsNullOrWhiteSpace(responsibleTeam)
                    ? new CombatContinuationDecision { Outcome = CombatContinuationOutcome.TechnicalNoResult, Code = code, Diagnostic = diagnostic }
                    : new CombatContinuationDecision { Outcome = CombatContinuationOutcome.TechnicalLoss, ResponsibleTeam = responsibleTeam, Code = code, Diagnostic = diagnostic };

        public static bool CanAdvance(CombatContinuationDecision decision)
            => decision != null && decision.Outcome != CombatContinuationOutcome.StopSharedState;
    }
}
