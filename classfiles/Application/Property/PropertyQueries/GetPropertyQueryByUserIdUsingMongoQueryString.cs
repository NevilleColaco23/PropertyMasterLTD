using System.Data;
using MongoDB.Bson;
using MongoDBBackend;
using PropertyMaster.Application.Common.Dependencies.DataAccess;

namespace PropertyMaster.Application.Property.PropertyQueries;

/// <summary>
/// Returns ONLY properties the user has access to based on User.PropertyAccessList
/// Used by: Property Selector (user selecting which property to work with)
/// </summary>
public class GetPropertyQueryByUserIdUsingMongoQueryString : INamedQuery
{
    private readonly int _userId;
    private readonly string _filterString;

    public GetPropertyQueryByUserIdUsingMongoQueryString(int userId, string filterString)
    {
        _filterString = filterString;
        _userId = userId;
    }

    public BsonArray? BsonPipeline => string.IsNullOrEmpty(_filterString) ? GetUserAccessiblePropertiesPipeline(_userId)
        : null;

    private BsonArray GetUserAccessiblePropertiesPipeline(int userId)
    {
        return new BsonArray
        {
            // STEP 1: Lookup the User to get their PropertyAccessList
            new BsonDocument(MongoStages.LOOKUP, new BsonDocument
            {
                { MongoStages.FROM, "Users" },
                { MongoStages.LET, new BsonDocument("propertyId", "$_id") },
                { MongoStages.PIPELINE, new BsonArray
                    {
                        new BsonDocument(MongoStages.MATCH, new BsonDocument
                        {
                            { "_id", userId }
                        }),
                        new BsonDocument(MongoStages.PROJECT, new BsonDocument
                        {
                            { "hasAccess", new BsonDocument("$in", new BsonArray 
                                { 
                                    "$$propertyId", 
                                    new BsonDocument("$map", new BsonDocument
                                    {
                                        // Only active entries: an inactive one was switched off, or waits for approval
                                        { "input", new BsonDocument("$filter", new BsonDocument
                                            {
                                                { "input", new BsonDocument("$ifNull", new BsonArray { "$PropertyAccessList", new BsonArray() }) },
                                                { "as", "entry" },
                                                { "cond", new BsonDocument("$eq", new BsonArray { "$$entry.IsActive", true }) }
                                            }) },
                                        { "as", "pa" },
                                        { "in", "$$pa.Id" }
                                    })
                                }) 
                            }
                        })
                    }
                },
                { MongoStages.AS, "userAccess" }
            }),

            // STEP 2: Unwind the userAccess array
            new BsonDocument(MongoStages.UNWIND, new BsonDocument
            {
                { "path", "$userAccess" },
                { "preserveNullAndEmptyArrays", false }
            }),

            // STEP 3: Match ONLY properties where user has access
            new BsonDocument(MongoStages.MATCH, new BsonDocument
            {
                { "userAccess.hasAccess", true }
            }),

            // STEP 4: The property's rooms, from the Room collection
            PropertyRoomsLookup.Stage(),

            // STEP 5: Project fields
            new BsonDocument(MongoStages.PROJECT, new BsonDocument
            {
                { "_id", 1 },
                { "Id", "$_id" },
                { "Name", 1 },
                { "Active", 1 },
                { "PropertyCode", 1 },
                { "Rooms", 1 },
                { "CompanyLogoURL", 1 },
                { "CreatedAt", 1 },
                { "CreatedBy", 1 },
                { "UpdatedAt", 1 },
                { "UpdatedBy", 1 }
            })
        };
    }

    public CommandType CommandType => CommandType.Text;

    public IReadOnlyList<Common.Dependencies.DataAccess.NamedQueryParameter> Parameters => null;

    public string QueryStr => throw new NotImplementedException();
}
