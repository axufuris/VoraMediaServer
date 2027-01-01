using Vora.Application.SmartLists;
using Vora.Application.SmartLists.ViewModels;

namespace Vora.Application.Recommendations.Reading;

public class ReadingRecommendationListVM
{
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public int Weight { get; set; }
    public bool IsAi { get; set; }
    public ReadingShelfKind Type { get; set; }
    public List<SmartListEntryVM> Entries { get; set; } = [];
}
