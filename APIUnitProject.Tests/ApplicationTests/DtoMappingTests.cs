using PropertyMaster.Application.Property.GetProperty;
using PropertyMaster.Application.Users.GetUsersByUserid;
using PropertyMaster.Domain.Users;
using System.Text.Json;
using PropertyEntity = PropertyMaster.Domain.Property.Property;
using UserEntity = PropertyMaster.Domain.Users.Users;

namespace APIUnitProject.Tests.ApplicationTests
{
    /// <summary>
    /// Records exactly what the entity-to-DTO mappings return, including null and empty values.
    /// The whole DTO is compared as JSON, so a property that is added or forgotten fails here too.
    /// </summary>
    public class DtoMappingTests
    {
        private static GetPropertyDto Map(PropertyEntity source) => GetPropertyDto.FromEntity(source);
        private static GetUsersbyUserIdDto Map(UserEntity source) => GetUsersbyUserIdDto.FromEntity(source);

        private static readonly DateTime Day = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);

        /// <summary>A user as MongoDB creates it when no field is stored (the constructor is private).</summary>
        private static UserEntity EmptyUser() => (UserEntity)Activator.CreateInstance(typeof(UserEntity), nonPublic: true)!;

        [Fact]
        public void Property_AllFields()
        {
            var dto = Map(new PropertyEntity("Sea View", true)
            {
                Id = 7, CompanyLogoURL = "logo.png", PropertyCode = "ABCD1234",
                CreatedAt = Day, CreatedBy = 1, UpdatedAt = Day.AddDays(1), UpdatedBy = 2,
                IsDeleted = true, DeletedAt = Day.AddDays(2), DeletedBy = 3
            });

            Assert.Equal(
                """{"Id":7,"Name":"Sea View","Active":true,"Rooms":null,"CompanyLogoURL":"logo.png","PropertyCode":"ABCD1234","CreatedAt":"2026-01-02T03:04:05Z","CreatedBy":1,"UpdatedAt":"2026-01-03T03:04:05Z","UpdatedBy":2,"IsDeleted":true,"DeletedAt":"2026-01-04T03:04:05Z","DeletedBy":3}""",
                JsonSerializer.Serialize(dto));
        }

        [Fact]
        public void Property_NullFields()
            => Assert.Equal(
                """{"Id":0,"Name":null,"Active":false,"Rooms":null,"CompanyLogoURL":null,"PropertyCode":null,"CreatedAt":"0001-01-01T00:00:00","CreatedBy":0,"UpdatedAt":null,"UpdatedBy":null,"IsDeleted":false,"DeletedAt":null,"DeletedBy":null}""",
                JsonSerializer.Serialize(Map(new PropertyEntity(null!, false) { PropertyCode = null! })));

        [Fact]
        public void Property_EmptyStringsStayEmpty()
        {
            var dto = Map(new PropertyEntity("", false) { CompanyLogoURL = "", PropertyCode = "" });

            Assert.Equal(("", "", ""), (dto.Name, dto.CompanyLogoURL, dto.PropertyCode));
        }

        [Fact]
        public void User_AllFields()
        {
            var user = new UserEntity("Ann", "ann@example.com", "hash", "12345")
            {
                Id = 9, EmailConfirmed = true, SecurityStamp = "s", ConcurrencyStamp = "c", PhoneNumberConfirmed = true,
                TwoFactorEnabled = true, LockoutEnd = "later", LockoutEnabled = true, AccessFailedCount = 4, Version = 5,
                CreatedOn = Day, Alias = "annie", GroupId = 6,
                PropertyAccessList = new() { new() { Id = 1, IsActive = true, From = Day, To = Day, CreatedDate = Day, CreatedBy = 2 } }
            };

            Assert.Equal(
                """{"Id":9,"UserName":"Ann","NormalizedUserName":"ANN","Email":"ann@example.com","NormalizedEmail":"ANN@EXAMPLE.COM","EmailConfirmed":true,"PasswordHash":"hash","SecurityStamp":"s","ConcurrencyStamp":"c","PhoneNumber":12345,"PhoneNumberConfirmed":true,"TwoFactorEnabled":true,"LockoutEnd":"later","LockoutEnabled":true,"AccessFailedCount":4,"Version":5,"CreatedOn":"2026-01-02T03:04:05Z","PropertyAccessList":[{"Id":1,"IsActive":true,"From":"2026-01-02T03:04:05Z","To":"2026-01-02T03:04:05Z","CreatedDate":"2026-01-02T03:04:05Z","CreatedBy":2}],"PropertyList":null}""",
                JsonSerializer.Serialize(Map(user)));
        }

        /// <summary>A missing access list becomes an empty list, not null.</summary>
        [Fact]
        public void User_NullFields()
            => Assert.Equal(
                """{"Id":0,"UserName":null,"NormalizedUserName":null,"Email":null,"NormalizedEmail":null,"EmailConfirmed":false,"PasswordHash":null,"SecurityStamp":null,"ConcurrencyStamp":null,"PhoneNumber":null,"PhoneNumberConfirmed":false,"TwoFactorEnabled":false,"LockoutEnd":null,"LockoutEnabled":false,"AccessFailedCount":0,"Version":0,"CreatedOn":"0001-01-01T00:00:00","PropertyAccessList":[],"PropertyList":null}""",
                JsonSerializer.Serialize(Map(EmptyUser())));

        [Fact]
        public void User_EmptyStringsAndListStayEmpty()
        {
            var user = EmptyUser();
            (user.Email, user.NormalizedEmail, user.PasswordHash, user.SecurityStamp, user.ConcurrencyStamp, user.LockoutEnd) = ("", "", "", "", "", "");
            user.PropertyAccessList = new();

            var dto = Map(user);

            Assert.Equal(("", "", "", "", "", ""),
                (dto.Email, dto.NormalizedEmail, dto.PasswordHash, dto.SecurityStamp, dto.ConcurrencyStamp, dto.LockoutEnd));
            Assert.Empty(dto.PropertyAccessList);
        }

        [Fact]
        public void User_AccessListIsANewListWithTheSameEntries()
        {
            var user = EmptyUser();
            user.PropertyAccessList = new() { new PropertyAccessList { Id = 1 }, null! };

            var dto = Map(user);

            Assert.NotSame(user.PropertyAccessList, dto.PropertyAccessList);
            Assert.Equal(2, dto.PropertyAccessList.Count);
            Assert.Same(user.PropertyAccessList[0], dto.PropertyAccessList[0]);
            Assert.Null(dto.PropertyAccessList[1]);
        }

        // The entity stores the phone number as text, the DTO as a number
        [Theory]
        [InlineData(null, null)]
        [InlineData("0", 0)]
        [InlineData("0123456", 123456)]
        [InlineData("+5", 5)]
        [InlineData("-5", -5)]
        [InlineData(" 42 ", 42)]
        [InlineData("2147483647", 2147483647)]
        public void User_PhoneNumberThatIsANumber(string? stored, int? expected)
        {
            var user = EmptyUser();
            user.PhoneNumber = stored!;

            Assert.Equal(expected, Map(user).PhoneNumber);
        }

        [Theory]
        [InlineData("")]
        [InlineData(" ")]
        [InlineData("abc")]
        [InlineData("2147483648")]
        [InlineData("+44 7700 900123")]
        [InlineData("1,234")]
        [InlineData("1.0")]
        public void User_PhoneNumberThatIsNotAnIntThrows(string stored)
        {
            var user = EmptyUser();
            user.PhoneNumber = stored;

            Assert.ThrowsAny<Exception>(() => Map(user));
        }
    }
}
