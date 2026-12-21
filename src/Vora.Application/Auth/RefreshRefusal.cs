using Vora.Domain.Entities.Users;

namespace Vora.Application.Auth;

public static class RefreshRefusal
{
    public const string PasswordSignInOff = "password sign-in is turned off";

    public static string? For(User? user, AuthRefreshToken token) => user switch
    {
        null => "the account no longer exists",
        { DisabledAt: not null } => "the account is turned off",
        _ when user.SecurityStamp != token.SecurityStamp => "the account's password or sessions changed since this sign-in",
        _ => null
    };
}
