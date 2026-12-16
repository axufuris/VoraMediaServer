using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace Vora.Updater;

internal static class SecureFolder
{
    public static void Create(string path, bool secure)
    {
        if (secure && OperatingSystem.IsWindows())
        {
            CreateForSystemAndAdministrators(path);
            return;
        }
        Directory.CreateDirectory(path);
    }

    [SupportedOSPlatform("windows")]
    public static DirectorySecurity SystemAndAdministratorsOnly()
    {
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        foreach (var owner in (WellKnownSidType[])[WellKnownSidType.LocalSystemSid, WellKnownSidType.BuiltinAdministratorsSid])
        {
            security.AddAccessRule(new FileSystemAccessRule(
                new SecurityIdentifier(owner, null),
                FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow));
        }
        return security;
    }

    [SupportedOSPlatform("windows")]
    private static void CreateForSystemAndAdministrators(string path)
    {
        var folder = new DirectoryInfo(path);
        var security = SystemAndAdministratorsOnly();
        if (folder.Exists)
        {
            if (folder.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                throw new IOException($"{path} is a link, not a folder; the update stops here.");
            }
            folder.SetAccessControl(security);
            return;
        }
        folder.Create(security);
    }
}
