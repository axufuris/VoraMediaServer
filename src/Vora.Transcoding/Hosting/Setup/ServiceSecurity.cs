using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Vora.Transcoding.Hosting.Setup;

internal static class ServiceSecurity
{
    public const string LocalSystemSid = "S-1-5-18";
    public const string AdministratorsSid = "S-1-5-32-544";
    public const string UsersSid = "S-1-5-32-545";
    public const int AlreadyRunning = 1056;
    public const int DoesNotExist = 1060;

    private const string ServiceDefaults = "(A;;CCLCSWRPWPDTLOCRRC;;;SY)(A;;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;BA)(A;;CCLCSWLOCRRC;;;IU)(A;;CCLCSWLOCRRC;;;SU)";
    private const string ServiceAudit = "S:(AU;FA;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;WD)";

    public static string VirtualAccount(string serviceName) => $@"NT SERVICE\{serviceName}";

    public static string ServiceSid(string serviceName)
    {
        var hash = SHA1.HashData(Encoding.Unicode.GetBytes(serviceName.ToUpperInvariant()));
        var parts = Enumerable.Range(0, 5).Select(i => BinaryPrimitives.ReadUInt32LittleEndian(hash.AsSpan(i * 4)).ToString(CultureInfo.InvariantCulture));
        return "S-1-5-80-" + string.Join('-', parts);
    }

    public static string StartableBy(string sid) => $"D:{ServiceDefaults}(A;;CCLCRPLORC;;;{sid}){ServiceAudit}";

    public static string Join(string folder, string name) => folder.TrimEnd('\\', '/') + @"\" + name;
}
