using MongoDB.Driver;
using MongoDB.Bson;
using PropertyMaster.Application.Common.Dependencies.DataAccess;

namespace PropertyMaster.Application.Dashboard.Queries
{
    /// <summary>Counts the active, not-deleted rooms (Room collection) of the given properties.</summary>
    internal static class ActiveRoomCount
    {
        public static async Task<int> ForPropertiesAsync(IMongoDatabase database, List<BsonValue> propertyIds, CancellationToken cancellationToken)
        {
            if (propertyIds.Count == 0)
                return 0;

            var f = Builders<BsonDocument>.Filter;
            return (int)await database.GetCollection<BsonDocument>(MongoCollections.RoomCollection).CountDocumentsAsync(
                f.And(
                    f.In("PropertyId", propertyIds),
                    f.Eq("Active", true),
                    f.Ne("IsDeleted", true)),
                cancellationToken: cancellationToken);
        }
    }

    /// <summary>
    /// Handler for GetTotalPropertiesQuery
    /// </summary>
    public class GetTotalPropertiesQueryHandler : IRequestHandler<GetTotalPropertiesQuery, KpiValueResponse>
    {
        private readonly IMongoDatabase _database;

        public GetTotalPropertiesQueryHandler(IMongoDatabase database)
        {
            _database = database;
        }

        public async Task<KpiValueResponse> Handle(GetTotalPropertiesQuery request, CancellationToken cancellationToken)
        {
            var collection = _database.GetCollection<BsonDocument>(MongoCollections.PropertyCollection);

            // Only the requested (accessible) properties: an empty list counts nothing
            var inScope = Builders<BsonDocument>.Filter.In("_id", request.PropertyIds ?? new List<int>());

            // Count total properties (not deleted)
            var totalProperties = await collection.CountDocumentsAsync(
                Builders<BsonDocument>.Filter.And(inScope, Builders<BsonDocument>.Filter.Ne("IsDeleted", true)),
                cancellationToken: cancellationToken
            );

            // Calculate trend (compare with last month)
            var lastMonthStart = DateTime.UtcNow.AddMonths(-1);
            var propertiesLastMonth = await collection.CountDocumentsAsync(
                Builders<BsonDocument>.Filter.And(
                    inScope,
                    Builders<BsonDocument>.Filter.Ne("IsDeleted", true),
                    Builders<BsonDocument>.Filter.Lt("CreatedAt", lastMonthStart)
                ),
                cancellationToken: cancellationToken
            );

            var propertiesAddedThisMonth = totalProperties - propertiesLastMonth;
            var trendPercentage = propertiesLastMonth > 0 
                ? (double)propertiesAddedThisMonth / propertiesLastMonth * 100 
                : 0;

            return new KpiValueResponse
            {
                WidgetId = "total-properties",
                Value = (int)totalProperties,
                ShowTrend = true,
                TrendValue = Math.Round(Math.Abs(trendPercentage), 1),
                TrendDirection = trendPercentage >= 0 ? "up" : "down",
                CalculatedAt = DateTime.UtcNow
            };
        }
    }

    /// <summary>
    /// Handler for GetTotalRoomsQuery
    /// </summary>
    public class GetTotalRoomsQueryHandler : IRequestHandler<GetTotalRoomsQuery, KpiValueResponse>
    {
        private readonly IMongoDatabase _database;

        public GetTotalRoomsQueryHandler(IMongoDatabase database)
        {
            _database = database;
        }

        public async Task<KpiValueResponse> Handle(GetTotalRoomsQuery request, CancellationToken cancellationToken)
        {
            var collection = _database.GetCollection<BsonDocument>(MongoCollections.PropertyCollection);

            // The requested (accessible) properties that are active: an empty list counts nothing
            var filter = Builders<BsonDocument>.Filter.And(
                Builders<BsonDocument>.Filter.In("_id", request.PropertyIds ?? new List<int>()),
                Builders<BsonDocument>.Filter.Ne("IsDeleted", true),
                Builders<BsonDocument>.Filter.Eq("Active", true)
            );

            var propertyIds = (await collection.Find(filter)
                    .Project(Builders<BsonDocument>.Projection.Include("_id"))
                    .ToListAsync(cancellationToken))
                .Select(p => p["_id"]).ToList();

            // Active rooms of those properties (rooms are stored in the Room collection)
            var totalRooms = await ActiveRoomCount.ForPropertiesAsync(_database, propertyIds, cancellationToken);

            return new KpiValueResponse
            {
                WidgetId = "total-rooms",
                Value = totalRooms,
                ShowTrend = false,
                CalculatedAt = DateTime.UtcNow
            };
        }
    }

    /// <summary>
    /// Handler for GetBookingsTodayQuery
    /// </summary>
    public class GetBookingsTodayQueryHandler : IRequestHandler<GetBookingsTodayQuery, KpiValueResponse>
    {
        private readonly IMongoDatabase _database;

        public GetBookingsTodayQueryHandler(IMongoDatabase database)
        {
            _database = database;
        }

