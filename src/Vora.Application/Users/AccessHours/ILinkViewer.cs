namespace Vora.Application.Users.AccessHours;

// A signed link works without a sign-in, so it carries the profile it was made for and stops with that profile's hours.
public interface ILinkViewer
{
    Guid? ProfileId { get; }
    bool Admits(Guid profileId);
}
