namespace PropertyMaster.Application.Services;

public interface ICounterService
{
    public Task<int> GetNextSequenceValue(string entityName);

    /// <summary>
    /// Moves the counter up to <paramref name="value"/> if it is lower, so the next value handed out is above it.
    /// Never moves a counter down.
    /// </summary>
    public Task EnsureAtLeastAsync(string entityName, int value);
}
