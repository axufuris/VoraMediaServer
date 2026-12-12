namespace Vora.Application.Media.ViewModels;

public class ScrobblingStatusVM
{
    public ScrobbleServiceStatusVM ListenBrainz { get; set; } = new();
    public ScrobbleServiceStatusVM LastFm { get; set; } = new();
}

public class ScrobbleServiceStatusVM
{
    public bool Available { get; set; }
    public bool Linked { get; set; }
    public string? Username { get; set; }

    public static ScrobbleServiceStatusVM For(bool available, string? credential, string? username)
    {
        var linked = !string.IsNullOrWhiteSpace(credential);
        return new ScrobbleServiceStatusVM { Available = available, Linked = linked, Username = linked ? username : null };
    }
}

public class LinkListenBrainzRequest
{
    public string Token { get; set; } = string.Empty;
}

public class ListenBrainzLinkVM
{
    public string Username { get; set; } = string.Empty;
}
