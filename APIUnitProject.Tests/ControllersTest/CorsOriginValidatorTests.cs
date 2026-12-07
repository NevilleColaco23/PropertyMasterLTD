using PropertyMaster.Infrastructure.CORS;
using Xunit;

namespace APIUnitProject.Tests.ControllersTest
{
    public class CorsOriginValidatorTests
    {
        private const string Prefix = "mango-hill-0174c7e10";
        private const string MainOrigin = "https://mango-hill-0174c7e10.4.azurestaticapps.net";

        private static CorsOriginValidator WithPreviews() =>
            new(new[] { "http://localhost:4200", MainOrigin }, Prefix);

        [Theory]
        [InlineData(MainOrigin)]
        [InlineData(MainOrigin + "/")]
        [InlineData("HTTPS://MANGO-HILL-0174C7E10.4.AZURESTATICAPPS.NET")]
        [InlineData("http://localhost:4200")]
        public void Allows_exact_configured_origins(string origin) =>
            Assert.True(WithPreviews().IsAllowed(origin));

        [Theory]
        [InlineData("https://mango-hill-0174c7e10-12.westeurope.4.azurestaticapps.net")]
        [InlineData("https://mango-hill-0174c7e10-7.centralus.azurestaticapps.net")]
        [InlineData("https://MANGO-HILL-0174C7E10-12.westeurope.4.azurestaticapps.net")]
        public void Allows_preview_hosts_of_our_app(string origin) =>
            Assert.True(WithPreviews().IsAllowed(origin));

        [Theory]
        [InlineData("https://other-app-0123456789-12.westeurope.4.azurestaticapps.net")]
        [InlineData("https://other-app-0123456789.4.azurestaticapps.net")]
        [InlineData("https://xmango-hill-0174c7e10-12.westeurope.4.azurestaticapps.net")]
        [InlineData("https://mango-hill-0174c7e10-abc.westeurope.4.azurestaticapps.net")]
        [InlineData("https://mango-hill-0174c7e10-.westeurope.4.azurestaticapps.net")]
        [InlineData("https://mango-hill-0174c7e10.westeurope.4.azurestaticapps.net")]
        public void Rejects_other_app_names(string origin) =>
            Assert.False(WithPreviews().IsAllowed(origin));

        [Theory]
        [InlineData("http://mango-hill-0174c7e10-12.westeurope.4.azurestaticapps.net")]
        [InlineData("http://mango-hill-0174c7e10.4.azurestaticapps.net")]
        public void Rejects_http(string origin) =>
            Assert.False(WithPreviews().IsAllowed(origin));

        [Theory]
        [InlineData("https://evil-azurestaticapps.net")]
        [InlineData("https://mango-hill-0174c7e10-12.westeurope.4.evil-azurestaticapps.net")]
        [InlineData("https://mango-hill-0174c7e10-12.westeurope.4.azurestaticapps.net.evil.com")]
        [InlineData("https://mango-hill-0174c7e10-12.westeurope.4.azurestaticapps.net@evil.com")]
        [InlineData("https://evil.com/.mango-hill-0174c7e10-12.westeurope.4.azurestaticapps.net")]
        [InlineData("https://mango-hill-0174c7e10-12.westeurope.4.azurestaticapps.net:8443")]
        [InlineData("https://mango-hill-0174c7e10-12.westeurope.4.azurestaticapps.net/path")]
        [InlineData("https://azurestaticapps.net")]
        [InlineData("https://evil.azurestaticapps.net")]
        public void Rejects_lookalike_and_malformed_origins(string origin) =>
            Assert.False(WithPreviews().IsAllowed(origin));

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("null")]
        [InlineData("*")]
        public void Rejects_empty_or_junk_origins(string? origin) =>
            Assert.False(WithPreviews().IsAllowed(origin));

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("  ")]
        [InlineData("mango.*")]
        [InlineData("-bad")]
        public void Previews_are_disabled_without_a_valid_prefix(string? prefix)
        {
            var validator = new CorsOriginValidator(new[] { MainOrigin }, prefix);

            Assert.True(validator.IsAllowed(MainOrigin));
            Assert.False(validator.IsAllowed("https://mango-hill-0174c7e10-12.westeurope.4.azurestaticapps.net"));
        }
    }
}
