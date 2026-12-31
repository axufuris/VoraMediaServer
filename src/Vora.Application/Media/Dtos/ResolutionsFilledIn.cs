namespace Vora.Application.Media.Dtos;

public sealed record ResolutionsFilledIn(IReadOnlyDictionary<Guid, string> Labelled, int Corrected, int Unmeasured, IReadOnlyCollection<Guid> LibrariesToRedraw);
