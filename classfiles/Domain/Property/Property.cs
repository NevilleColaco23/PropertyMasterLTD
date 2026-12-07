using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using PropertyMaster.Domain.Common;

namespace PropertyMaster.Domain.Property
{
    public class Property : IEntity<int>
    {
        [BsonId]
        public int Id { get; set; }

        [BsonElement("Name")]
        public string Name { get; protected set; }
        public bool Active { get; protected set; }

        // A property's rooms are stored in the Room collection (Room.PropertyId), not on the property
        public string CompanyLogoURL { get; set; }
        public string PropertyCode { get; set; }

        // Audit fields
        public DateTime CreatedAt { get; set; }
        public int CreatedBy { get; set; }
        public DateTime? UpdatedAt { get; set; }
        public int? UpdatedBy { get; set; }

        // Soft delete fields
        public bool IsDeleted { get; set; }
        public DateTime? DeletedAt { get; set; }
        public int? DeletedBy { get; set; }

        public Property(string name, bool isActive)
        {
            Name = name;
            Active = isActive;
            PropertyCode = Helper.Generate8CharCode();
        }
    }
}
