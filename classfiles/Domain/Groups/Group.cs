using MongoDB.Bson.Serialization.Attributes;
using PropertyMaster.Domain.Common;

namespace PropertyMaster.Domain.Groups;

/// <summary>
/// A named group of users that posts can be targeted to (e.g. "Front Office", "Management").
/// </summary>
public class Group : IEntity<int>
{
    [BsonId]
    public int Id { get; set; }

    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;

    /// <summary>
    /// The property this group belongs to. A group exists in one property only; the same team in another property
    /// is a separate group there. Groups from before this field existed have 0 and are not listed anywhere.
    /// </summary>
    public int PropertyId { get; set; }

    /// <summary>The users in the group. Each must have access to the group's property.</summary>
    public List<int> MemberUserIds { get; set; } = new();

    // Audit fields
    public DateTime CreatedAt { get; set; }
    public int CreatedBy { get; set; }

    public Group()
    {
    }

    public Group(string name, string description)
    {
        Name = name;
        Description = description;
    }
}
