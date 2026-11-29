using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using MongoDB.Bson;
using MongoDB.Driver;
using System.Text.RegularExpressions;

namespace MyWarehouse.WebApi.API.V1
{
    [Authorize]
    [ApiController]
    [ApiVersion("1.0")]
    [Route("api/v{v:apiversion}/Guests")]
    public class GuestsController : ControllerBase
    {
        // Same collection the Room Planner and dashboard queries join against (names are case-sensitive in Mongo)
        private const string GuestsCollection = "Guests";

        private readonly IMongoDatabase _db;

        public GuestsController(IMongoDatabase db) => _db = db;

        public class QuickGuestRequest
        {
            public string FirstName { get; set; } = string.Empty;
            public string? LastName { get; set; }
            public string? PhoneNumber { get; set; }
        }

        /// <summary>
        /// Create a guest with just a name (and optionally a phone number), for quick bookings.
        /// Staff complete the rest of the details later.
        /// </summary>
        [HttpPost("quick")]
        public async Task<IActionResult> CreateQuick([FromBody] QuickGuestRequest request)
        {
            if (request == null || string.IsNullOrWhiteSpace(request.FirstName))
                return BadRequest(new { success = false, message = "Guest name is required" });

            var collection = _db.GetCollection<BsonDocument>(GuestsCollection);

            // Next guestId = highest existing + 1
            var last = await collection.Find(Builders<BsonDocument>.Filter.Exists("guestId"))
                .Sort(Builders<BsonDocument>.Sort.Descending("guestId"))
                .Limit(1)
                .FirstOrDefaultAsync();
            var guestId = (last == null ? 0 : GetLong(last, "guestId")) + 1;

            var now = DateTime.UtcNow;
            var doc = new BsonDocument
            {
                { "guestId", guestId },
                { "firstName", request.FirstName.Trim() },
                { "lastName", (request.LastName ?? string.Empty).Trim() },
                { "email", string.Empty },
                { "phoneNumber", (request.PhoneNumber ?? string.Empty).Trim() },
                { "createdDate", now },
                { "lastModified", now },
                { "isActive", true },
                { "needsDetails", true }
            };
            await collection.InsertOneAsync(doc);

            return Ok(new
            {
                guestId,
                firstName = GetString(doc, "firstName"),
                lastName = GetString(doc, "lastName"),
                email = string.Empty,
                phoneNumber = GetString(doc, "phoneNumber"),
                nationality = GetString(doc, "nationality"),
                address     = GetString(doc, "address"),
                placeOfBirth = GetString(doc, "placeOfBirth"),
                dateOfBirth = GetDate(doc, "dateOfBirth")
            });
        }

        /// <summary>
        /// Search guests by name, email or phone number (case-insensitive)
        /// </summary>
        [HttpGet("search")]
        public async Task<IActionResult> Search([FromQuery] string q, [FromQuery] int limit = 20)
        {
            if (string.IsNullOrWhiteSpace(q) || q.Trim().Length < 2)
                return Ok(new List<object>());

            try
            {
                var collection = _db.GetCollection<BsonDocument>(GuestsCollection);
                var pattern = new BsonRegularExpression(Regex.Escape(q.Trim()), "i");

                var filter = Builders<BsonDocument>.Filter.Or(
                    Builders<BsonDocument>.Filter.Regex("firstName", pattern),
                    Builders<BsonDocument>.Filter.Regex("lastName", pattern),
                    Builders<BsonDocument>.Filter.Regex("email", pattern),
                    Builders<BsonDocument>.Filter.Regex("phoneNumber", pattern)
                );

                var docs = await collection.Find(filter).Limit(limit).ToListAsync();

                var results = docs.Select(d => new
                {
                    guestId     = GetLong(d, "guestId"),
                    firstName   = GetString(d, "firstName"),
                    lastName    = GetString(d, "lastName"),
                    email       = GetString(d, "email"),
                    phoneNumber = GetString(d, "phoneNumber"),
                    nationality = GetString(d, "nationality"),
                    address     = GetString(d, "address"),
                    placeOfBirth = GetString(d, "placeOfBirth"),
                    dateOfBirth = GetDate(d, "dateOfBirth")
                }).ToList();

                return Ok(results);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"GuestsController.Search error: {ex.Message}");
                return StatusCode(500, new { error = ex.Message });
            }
        }

        /// <summary>
        /// Get a single guest by guestId
        /// </summary>
        [HttpGet("{guestId}")]
        public async Task<IActionResult> GetById(long guestId)
        {
            var collection = _db.GetCollection<BsonDocument>(GuestsCollection);
            // guestId may be stored as Int32, Int64 or Double - query handles all
            var filter = Builders<BsonDocument>.Filter.Eq("guestId", BsonValue.Create(guestId));
            var doc = await collection.Find(filter).FirstOrDefaultAsync();

            if (doc == null) return NotFound();

            return Ok(new
            {
                guestId     = GetLong(doc, "guestId"),
                firstName   = GetString(doc, "firstName"),
                lastName    = GetString(doc, "lastName"),
                email       = GetString(doc, "email"),
                phoneNumber = GetString(doc, "phoneNumber")
            });
        }

        // --- helpers ---
        private static string GetString(BsonDocument d, string key)
            => d.Contains(key) && !d[key].IsBsonNull ? d[key].AsString : "";

        // Stored as a BSON date; returned as yyyy-MM-dd (null when missing or not a date)
        private static string? GetDate(BsonDocument d, string key)
            => d.Contains(key) && d[key].IsValidDateTime ? d[key].ToUniversalTime().ToString("yyyy-MM-dd") : null;

        private static long GetLong(BsonDocument d, string key)
        {
            if (!d.Contains(key) || d[key].IsBsonNull) return 0;
            var v = d[key];
            return v.BsonType switch
            {
                BsonType.Int32  => v.AsInt32,
                BsonType.Int64  => v.AsInt64,
                BsonType.Double => (long)v.AsDouble,
                _               => 0
            };
        }
    }
}

