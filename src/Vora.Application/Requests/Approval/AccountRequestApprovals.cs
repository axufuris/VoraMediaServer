using Vora.Domain.Enums;

namespace Vora.Application.Requests.Approval;

public static class AccountRequestApprovals
{
    public static AccountRequestApproval Resolve(AccountRequestApproval? requested, bool legacyAutoApprove, AccountRequestApproval current)
    {
        if (requested is AccountRequestApproval chosen && Enum.IsDefined(chosen)) return chosen;
        if (legacyAutoApprove) return AccountRequestApproval.Automatic;
        return current == AccountRequestApproval.Automatic ? AccountRequestApproval.ServerDefault : current;
    }
}
