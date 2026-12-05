using System.Security.Claims;
using MongoDB.Driver;
using PropertyMaster.Application.Common.PropertyAccess;

namespace PropertyMaster.WebApi.API.V1
{
    /// <summary>
    /// The properties a signed-in user may read data from, decided on the server: the active entries of their
    /// PropertyAccessList, or only the demo property for the guest demo login. Property ids sent by the client
    /// (the property selector) can only narrow this, never widen it.
    /// </summary>
    public interface IUserPropertyScope
    {
        Task<IReadOnlyList<int>> PropertyIdsAsync(ClaimsPrincipal user, int userId, CancellationToken ct);
    }

    public class MongoUserPropertyScope : IUserPropertyScope
    {
        private readonly IMongoDatabase _db;
        private readonly int _demoPropertyId;

        public MongoUserPropertyScope(IMongoDatabase db, IConfiguration configuration)
        {
            _db = db;
            _demoPropertyId = DemoGuest.DemoPropertyId(configuration);
        }

        public async Task<IReadOnlyList<int>> PropertyIdsAsync(ClaimsPrincipal user, int userId, CancellationToken ct) =>
            user.IsDemoGuest() ? new[] { _demoPropertyId } : await UserPropertyAccess.ForUserAsync(_db, userId, ct);
    }

    public static class PropertyScope
    {
        /// <summary>The requested properties the user may see, or all of theirs when none were requested.</summary>
        public static List<int> Narrow(IReadOnlyList<int> allowed, IEnumerable<int>? requested)
        {
            var asked = requested?.Distinct().ToList() ?? new List<int>();
            return asked.Count == 0 ? allowed.ToList() : asked.Where(allowed.Contains).ToList();
        }
    }
}
