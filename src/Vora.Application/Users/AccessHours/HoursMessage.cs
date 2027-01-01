using System.Globalization;

namespace Vora.Application.Users.AccessHours;

public static class HoursMessage
{
    public const string Title = "Outside this profile's allowed hours";

    public static string For(string profileName, DateTime? opensAt, DateTime localNow)
    {
        if (opensAt is not { } opens) return $"{profileName} can't use Vora right now.";

        var day = (opens.Date - localNow.Date).Days switch
        {
            0 => "today",
            1 => "tomorrow",
            7 => "next " + opens.ToString("dddd", CultureInfo.InvariantCulture),
            _ => "on " + opens.ToString("dddd", CultureInfo.InvariantCulture)
        };
        return string.Create(CultureInfo.InvariantCulture, $"{profileName} can use Vora again {day} at {opens:h:mm tt}.");
    }
}
