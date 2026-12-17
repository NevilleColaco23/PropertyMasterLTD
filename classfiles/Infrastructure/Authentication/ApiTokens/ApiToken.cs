using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace PropertyMaster.Infrastructure.Authentication.ApiTokens;

/// <summary>
/// The record of one read-only API token. The token itself (a signed JWT) is shown once when it is issued and is
/// never stored; this record is what lets it be listed and revoked, and every request is checked against it.
/// </summary>
[BsonIgnoreExtraElements]
public class ApiToken
{
    [BsonId]
    public ObjectId Id { get; set; }

    /// <summary>The token's "sub": the numeric id of the user it belongs to.</summary>
    [BsonElement("userId")]
    public string UserId { get; set; } = default!;

    /// <summary>A label the user chose, for example "Claude Desktop".</summary>
    [BsonElement("name")]
    public string Name { get; set; } = default!;

    /// <summary>The JWT's "jti" claim.</summary>
    [BsonElement("tokenId")]
    public string TokenId { get; set; } = default!;

    [BsonElement("createdAt")]
    public DateTime CreatedAt { get; set; }

    [BsonElement("expiresAt")]
    public DateTime ExpiresAt { get; set; }

    [BsonElement("revokedAt")]
    public DateTime? RevokedAt { get; set; }

    [BsonElement("createdByIp")]
    public string? CreatedByIp { get; set; }
}
