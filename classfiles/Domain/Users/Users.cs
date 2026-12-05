using MongoDB.Bson.Serialization.Attributes;
using MyWarehouse.Domain.Common;
using MyWarehouse.Domain.Common.Serialization;
using MyWarehouse.Domain.Partners;
using MyWarehouse.Domain.Products;
using System.Diagnostics.CodeAnalysis;

namespace MyWarehouse.Domain.Users
{
    public class Users : IEntity<int>
    {
        public int Id { get; set; }

        [BsonElement("UserName")]
        public string UserName { get; protected set; }
        public string NormalizedUserName { get; protected set; }

        public string Email { get; set; }
        public string NormalizedEmail { get; set; }
        public bool EmailConfirmed { get; set; }
        public string PasswordHash { get; set; }
        public string SecurityStamp { get; set; }
        public string ConcurrencyStamp { get; set; }
        public string PhoneNumber { get; set; }
        public bool PhoneNumberConfirmed { get; set; }
        public bool TwoFactorEnabled { get; set; }
        [BsonSerializer(typeof(LenientStringSerializer))]
        public string LockoutEnd { get; set; }
        public bool LockoutEnabled { get; set; }
        public int AccessFailedCount { get; set; }
        public int Version { get; set; }
        public DateTime CreatedOn { get; set; }
        public string EmailConfirmationTokenHash { get; set; }
        public DateTime EmailConfirmationTokenExpiresAtUtc { get; set; }
        public DateTime EmailConfirmationTokenCreatedAtUtc { get; set; }
        public List<PropertyAccessList> PropertyAccessList { get; set; }

        /// <summary>
        /// A short, unique display name the user chooses for use in the feed (posts/comments),
        /// e.g. so others can @mention them without exposing their full username/email.
        /// </summary>
        public string? Alias { get; set; }

        /// <summary>
        /// Legacy and unused: it was never set. Group membership is Group.MemberUserIds (groups are per property).
        /// </summary>
        public int? GroupId { get; set; }

        private Users()
        {
            
        }

        public Users(string username, string email, string password, string phoneNumber)
        {
            UpdateName(username);
            UpdateEmail(email);
            UpdatePassword(password);
            UpdatePhone(phoneNumber);

            // Initialize ASP.NET Identity required fields
            SecurityStamp = Guid.NewGuid().ToString();
            ConcurrencyStamp = Guid.NewGuid().ToString();
            EmailConfirmed = false;
            LockoutEnabled = true; // Enable lockout by default for security
            AccessFailedCount = 0;
            CreatedOn = DateTime.UtcNow;
        }

        [MemberNotNull(nameof(UserName), nameof(NormalizedUserName))]
        public void UpdateName(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new ArgumentException("User Name cannot be empty.");

            UserName = value;
            NormalizedUserName = value.ToUpperInvariant();
        }

        [MemberNotNull(nameof(Email), nameof(NormalizedEmail))]
        public void UpdateEmail(string value) //TODO: to check if email exists and email format
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new ArgumentException("Email cannot be empty.");

            if (value.Length > PartnerInvariants.NameMaxLength)
                throw new ArgumentException($"Length of value ({value.Length}) exceeds maximum name length ({ProductInvariants.NameMaxLength}).");

            Email = value;
            NormalizedEmail = value.ToUpperInvariant();
        }

        [MemberNotNull(nameof(PasswordHash))]
        public void UpdatePassword(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new ArgumentException("Password cannot be empty.");

            if (value.Length > PartnerInvariants.NameMaxLength)
                throw new ArgumentException($"Length of value ({value.Length}) exceeds maximum name length ({ProductInvariants.NameMaxLength}).");

            PasswordHash = value;
        }

        [MemberNotNull(nameof(PhoneNumber))]
        public void UpdatePhone(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new ArgumentException("Phone Number cannot be empty.");

            PhoneNumber = value;
        }
    }
    /// <summary>
    /// One property the user can access. [BsonNoId]: by the driver's conventions a property named Id is the document's
    /// _id, even in a nested document, so without it the stored "Id" field was never read (every entry came back as
    /// Id 0, and no user passed a property access check that used this class). Extra stored fields (such as IsDemo,
    /// written at sign-up) are ignored here too, without relying on the app-wide convention being registered first.
    /// </summary>
    [BsonNoId]
    [BsonIgnoreExtraElements]
    public class PropertyAccessList
    {
        public int Id { get; set; }
        public bool IsActive { get; set; }
        public DateTime From { get; set; }
        public DateTime To { get; set; }
        public DateTime CreatedDate { get; set; }
        public int CreatedBy { get; set; }
    }
}
