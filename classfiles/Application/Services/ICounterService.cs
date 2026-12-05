namespace PropertyMaster.Application.Services;

public interface ICounterService
{
    public Task<int> GetNextSequenceValue(string entityName);
}