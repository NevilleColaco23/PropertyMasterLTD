using MongoDB.Bson;
using PropertyMaster.Application.Common.Dependencies.DataAccess;
using System.Data;

namespace PropertyMaster.Application.Common.MenuPermissions
{
    /// <summary>
    /// Mongo pipeline for the Menu Access Management list: filters by user and menu in the database, and
    /// skips rows whose _id is not a number (for example an ObjectId from a document inserted by hand),
    /// which GetMenuPermissionDTO.Id cannot hold. Without that, one such row makes the whole list fail to load.
    /// </summary>
    internal class MenuPermissionsListQuery : INamedQuery
    {
        private readonly int? _userId;
        private readonly int? _menuId;

        public MenuPermissionsListQuery(int? userId, int? menuId)
        {
            _userId = userId;
            _menuId = menuId;
        }

        public BsonArray? BsonPipeline
        {
            get
            {
                var match = new BsonDocument("_id", new BsonDocument("$type", "number"));
                if (_userId.HasValue)
                    match.Add("UserId", _userId.Value);
                if (_menuId.HasValue)
                    match.Add("MenuID", _menuId.Value);

                return new BsonArray { new BsonDocument("$match", match) };
            }
        }

        public string QueryStr => BsonPipeline!.ToJson();

        public CommandType CommandType => CommandType.Text;

        public IReadOnlyList<NamedQueryParameter> Parameters => Array.Empty<NamedQueryParameter>();
    }
}
