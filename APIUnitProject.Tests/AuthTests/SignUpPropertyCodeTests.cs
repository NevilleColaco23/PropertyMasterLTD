using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using Moq;
using PropertyMaster.Application.Common.PropertyAccess;
using PropertyMaster.Application.Property.PropertyQueries;
using PropertyMaster.Infrastructure.API.V1;
using PropertyMaster.Infrastructure.Authentication;
using PropertyMaster.Infrastructure.Authentication.Core.Model;
using PropertyMaster.Infrastructure.Authentication.Core.Services;
using PropertyMaster.Infrastructure.Authentication.Dtos;
using PropertyMaster.Infrastructure.Authentication.External.Services;
using PropertyMaster.Infrastructure.Authentication.RefreshTokens;
using PropertyMaster.Infrastructure.Models;
using PropertyMaster.Infrastructure.Services;

namespace APIUnitProject.Tests.AuthTests
{
    /// <summary>Property codes typed at sign-up give no access until a system admin approves them.</summary>
    public class SignUpPropertyCodeTests
    {
        private const string Email = "new@example.test";

        private readonly Mock<UserManager<ApplicationUserIdentity>> _userManager;
        private readonly Mock<IDemoPropertyService> _properties = new();
        private readonly UserService _service;

        public SignUpPropertyCodeTests()
        {
            _userManager = new Mock<UserManager<ApplicationUserIdentity>>(
                Mock.Of<IUserStore<ApplicationUserIdentity>>(), null!, new PasswordHasher<ApplicationUserIdentity>(),
                null!, null!, null!, null!, null!, null!);
            _userManager.Setup(m => m.CreateAsync(It.IsAny<ApplicationUserIdentity>(), It.IsAny<string>()))
                .Callback<ApplicationUserIdentity, string>((u, _) => u.Id = 7).ReturnsAsync(IdentityResult.Success);
            _userManager.Setup(m => m.GenerateEmailConfirmationTokenAsync(It.IsAny<ApplicationUserIdentity>())).ReturnsAsync("token");
            _properties.Setup(p => p.ValidateAndGetPropertyIdAsync("GOOD")).ReturnsAsync(3);
            _properties.Setup(p => p.RequestUserAccessToPropertyAsync(It.IsAny<int>(), It.IsAny<int>())).ReturnsAsync(true);

            _service = new UserService(_userManager.Object, null!, Mock.Of<ITokenService>(), Mock.Of<IMediator>(),
                NullLogger<UserService>.Instance, Mock.Of<IEmailQueueService>(), Mock.Of<IMongoDatabase>(), _properties.Object,
                new ConfigurationBuilder().Build(), Mock.Of<PropertyMaster.Infrastructure.Authentication.TwoFactor.ITwoFactorService>());
        }

        private void AlreadyRegistered() => _userManager.Setup(m => m.FindByEmailAsync(Email))
            .ReturnsAsync(new ApplicationUserIdentity { Id = 5, UserName = "owner", Email = Email, EmailConfirmed = true });

        [Fact]
        public async Task ValidCode_AsksForAccess_AndGrantsNone()
        {
            var (result, _) = await _service.SignUp("new", Email, "Passw0rd!", "123", "GOOD");

            Assert.Equal(SignUpResult.Success, result);
            _properties.Verify(p => p.RequestUserAccessToPropertyAsync(7, 3), Times.Once);
            _properties.Verify(p => p.GrantUserAccessToPropertyAsync(It.IsAny<int>(), It.IsAny<int>()), Times.Never);
        }

        [Fact]
        public async Task TheAnswer_IsTheSame_ForANewAndARegisteredEmail()
        {
            var (newResult, newData) = await _service.SignUp("new", Email, "Passw0rd!", "123", "GOOD, bad");
            AlreadyRegistered();
            _properties.Invocations.Clear();
            var (oldResult, oldData) = await _service.SignUp("new", Email, "Passw0rd!", "123", "GOOD, bad");

            Assert.Equal(newResult, oldResult);
            Assert.Equal(newData!.Email, oldData!.Email);
            Assert.Equal(newData.LinkedProperties, oldData.LinkedProperties);
            Assert.Equal(newData.UnknownPropertyCodes, oldData.UnknownPropertyCodes);
            Assert.Single(oldData.LinkedProperties);
            Assert.Equal(new[] { "bad" }, oldData.UnknownPropertyCodes);
            // Nothing is added to the existing account
            _properties.Verify(p => p.RequestUserAccessToPropertyAsync(It.IsAny<int>(), It.IsAny<int>()), Times.Never);
        }

