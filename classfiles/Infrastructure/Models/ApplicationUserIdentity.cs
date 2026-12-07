using AspNetCore.Identity.MongoDbCore.Models;
using MongoDbGenericRepository.Attributes;

namespace PropertyMaster.Infrastructure.Models
{
    [CollectionName("Users")]
    public class ApplicationUserIdentity : MongoIdentityUser<int>
    {
        public List<PropertyAccess> PropertyAccessList { get; set; } = new List<PropertyAccess>();
    }
    /// <summary>
    /// One property the user can access. [BsonNoId]: by the driver's conventions a property named Id is the document's
    /// _id, even in a nested document. Without it the stored "Id" was read as 0 and, whenever Identity saved the user
    /// (email confirmation, for example), written back as "_id": 0, which wiped the user's property access.
    /// </summary>
    [MongoDB.Bson.Serialization.Attributes.BsonNoId]
    [MongoDB.Bson.Serialization.Attributes.BsonIgnoreExtraElements] // e.g. IsDemo, written at sign-up
    public class PropertyAccess
    {
        public int Id { get; set; }  // Changed from PropertyID to Id to match domain model
        public bool IsActive { get; set; }
        public DateTime From { get; set; }
        public DateTime To { get; set; }
        public DateTime CreatedDate { get; set; }
        public int CreatedBy { get; set; }
    }
}
