namespace Vora.Application.Media.Dtos;

public sealed record ResolutionsFilledIn(int Labelled, int Unmeasured, IReadOnlyCollection<Guid> LibrariesToRedraw);
