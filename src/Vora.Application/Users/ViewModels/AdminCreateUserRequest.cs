namespace Vora.Application.Users.ViewModels;

public class AdminCreateUserRequest
{
    public string Email { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public bool SsoOnly { get; set; }
    public Guid? AccessTemplateId { get; set; }
}
