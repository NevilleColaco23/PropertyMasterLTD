using MongoDB.Driver;
using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories;
using PropertyMaster.Application.Services;
using PropertyMaster.Application;
using PropertyMaster.Infrastructure.ApplicationDependencies.DataAccess.Repositories.Common;
using PropertyMaster.Domain.Bookings;
using MongoDB.Bson;

namespace PropertyMaster.Infrastructure.ApplicationDependencies.DataAccess.Repositories.Mongo
{
    public class BookingsRepositoryMongo : RepositoryBaseMongo<Bookings, long>, IBookingsRepository
    {
        public BookingsRepositoryMongo(IMongoDatabase database, ICounterService counterService)
            : base(database, MongoCollections.BookingsCollection, counterService)
        {
        }
    }
}