namespace Vora.Application.Books.Joining;

public interface IReadingJoiner
{
    Task<int> JoinAsync(CancellationToken cancellationToken = default);
}
