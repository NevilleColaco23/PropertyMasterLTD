using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace PropertyMaster.Infrastructure.Authentication.RefreshTokens;

/// <summary>One issued refresh token. Only the SHA-256 hash of its value is stored.</summary>
[BsonIgnoreExtraElements]
public class RefreshToken
{
    [BsonId]
    public ObjectId Id { get; set; }

    /// <summary>The token's "sub": a user id, or "ext:{provider}:{email}" for an external login.</summary>
    [BsonElement("userId")]
    public string UserId { get; set; } = default!;

    [BsonElement("tokenHash")]
    public string TokenHash { get; set; } = default!;

    /// <summary>Shared by every token descended from one login.</summary>
    [BsonElement("familyId")]
    public string FamilyId { get; set; } = default!;

    /// <summary>When that login happened; the absolute session limit counts from here.</summary>
    [BsonElement("familyCreatedAt")]
    public DateTime FamilyCreatedAt { get; set; }

    [BsonElement("createdAt")]
    public DateTime CreatedAt { get; set; }

    [BsonElement("expiresAt")]
    public DateTime ExpiresAt { get; set; }

    [BsonElement("revokedAt")]
    public DateTime? RevokedAt { get; set; }

    /// <summary>Set only when the token was rotated, which is what makes presenting it again suspicious.</summary>
    [BsonElement("replacedByHash")]
    public string? ReplacedByHash { get; set; }

    [BsonElement("createdByIp")]
    public string? CreatedByIp { get; set; }

    /// <summary>The user's Identity security stamp at login. A password change alters it and ends the session.</summary>
    [BsonElement("securityStamp")]
    public string? SecurityStamp { get; set; }

    /// <summary>Kept for external logins, which have no user record to read the name from.</summary>
    [BsonElement("username")]
    public string? Username { get; set; }
}
