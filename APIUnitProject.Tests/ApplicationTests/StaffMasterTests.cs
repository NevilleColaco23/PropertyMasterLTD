using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using PropertyMaster.Application.Common.Exceptions;
using PropertyMaster.Application.StaffMaster;

namespace APIUnitProject.Tests.ApplicationTests
{
    public class StaffMasterTests
    {
        private static readonly int[] Mine = { 1, 2 };

        [Fact]
        public void MergeProperties_KeepsPropertiesTheEditorCannotSee()
        {
            // Works at 1 (mine) and 9 (not mine); the editor moves them from 1 to 2
            var result = StaffRules.MergeProperties(new[] { 1, 9 }, new[] { 2 }, Mine);

            Assert.Equal(new[] { 2, 9 }, result);
        }

        [Fact]
        public void MergeProperties_CanRemoveTheEditorsProperties_WhenAnotherRemains()
            => Assert.Equal(new[] { 9 }, StaffRules.MergeProperties(new[] { 1, 9 }, Array.Empty<int>(), Mine));

        [Fact]
        public void MergeProperties_RefusesAPropertyTheEditorCannotAccess()
            => Assert.Throws<InputValidationException>(() => StaffRules.MergeProperties(new[] { 1 }, new[] { 1, 9 }, Mine));

        [Fact]
        public void MergeProperties_RefusesLeavingNoProperty()
            => Assert.Throws<InputValidationException>(() => StaffRules.MergeProperties(new[] { 1 }, Array.Empty<int>(), Mine));

        [Fact]
        public void ListChoice_MustExist()
            => Assert.Throws<InputValidationException>(() => StaffRules.CheckListChoice(StaffListKind.Departments, 5, null, null));

        [Fact]
        public void ListChoice_InactiveEntry_IsOnlyAllowedWhenAlreadyAssigned()
        {
            var inactive = new BsonDocument { ["_id"] = 5, ["name"] = "Spa", ["isActive"] = false };

            Assert.Throws<InputValidationException>(() => StaffRules.CheckListChoice(StaffListKind.Departments, 5, null, inactive));
            StaffRules.CheckListChoice(StaffListKind.Departments, 5, 5, inactive); // unchanged: fine
            StaffRules.CheckListChoice(StaffListKind.Positions, null, 5, null);    // cleared: fine
        }

        [Theory]
        [InlineData("departments", StaffListKind.Departments)]
        [InlineData("Positions", StaffListKind.Positions)]
        public void Lists_AreParsedFromTheUrl(string text, StaffListKind expected)
        {
            Assert.True(StaffLists.TryParse(text, out var kind));
            Assert.Equal(expected, kind);
            Assert.False(StaffLists.TryParse("users", out _));
        }

        [Fact]
        public void ListFilter_SearchIsNotAPattern_AndStatusFilters()
        {
            var rendered = Render(StaffRules.ListFilter("a.b", 3, null, StaffRules.Inactive));

            Assert.Contains(@"/a\.b/i", rendered);
            Assert.Contains("\"departmentId\" : 3", rendered);
            Assert.Contains("\"isActive\" : false", rendered);
        }

        [Fact]
        public void Access_FollowsTheStaffMenuPermission()
        {
            var menus = new[] { new BsonDocument { ["_id"] = 70, ["subItems"] = new BsonArray { new BsonDocument("subPath", StaffMasterAccess.MenuPath) } } };
            var user = BsonDocument.Parse("{ _id: 7, PropertyAccessList: [ { Id: 1, IsActive: true }, { Id: 2, IsActive: false } ] }");
            BsonDocument[] Permission(string level) => new[] { new BsonDocument { ["MenuID"] = 70, ["AccessLevel"] = level, ["isActive"] = true } };

            var read = PropertyMaster.Application.Guests.GuestMasterAccess.Decide(menus, Permission("read"), user, null);
            Assert.True(read.CanView);
            Assert.False(read.CanEdit);
            Assert.Equal(new[] { 1 }, read.PropertyIds);
        }

        private static readonly BsonDocument LoginAtProperty1 =
            BsonDocument.Parse("{ _id: 7, UserName: 'simon', PropertyAccessList: [ { Id: 1, IsActive: true }, { Id: 2, IsActive: false } ] }");

        [Fact]
        public void Login_WithAccessToOneOfThePersonsProperties_IsAccepted()
            => StaffLogin.Check(7, LoginAtProperty1, new[] { 1, 3 }, linkedTo: null);

        [Fact]
        public void Login_MustExist()
            => Assert.Throws<InputValidationException>(() => StaffLogin.Check(7, null, new[] { 1 }, null));

        [Fact]
        public void Login_CanBelongToOnlyOneStaffMember()
        {
            var error = Assert.Throws<InputValidationException>(() => StaffLogin.Check(7, LoginAtProperty1, new[] { 1 }, "Zoe Lee"));
            Assert.Contains("Zoe Lee", error.Errors.SelectMany(e => e.Value).Single());
        }

        [Fact]
        public void Login_NeedsActiveAccessToAPropertyThePersonWorksAt()
            // Property 2 access is inactive, so it doesn't count
            => Assert.Throws<InputValidationException>(() => StaffLogin.Check(7, LoginAtProperty1, new[] { 2 }, null));

        private static string Render(FilterDefinition<BsonDocument> filter) =>
            filter.Render(BsonSerializer.SerializerRegistry.GetSerializer<BsonDocument>(), BsonSerializer.SerializerRegistry).ToString();
    }
}
