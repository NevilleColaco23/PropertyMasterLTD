using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Extensions.DependencyInjection;
using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories.Common;
using PropertyMaster.Application.Property.GetProperty;

namespace APIUnitProject.Tests.ControllersTest
{
    /// <summary>
    /// The Angular services send list queries with empty values such as <c>SearchItem=</c>. Since .NET 7, ASP.NET
    /// treats a non-nullable string on a generic base class (ListQueryModel&lt;T&gt;) as implicitly [Required], so
    /// those requests got a 400 ("The SearchItem field is required") after the .NET 10 upgrade: the property
    /// selector showed no properties. None of the list-query fields may be required.
    /// </summary>
    public class ListQueryBindingTests
    {
        private static readonly IModelMetadataProvider Metadata = new ServiceCollection()
            .AddLogging()
            .AddControllers().Services
            .BuildServiceProvider()
            .GetRequiredService<IModelMetadataProvider>();

        public static IEnumerable<object[]> ListQueries() =>
            typeof(ListQueryModel<>).Assembly.GetTypes()
                .Where(t => !t.IsAbstract && !t.IsGenericTypeDefinition && IsListQuery(t))
                .Select(t => new object[] { t });

        private static bool IsListQuery(Type? t)
        {
            for (; t != null; t = t.BaseType)
                if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(ListQueryModel<>)) return true;
            return false;
        }

        /// <summary>The fields every list query inherits (the queries' own fields, like BookingId, are theirs to decide).</summary>
        private static readonly HashSet<string> ListQueryFields = typeof(ListQueryModel<>).GetProperties().Select(p => p.Name).ToHashSet();

        [Theory]
        [MemberData(nameof(ListQueries))]
        public void NoListQueryFieldIsRequired(Type query)
        {
            var required = Metadata.GetMetadataForProperties(query)
                .Where(p => p.IsRequired && p.ModelType == typeof(string) && ListQueryFields.Contains(p.PropertyName!))
                .Select(p => p.PropertyName)
                .ToList();

            Assert.Empty(required);
        }

        [Fact]
        public void TheQueriesAreFound()
        {
            Assert.Contains(ListQueries(), q => (Type)q[0] == typeof(GetUserAccessiblePropertiesQuery));
        }

        [Fact]
        public void EmptyValuesBecomeDefaultsNotNull()
        {
            var query = new GetUserAccessiblePropertiesQuery { SearchItem = null, OrderBy = null };

            Assert.Equal(string.Empty, query.SearchItem);
            Assert.Equal("id", query.OrderBy);
        }
    }
}