        [Theory]
        [InlineData("a,b,c,d,e", true)]
        [InlineData("a, A, b,, c,d,e", true)] // the same code twice counts once
        [InlineData("a,b,c,d,e,f", false)]
        public async Task AtMostFiveCodes_AreAccepted(string codes, bool accepted)
        {
            var users = new Mock<IUserService>();
            users.Setup(u => u.SignUp(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>()))
                .ReturnsAsync((SignUpResult.Success, new SignUpResultData { Email = Email }));
            var controller = new AccountController(users.Object, Mock.Of<IExternalSignInService>(), new ConfigurationBuilder().Build(),
                Mock.Of<IRefreshTokenService>(), new RefreshCookie(new RefreshCookieSettings()))
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
            };

            var result = await controller.SignUp(new SignUpDto { Username = "new", Email = Email, Password = "Passw0rd!", Phone = "1", PropertyCode = codes });

            if (accepted) Assert.IsType<OkObjectResult>(result.Result);
            else Assert.IsType<BadRequestObjectResult>(result.Result);
            users.Verify(u => u.SignUp(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>()),
                accepted ? Times.Once() : Times.Never());
        }

        /// <summary>Runs the real service against one stored user and returns the entry it saved.</summary>
        private static async Task<BsonDocument> SavedEntry(Func<DemoPropertyService, Task<bool>> act)
        {
            BsonDocument? saved = null;
            static Mock<IMongoCollection<BsonDocument>> Collection(BsonDocument found)
            {
                var cursor = new Mock<IAsyncCursor<BsonDocument>>();
                cursor.SetupSequence(c => c.MoveNextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true).ReturnsAsync(false);
                cursor.Setup(c => c.Current).Returns(new[] { found });
                var collection = new Mock<IMongoCollection<BsonDocument>>();
                collection.Setup(c => c.FindAsync(It.IsAny<FilterDefinition<BsonDocument>>(), It.IsAny<FindOptions<BsonDocument, BsonDocument>>(),
                    It.IsAny<CancellationToken>())).ReturnsAsync(cursor.Object);
                return collection;
            }
            var users = Collection(new BsonDocument("_id", 7));
            users.Setup(c => c.UpdateOneAsync(It.IsAny<FilterDefinition<BsonDocument>>(), It.IsAny<UpdateDefinition<BsonDocument>>(),
                    It.IsAny<UpdateOptions>(), It.IsAny<CancellationToken>()))
                .Callback<FilterDefinition<BsonDocument>, UpdateDefinition<BsonDocument>, UpdateOptions, CancellationToken>((_, update, _, _) =>
                    saved = update.Render(BsonSerializer.LookupSerializer<BsonDocument>(), BsonSerializer.SerializerRegistry)
                        .AsBsonDocument["$set"]["PropertyAccessList"][0].AsBsonDocument)
                .ReturnsAsync(new UpdateResult.Acknowledged(1, 1, null));
            var db = new Mock<IMongoDatabase>();
            db.Setup(d => d.GetCollection<BsonDocument>("Users", null)).Returns(users.Object);
            db.Setup(d => d.GetCollection<BsonDocument>("Property", null)).Returns(Collection(new BsonDocument("_id", -1)).Object);

            Assert.True(await act(new DemoPropertyService(db.Object, NullLogger<DemoPropertyService>.Instance, null!)));
            return saved!;
        }

        [Fact]
        public async Task RequestedAccess_IsStoredInactive_AndCountsAsNoAccess()
        {
            var entry = await SavedEntry(s => s.RequestUserAccessToPropertyAsync(7, 3));

            Assert.Equal(3, entry["Id"].AsInt32);
            Assert.False(entry["IsActive"].AsBoolean);
            Assert.Empty(UserPropertyAccess.PropertyIdsOf(new BsonDocument("PropertyAccessList", new BsonArray { entry })));
        }

        [Fact]
        public void PropertySelector_ListsOnlyActiveEntries()
        {
            var lookup = new GetPropertyQueryByUserIdUsingMongoQueryString(7, "").BsonPipeline![0]["$lookup"];
            var entries = lookup["pipeline"][1]["$project"]["hasAccess"]["$in"][1]["$map"]["input"]["$filter"];

            Assert.Equal(new BsonArray { "$$entry.IsActive", true }, entries["cond"]["$eq"]);
        }

        [Fact]
        public async Task DemoAccess_IsStillActiveAtOnce()
        {
            var entry = await SavedEntry(s => s.GrantUserAccessToDemoPropertyAsync(7));

            Assert.Equal(-1, entry["Id"].AsInt32);
            Assert.True(entry["IsActive"].AsBoolean);
        }
    }
}
