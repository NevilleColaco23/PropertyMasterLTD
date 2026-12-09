using AutoMapper;
using PropertyMaster.Application;

namespace APIUnitProject.Tests.ApplicationTests
{
    /// <summary>
    /// The API builds its AutoMapper configuration from the Application assembly on the first request that needs a
    /// mapper. AutoMapper 11 can't do that on .NET 7 or later (it throws a VerificationException about MaxFloat), so
    /// this fails if the package is ever downgraded again or a profile breaks.
    /// </summary>
    public class AutoMapperConfigurationTests
    {
        [Fact]
        public void MapperConfiguration_CanBeBuiltOnThisRuntime()
        {
            var configuration = new MapperConfiguration(cfg => cfg.AddMaps(typeof(ApplicationStartup).Assembly));

            Assert.NotNull(configuration.CreateMapper());
        }
    }
}
