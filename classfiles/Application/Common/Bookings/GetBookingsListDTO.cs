using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Bson.Serialization.Serializers;
using PropertyMaster.Application.Models;

namespace PropertyMaster.Application.Common.Bookings
{
    /// <summary>Reads a Mongo _id of any type (Int32/Int64/ObjectId/string) as a string.</summary>
    public class AnyIdAsStringSerializer : SerializerBase<string>
    {
        public override string Deserialize(BsonDeserializationContext context, BsonDeserializationArgs args)
        {
            var reader = context.Reader;
            switch (reader.CurrentBsonType)
            {
                case BsonType.Int32: return reader.ReadInt32().ToString();
                case BsonType.Int64: return reader.ReadInt64().ToString();
                case BsonType.ObjectId: return reader.ReadObjectId().ToString();
                case BsonType.String: return reader.ReadString();
                case BsonType.Null: reader.ReadNull(); return null;
                default: throw new FormatException($"Cannot read an _id of type {reader.CurrentBsonType} as a string.");
            }
        }

        public override void Serialize(BsonSerializationContext context, BsonSerializationArgs args, string value)
            => context.Writer.WriteString(value);
    }

    public class GetBookingsListDTO
    {
        // Bookings have either a numeric _id (created through the API) or an ObjectId (created some other way);
        // read either one as text instead of failing the whole page.
        [BsonSerializer(typeof(AnyIdAsStringSerializer))]
        public string _id { get; set; }

        public string bookingId { get; set; }

        public long guestId { get; set; }

        public long StaffId { get; set; }

        public string roomNumber { get; set; }

        public DateTime bookingDate { get; set; }

        public DateTime CheckInDate { get; set; }

        public DateTime CheckOutDate { get; set; }

        public int numberOfGuests { get; set; }

        public double totalPrice { get; set; } 

        public string PaymentStatusId { get; set; }

        public string BookingSourceId { get; set; }

        public List<string> SpecialRequests { get; set; }

        public bool isConfirmed { get; set; }

        /// <summary>"confirmed" or "cancelled" (older bookings have no status and read as confirmed).</summary>
        public string? status { get; set; }

        public string? cancellationReason { get; set; }

        public DateTime? cancelledAt { get; set; }

        public DateTime LastModified { get; set; }
    }
}
