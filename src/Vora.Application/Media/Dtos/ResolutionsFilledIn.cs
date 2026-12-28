namespace Vora.Application.Media.Dtos;

public sealed record ResolutionsFilledIn(IReadOnlyDictionary<Guid, string> Labelled, int Unmeasured, IReadOnlyCollection<Guid> LibrariesToRedraw);
