using Vora.Domain.Entities.Media;

namespace Vora.Application.Media.ViewModels;

public class ThirdPartyScoreVM
{
    public string Name { get; set; } = string.Empty;
    public decimal Value { get; set; }

    public static List<ThirdPartyScoreVM> ListOf(IEnumerable<ThirdPartyScore>? scores) =>
        scores?.Select(score => new ThirdPartyScoreVM { Name = score.Name, Value = score.Value }).ToList() ?? [];
}
