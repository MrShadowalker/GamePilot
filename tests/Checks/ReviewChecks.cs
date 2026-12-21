using GamePilot.Core.Marketplace;

internal static class ReviewChecks
{
    public static void Run(string root,MarketRelease old,MarketRelease next,MarketRelease conflict,MarketRelease other,Action<bool,string> check)
    {
        var board=new ReviewBoard(root);
        void Act(MarketRelease r,params ReviewAction[] actions)
        {
            foreach(var action in actions)board.Decide(r,action,"fixture");
        }
        bool Denied(MarketRelease r,ReviewAction action)
        {
            try{Act(r,action);return false;}
            catch(InvalidDataException){return true;}
        }
        check(!board.Status(old).Allowed && Denied(old,ReviewAction.Approve),"Reject skipped review steps");
        Act(old,ReviewAction.Apply,ReviewAction.Decline);
        check(Denied(old,ReviewAction.Submit),"Declined publisher cannot submit");
        Act(old,ReviewAction.Apply,ReviewAction.Admit,ReviewAction.Submit,ReviewAction.Reject);
        check(!board.Status(old).Allowed && Denied(old,ReviewAction.Approve),"Rejection requires resubmission");
        Act(old,ReviewAction.Submit,ReviewAction.Approve);
        check(board.Status(old).Allowed && !board.Status(next).Allowed,"Admission does not approve future versions");
        Act(next,ReviewAction.Submit,ReviewAction.Approve);
        Act(conflict,ReviewAction.Submit);
        check(Denied(conflict,ReviewAction.Approve),"Same version different content cannot be approved");
        Act(other,ReviewAction.Apply,ReviewAction.Admit,ReviewAction.Submit);
        check(Denied(other,ReviewAction.Approve),"Publisher cannot take over an existing ID");
        Act(next,ReviewAction.RevokeRelease);
        board=new(root);
        check(board.Status(old).Allowed && !board.Status(next).Allowed && Denied(next,ReviewAction.Submit),"Package revocation survives restart with earlier release available");
        Act(old,ReviewAction.RevokeKey);
        board=new(root);
        check(!board.Status(old).Allowed && Denied(next,ReviewAction.Apply) && Denied(old,ReviewAction.Admit),"Key revocation permanent across versions");
        check(board.History(old.Proof.Fingerprint).First().Action==ReviewAction.RevokeKey &&
            board.Status(other).Developer==ReviewAction.Admit,"Local audit history and independent publisher");
    }
}
