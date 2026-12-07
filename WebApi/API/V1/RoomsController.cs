using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using MongoDB.Bson;
using MongoDB.Driver;

namespace PropertyMaster.WebApi.API.V1
{
    [Authorize]
    [ApiController]
    [ApiVersion("1.0")]
    [Route("api/v{v:apiversion}/Rooms")]
    public class RoomsController : ControllerBase
    {
        private readonly IMongoDatabase _db;
        private readonly IUserPropertyScope _propertyScope;

        public RoomsController(IMongoDatabase db, IUserPropertyScope propertyScope)
        {
            _db = db;
            _propertyScope = propertyScope;
        }

        /// <summary>
        /// Get all active rooms for a given property. Only for a property the signed-in user has access to (the demo
        /// property for the guest login).
        /// </summary>
        [HttpGet]
        public async Task<IActionResult> GetByProperty([FromQuery] int propertyId)
        {
            // 0 means "not given"; negative ids are valid (the guest demo property is -1)
            if (propertyId == 0)
                return BadRequest("propertyId is required");

            var allowed = await _propertyScope.PropertyIdsAsync(User, this.ActingUserId(0), HttpContext.RequestAborted);
            if (!allowed.Contains(propertyId))
                return StatusCode(StatusCodes.Status403Forbidden, new { message = "You do not have access to this property." });

            var collection = _db.GetCollection<BsonDocument>("Room");

            var filter = Builders<BsonDocument>.Filter.And(
                Builders<BsonDocument>.Filter.Eq("PropertyId", propertyId),
                Builders<BsonDocument>.Filter.Ne("IsDeleted", true)
            );

            var docs = await collection.Find(filter).ToListAsync();

            var results = docs.Select(d => new
            {
                id         = d["_id"].ToString(),
                propertyId = d.Contains("PropertyId") ? d["PropertyId"].AsInt32   : 0,
                roomCode   = d.Contains("RoomCode")   ? d["RoomCode"].AsString    : "",
                roomName   = d.Contains("RoomName")   ? d["RoomName"].AsString    : "",
                active     = d.Contains("Active")     ? d["Active"].AsBoolean     : false,
                roomType   = ReadString(d, "roomType"),
                capacity   = ReadNumber(d, "capacity"),
                pricePerNight = ReadNumber(d, "pricePerNight")
            }).ToList();

            return Ok(results);
        }

        // Optional fields may be stored camelCase or PascalCase, and as int/long/double/decimal.
        private static BsonValue? Field(BsonDocument d, string name)
        {
            var pascal = char.ToUpperInvariant(name[0]) + name.Substring(1);
            if (d.TryGetValue(name, out var v) && !v.IsBsonNull) return v;
            if (d.TryGetValue(pascal, out v) && !v.IsBsonNull) return v;
            return null;
        }

        private static string? ReadString(BsonDocument d, string name)
            => Field(d, name) is { IsString: true } v ? v.AsString : null;

        private static double? ReadNumber(BsonDocument d, string name)
            => Field(d, name) is { IsNumeric: true } v ? v.ToDouble() : (double?)null;
    }
}
