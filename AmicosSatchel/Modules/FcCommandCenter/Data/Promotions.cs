using System;
using System.Collections.Generic;
using System.Linq;

namespace AmicosSatchel.Modules.FcCommandCenter.Data;

/// <summary>Works out which members are due for promotion under the officers' rules.</summary>
public static class Promotions {
    /// <summary>The rule a member meets, if any: they hold its starting rank and have waited long enough.</summary>
    public static PromotionRule? DueFor(FcBoard board, Member member, DateTime now) {
        if (member.Rank.Length == 0) return null;

        foreach (var rule in board.PromotionRules) {
            if (rule.Deleted || rule.Days < 0 || !Same(rule.FromRank, member.Rank) || rule.ToRank.Length == 0) continue;
            if (DaysCounted(rule, member, now) >= rule.Days) return rule;
        }
        return null;
    }

    /// <summary>Days counted towards a rule: since joining (first seen) or since reaching the rank.</summary>
    public static double DaysCounted(PromotionRule rule, Member member, DateTime now) {
        var since = rule.SinceJoining ? member.FirstSeenUtc : member.RankSinceUtc ?? member.FirstSeenUtc;
        return since == default ? 0 : (now - since).TotalDays;
    }

    /// <summary>Everyone due for promotion, with the rule they meet.</summary>
    public static List<(Member Member, PromotionRule Rule)> Due(FcBoard board, DateTime now) {
        if (board.Roster is not { } roster || board.PromotionRules.All(r => r.Deleted)) return [];
        return roster.Members
            .Select(m => (Member: m, Rule: DueFor(board, m, now)))
            .Where(x => x.Rule is not null)
            .Select(x => (x.Member, x.Rule!))
            .ToList();
    }

    private static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
}