        public async Task<KpiValueResponse> Handle(GetBookingsTodayQuery request, CancellationToken cancellationToken)
        {
            var collection = _database.GetCollection<BsonDocument>("Bookings");

            var today = DateTime.UtcNow.Date;
            var tomorrow = today.AddDays(1);

            // Build filters list conditionally
            var filtersToday = new List<FilterDefinition<BsonDocument>>
            {
                BookingWidgetFilters.MadeBetween(today, tomorrow),
                BookingWidgetFilters.NotCancelled()
            };

            var filtersYesterday = new List<FilterDefinition<BsonDocument>>
            {
                BookingWidgetFilters.MadeBetween(today.AddDays(-1), today),
                BookingWidgetFilters.NotCancelled()
            };

            // Add property filter only if property IDs are provided
            if (request.PropertyIds != null && request.PropertyIds.Any())
            {
                var propertyFilter = Builders<BsonDocument>.Filter.In("propertyId", request.PropertyIds);
                filtersToday.Add(propertyFilter);
                filtersYesterday.Add(propertyFilter);
            }

            // Count bookings created today
            var bookingsToday = await collection.CountDocumentsAsync(
                Builders<BsonDocument>.Filter.And(filtersToday),
                cancellationToken: cancellationToken
            );

            // Calculate trend (compare with yesterday)
            var bookingsYesterday = await collection.CountDocumentsAsync(
                Builders<BsonDocument>.Filter.And(filtersYesterday),
                cancellationToken: cancellationToken
            );

            var trendPercentage = bookingsYesterday > 0 
                ? (double)(bookingsToday - bookingsYesterday) / bookingsYesterday * 100 
                : 0;

            return new KpiValueResponse
            {
                WidgetId = "bookings-today",
                Value = (int)bookingsToday,
                ShowTrend = true,
                TrendValue = Math.Round(Math.Abs(trendPercentage), 1),
                TrendDirection = trendPercentage >= 0 ? "up" : "down",
                CalculatedAt = DateTime.UtcNow
            };
        }
    }

    /// <summary>
    /// Handler for GetOccupancyRateQuery
    /// </summary>
    public class GetOccupancyRateQueryHandler : IRequestHandler<GetOccupancyRateQuery, KpiValueResponse>
    {
        private readonly IMongoDatabase _database;

        public GetOccupancyRateQueryHandler(IMongoDatabase database)
        {
            _database = database;
        }

        public async Task<KpiValueResponse> Handle(GetOccupancyRateQuery request, CancellationToken cancellationToken)
        {
            // Get total rooms
            var propertiesCollection = _database.GetCollection<BsonDocument>(MongoCollections.PropertyCollection);

            var propertyFilters = new List<FilterDefinition<BsonDocument>>
            {
                Builders<BsonDocument>.Filter.Ne("IsDeleted", true),
                Builders<BsonDocument>.Filter.Eq("Active", true)
            };

            // Respect the selected properties (property documents are keyed by _id)
            var hasPropertyFilter = request.PropertyIds != null && request.PropertyIds.Any();
            if (hasPropertyFilter)
            {
                propertyFilters.Add(Builders<BsonDocument>.Filter.In("_id", request.PropertyIds));
            }

            var propertyIds = (await propertiesCollection
                    .Find(Builders<BsonDocument>.Filter.And(propertyFilters))
                    .Project(Builders<BsonDocument>.Projection.Include("_id"))
                    .ToListAsync(cancellationToken))
                .Select(p => p["_id"]).ToList();

            // Active rooms of those properties (rooms are stored in the Room collection)
            var totalRooms = await ActiveRoomCount.ForPropertiesAsync(_database, propertyIds, cancellationToken);

            if (totalRooms == 0)
            {
                return new KpiValueResponse
                {
                    WidgetId = "occupancy-rate",
                    Value = "0%",
                    ShowTrend = false,
                    CalculatedAt = DateTime.UtcNow
                };
            }

            // Count occupied rooms (active bookings for today)
            var bookingsCollection = _database.GetCollection<BsonDocument>("Bookings");
            var today = DateTime.UtcNow.Date;

            async Task<long> CountOccupiedOn(DateTime day)
            {
                // A room is occupied the night of every day from check-in up to (not including) check-out.
                var filters = new List<FilterDefinition<BsonDocument>>
                {
                    Builders<BsonDocument>.Filter.Lte("checkInDate", day),
                    Builders<BsonDocument>.Filter.Gt("checkOutDate", day),
                    BookingWidgetFilters.NotCancelled()
                };
                if (hasPropertyFilter)
                {
                    filters.Add(Builders<BsonDocument>.Filter.In("propertyId", request.PropertyIds));
                }
                return await bookingsCollection.CountDocumentsAsync(
                    Builders<BsonDocument>.Filter.And(filters),
                    cancellationToken: cancellationToken);
            }

            var occupiedRooms = await CountOccupiedOn(today);
            var occupancyRate = Math.Min(100.0, (double)occupiedRooms / totalRooms * 100);

            // Calculate trend (compare with last week)
            var occupiedRoomsLastWeek = await CountOccupiedOn(today.AddDays(-7));
            var occupancyRateLastWeek = Math.Min(100.0, (double)occupiedRoomsLastWeek / totalRooms * 100);
            var trendPercentage = occupancyRate - occupancyRateLastWeek;

            return new KpiValueResponse
            {
                WidgetId = "occupancy-rate",
                Value = $"{Math.Round(occupancyRate, 1)}%",
                ShowTrend = true,
                TrendValue = Math.Round(Math.Abs(trendPercentage), 1),
                TrendDirection = trendPercentage >= 0 ? "up" : "down",
                CalculatedAt = DateTime.UtcNow
            };
        }
    }
}
