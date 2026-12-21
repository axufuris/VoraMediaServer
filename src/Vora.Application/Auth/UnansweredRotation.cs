using Vora.Domain.Entities.Users;

namespace Vora.Application.Auth;

public static class UnansweredRotation
{
    public static readonly TimeSpan Window = TimeSpan.FromDays(7);

    public static bool Explains(AuthRefreshToken presented, AuthRefreshToken successor, string? deviceId, DateTime now) =>
        presented.RevokedAt is { } rotatedAt
        && now - rotatedAt <= Window
        && presented.ReplacedById == successor.Id
        && successor.FamilyId == presented.FamilyId
        && successor.RevokedAt == null
        && successor.ExpiresAt > now
        && !string.IsNullOrEmpty(deviceId)
        && presented.DeviceId == deviceId
        && successor.DeviceId == deviceId;
}
