using Microsoft.Extensions.Logging;
using Vora.Application.Analysis;
using Vora.Application.Auth;
using Vora.Application.Settings;

namespace Vora.Application.Users;

public enum AccountActionOutcome
{
    Done,
    NotFound,
    OwnAccount,
    PasswordTooShort,
    EmailOff
}

public interface IAccountAdminManager
{
    Task<AccountActionOutcome> SetDisabledAsync(Guid userId, Guid callingAccountId, bool disabled);
    Task<AccountActionOutcome> DeleteAsync(Guid userId, Guid callingAccountId);
    Task<AccountActionOutcome> SetPasswordAsync(Guid userId, string newPassword);
    Task<AccountActionOutcome> SendPasswordResetAsync(Guid userId, string requestOrigin, CancellationToken cancellationToken);
}

public sealed class AccountAdminManager(
    IUserRepository repository,
    IAuthManager authManager,
    ISystemSettingsRepository settingsRepo,
    IUserProfileImageService imageService,
    IClientNotifier notifier,
    ILogger<AccountAdminManager> logger) : IAccountAdminManager
{
    public const int MinPasswordLength = 8;

    public async Task<AccountActionOutcome> SetDisabledAsync(Guid userId, Guid callingAccountId, bool disabled)
    {
        if (userId == callingAccountId)
        {
            return AccountActionOutcome.OwnAccount;
        }

        var user = await repository.GetUserByIdAsync(userId);
        if (user is null)
        {
            return AccountActionOutcome.NotFound;
        }

        if (disabled == (user.DisabledAt is not null))
        {
            return AccountActionOutcome.Done;
        }

        user.DisabledAt = disabled ? DateTime.UtcNow : null;
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        await repository.UpdateUserAsync(user);
        if (disabled)
        {
            await repository.RevokeAuthRefreshTokensForUserAsync(userId);
        }

        await notifier.NotifyUserAccessUpdatedAsync(userId);
        logger.LogInformation("Account {UserId} turned {State} by {AdminId}", userId, disabled ? "off" : "on", callingAccountId);
        return AccountActionOutcome.Done;
    }

    public async Task<AccountActionOutcome> DeleteAsync(Guid userId, Guid callingAccountId)
    {
        if (userId == callingAccountId)
        {
            return AccountActionOutcome.OwnAccount;
        }

        var images = await repository.GetProfileImageUrlsAsync(userId);
        if (!await repository.DeleteUserAsync(userId))
        {
            return AccountActionOutcome.NotFound;
        }

        foreach (var image in images)
        {
            imageService.DeleteImage(image);
        }

        await notifier.NotifyUserAccessUpdatedAsync(userId);
        logger.LogInformation("Account {UserId} deleted by {AdminId}", userId, callingAccountId);
        return AccountActionOutcome.Done;
    }

    public async Task<AccountActionOutcome> SetPasswordAsync(Guid userId, string newPassword)
    {
        if (string.IsNullOrWhiteSpace(newPassword) || newPassword.Length < MinPasswordLength)
        {
            return AccountActionOutcome.PasswordTooShort;
        }

        var user = await repository.GetUserByIdAsync(userId);
        if (user is null)
        {
            return AccountActionOutcome.NotFound;
        }

        user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(newPassword);
        user.HasPassword = true;
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        await repository.UpdateUserAsync(user);
        await repository.RevokeAuthRefreshTokensForUserAsync(userId);
        await notifier.NotifyUserAccessUpdatedAsync(userId);
        logger.LogInformation("Password of account {UserId} set by an admin", userId);
        return AccountActionOutcome.Done;
    }

    public async Task<AccountActionOutcome> SendPasswordResetAsync(Guid userId, string requestOrigin, CancellationToken cancellationToken)
    {
        var settings = await settingsRepo.GetSettingsAsync();
        if (!settings.EmailEnabled)
        {
            return AccountActionOutcome.EmailOff;
        }

        var user = await repository.GetUserByIdAsync(userId);
        if (user is null)
        {
            return AccountActionOutcome.NotFound;
        }

        await authManager.RequestPasswordResetAsync(user.Email, requestOrigin, cancellationToken);
        return AccountActionOutcome.Done;
    }
}
