namespace PropertyMaster.Application.Services;

public interface ICounterService
{
    public Task<int> GetNextSequenceValue(string entityName);

    /// <summary>
    /// Moves the counter up to <paramref name="value"/> if it is lower, so the next value handed out is above it.
    /// Never moves a counter down.
    /// </summary>
    public Task EnsureAtLeastAsync(string entityName, int value);

    /// <summary>
    /// Takes <paramref name="count"/> consecutive values in one atomic step and returns the last one, so the
    /// caller owns <c>last - count + 1</c> to <c>last</c>.
    /// </summary>
    public Task<int> ReserveAsync(string entityName, int count);
}
