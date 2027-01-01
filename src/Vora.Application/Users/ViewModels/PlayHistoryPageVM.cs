namespace Vora.Application.Users.ViewModels;

public class PlayHistoryPageVM
{
    public List<UserProfileHistoryDto> Data { get; set; } = new();
    public int Total { get; set; }

    // Whether the caller may remove plays from this account's history, so a
    // client can hide the option where the server would refuse it.
    public bool CanRemove { get; set; }
}
