using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using PropertyMaster.Infrastructure.Models;
using Xunit;
using DomainUsers = PropertyMaster.Domain.Users.Users;

namespace APIUnitProject.Tests.DomainTests
{
    /// <summary>
    /// A user's PropertyAccessList entries are stored as { Id, IsActive, ... }. The driver treats a member named Id as
    /// the document's _id, even in a nested document, so without [BsonNoId] the entries were read with Id 0: no user passed
    /// the Team Feed's property check, and Identity wrote the entries back as "_id": 0, wiping the user's access.
    /// These tests use the real serializers; the feed tests mock the repository, so they could not see this.
    /// </summary>
    public class UserPropertyAccessMappingTests
    {
        private static readonly BsonDocument StoredUser = BsonDocument.Parse(
            "{ _id: 19, UserName: 'user', Email: 'user@example.com', " +
            "PropertyAccessList: [ { Id: 1, IsActive: true, IsDemo: false }, { Id: 18, IsActive: false } ] }");

        [Fact]
        public void DomainUser_ReadsTheStoredPropertyIds()
        {
            var user = BsonSerializer.Deserialize<DomainUsers>(StoredUser);

            Assert.Equal(new[] { 1, 18 }, user.PropertyAccessList.Select(p => p.Id));
            Assert.Contains(user.PropertyAccessList, p => p.IsActive && p.Id == 1);
            Assert.DoesNotContain(user.PropertyAccessList, p => p.IsActive && p.Id == 18);
        }

        [Fact]
        public void IdentityUser_ReadsAndSavesThePropertyIdsUnderId()
        {
            var user = BsonSerializer.Deserialize<ApplicationUserIdentity>(StoredUser);
            Assert.Equal(new[] { 1, 18 }, user.PropertyAccessList.Select(p => p.Id));

            // What Identity writes back when it saves the user (for example on email confirmation)
            var saved = user.ToBsonDocument()["PropertyAccessList"].AsBsonArray.Select(e => e.AsBsonDocument).ToList();
            Assert.All(saved, e => Assert.False(e.Contains("_id")));
            Assert.Equal(new[] { 1, 18 }, saved.Select(e => e["Id"].AsInt32));
        }

        [Fact]
        public void PropertyMembersQuery_MatchesTheStoredIdField()
        {
            var propertyId = 1;
            var filter = Builders<DomainUsers>.Filter.Where(u => u.PropertyAccessList.Any(p => p.Id == propertyId && p.IsActive));

            var rendered = filter.Render(BsonSerializer.SerializerRegistry.GetSerializer<DomainUsers>(), BsonSerializer.SerializerRegistry);

            Assert.Equal(
                BsonDocument.Parse("{ PropertyAccessList: { $elemMatch: { Id: 1, IsActive: true } } }"),
                rendered);
        }
    }
}
