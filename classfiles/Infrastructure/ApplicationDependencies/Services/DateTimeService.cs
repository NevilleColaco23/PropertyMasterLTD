using PropertyMaster.Application.Dependencies.Services;

namespace PropertyMaster.Infrastructure.ApplicationDependencies.Services;

internal class DateTimeService : IDateTime
{
    public DateTime Now => DateTime.Now;
}
