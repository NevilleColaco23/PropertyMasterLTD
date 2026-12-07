using System.Security.Claims;
using MediatR;
using Microsoft.Extensions.Configuration;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Bson;
using MongoDB.Driver;
using Moq;
using PropertyMaster.Application.Common.Exceptions;
using PropertyMaster.Application.Guests;
using PropertyMaster.WebApi.API.V1;

namespace APIUnitProject.Tests.ApplicationTests
{
    public class GuestMasterAccessTests
    {
        private static readonly BsonDocument[] Menus = { new() { ["_id"] = 50, ["path"] = GuestMasterAccess.MenuPath } };

        private static readonly BsonDocument User = BsonDocument.Parse(
            "{ _id: 7, PropertyAccessList: [ { Id: 1, IsActive: true }, { Id: 2, IsActive: false }, { Id: 3, IsActive: true } ] }");

        private static GuestAccess Decide(string level, bool active = true, int menuId = 50, BsonDocument? user = null) =>
            GuestMasterAccess.Decide(Menus, new[] { new BsonDocument { ["MenuID"] = menuId, ["AccessLevel"] = level, ["isActive"] = active } }, user ?? User);

        [Theory]
        [InlineData("read", true, false)]
        [InlineData("write", true, true)]
        [InlineData("hidden", false, false)]
        public void Level_DecidesWhatTheUserMayDo(string level, bool view, bool edit)
        {
            var a = Decide(level);
            Assert.Equal((view, edit), (a.CanView, a.CanEdit));
        }

        [Fact]
        public void OnlyActivePropertiesCount() => Assert.Equal(new[] { 1, 3 }, Decide("read").PropertyIds);

        [Fact]
        public void InactivePermission_OrOneForAnotherMenu_GivesNothing()
        {
            Assert.False(Decide("write", active: false).CanView);
            Assert.False(Decide("write", menuId: 51).CanView);
        }

        [Fact]
        public void PermissionOnTheGuestMenu_HoldingGuestMaster_GivesAccess()
        {
            var guestMenu = BsonDocument.Parse($"{{ _id: 60, label: 'Guest', path: '/propertyLanding/guest', hasDropdown: true, subItems: [ {{ subLabel: 'Guest Master', subPath: '{GuestMasterAccess.MenuPath}' }} ] }}");
            var a = GuestMasterAccess.Decide(new[] { guestMenu },
                new[] { new BsonDocument { ["MenuID"] = 60, ["AccessLevel"] = "write", ["isActive"] = true } }, User);
            Assert.True(a.CanEdit);
        }

        [Fact]
        public void UserWithNoProperties_SeesNoProperties() => Assert.Empty(Decide("write", user: new BsonDocument("_id", 7)).PropertyIds);
    }

    public class GuestFileRulesTests
    {
        private static readonly byte[] Jpeg = { 0xFF, 0xD8, 0xFF, 0xE0, 1 };
        private static readonly byte[] Pdf = System.Text.Encoding.ASCII.GetBytes("%PDF-1.7");

        [Fact]
        public void TypeComesFromTheBytes()
        {
            Assert.Equal("image/jpeg", GuestFileRules.DetectContentType(Jpeg));
            Assert.Equal("application/pdf", GuestFileRules.DetectContentType(Pdf));
            Assert.Equal("image/png", GuestFileRules.DetectContentType(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }));
            Assert.Equal("image/webp", GuestFileRules.DetectContentType(System.Text.Encoding.ASCII.GetBytes("RIFF0000WEBP")));
        }

        [Theory]
        [InlineData("<html><script>alert(1)</script>")]
        [InlineData("<svg onload=alert(1)>")]
        [InlineData("MZ-program")]
        public void WebPagesAndPrograms_AreRefused(string content) =>
            Assert.NotNull(GuestFileRules.Check("document", "Passport", System.Text.Encoding.ASCII.GetBytes(content)).Error);

        [Fact]
        public void PhotoMustBeAnImage_AndDocumentNeedsAKnownType()
        {
            Assert.NotNull(GuestFileRules.Check("photo", "Photo", Pdf).Error);
            Assert.NotNull(GuestFileRules.Check("document", "Something", Pdf).Error);
            Assert.Null(GuestFileRules.Check("document", "Passport", Pdf).Error);
        }

        [Fact]
        public void EmptyAndTooLargeFiles_AreRefused()
        {
            var big = new byte[GuestFileRules.MaxBytes + 1];
            Jpeg.CopyTo(big, 0);
            Assert.NotNull(GuestFileRules.Check("photo", "Photo", big).Error);
            Assert.NotNull(GuestFileRules.Check("photo", "Photo", Array.Empty<byte>()).Error);
        }

        [Theory]
        [InlineData("..\\..\\etc/pass\"port\r\n.pdf", "passport.pdf")]
        [InlineData("", "file")]
        public void FileName_LosesPathsAndControlCharacters(string name, string expected) => Assert.Equal(expected, GuestFileRules.SafeName(name));
    }

    public class GuestListFilterTests
    {
        private static BsonDocument Render(FilterDefinition<BsonDocument> f) =>
            f.Render(MongoDB.Bson.Serialization.BsonSerializer.LookupSerializer<BsonDocument>(), MongoDB.Bson.Serialization.BsonSerializer.SerializerRegistry);

        private static readonly BsonValue[] WithId = { 5L, 6L };

        [Fact]
        public void Chips()
        {
            Assert.Equal(BsonDocument.Parse("{ needsDetails: true }"), Render(GuestListFilter.Chip("needsDetails", WithId)));
            Assert.Equal(new BsonDocument("guestId", new BsonDocument("$nin", new BsonArray(WithId))), Render(GuestListFilter.Chip("noIdDocument", WithId)));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("$where")]
        public void UnknownChip_FiltersNothing(string? chip) => Assert.Empty(Render(GuestListFilter.Chip(chip, WithId)));

        [Fact]
        public void Search_EveryWordMustMatch_AndIsNeverAPattern()
        {
            var rendered = Render(GuestListFilter.Search("jane .*")).ToString();
            Assert.Contains("/jane/i", rendered);
            Assert.Contains(@"/\.\*/i", rendered);   // escaped, so ".*" can't match everything or slow the database down
            Assert.Empty(Render(GuestListFilter.Search("   ")));
        }
    }

    /// <summary>The handlers must not touch a guest of a property the user has no access to.</summary>
    public class GuestMasterHandlerTests
    {
        private static readonly GuestAccess Access = new(true, true, new[] { 1 });

        private static Mock<IMongoCollection<BsonDocument>> Collection(BsonDocument? found)
        {
            var cursor = new Mock<IAsyncCursor<BsonDocument>>();
            cursor.SetupSequence(c => c.MoveNextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true).ReturnsAsync(false);
            cursor.Setup(c => c.Current).Returns(found == null ? Array.Empty<BsonDocument>() : new[] { found });
            var collection = new Mock<IMongoCollection<BsonDocument>>();
            collection.Setup(c => c.FindAsync(It.IsAny<FilterDefinition<BsonDocument>>(), It.IsAny<FindOptions<BsonDocument, BsonDocument>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(cursor.Object);
            return collection;
        }

        private static (IMongoDatabase Db, Mock<IMongoCollection<BsonDocument>> Guests, Mock<IMongoCollection<BsonDocument>> Files) Db(
            BsonDocument? guest, bool bookingAtMyProperty, BsonDocument? file = null)
        {
            var guests = Collection(guest);
            var files = Collection(file);
            var db = new Mock<IMongoDatabase>();
            db.Setup(d => d.GetCollection<BsonDocument>("Guests", null)).Returns(guests.Object);
            db.Setup(d => d.GetCollection<BsonDocument>("Bookings", null)).Returns(Collection(bookingAtMyProperty ? new BsonDocument("_id", 1) : null).Object);
            db.Setup(d => d.GetCollection<BsonDocument>("GuestFiles", null)).Returns(files.Object);
            return (db.Object, guests, files);
        }

        private static BsonDocument Guest(int? propertyId = null)
        {
            var g = new BsonDocument { ["_id"] = 1, ["guestId"] = 5L };
            if (propertyId != null) g["propertyId"] = propertyId.Value;
            return g;
        }

        [Fact]
        public async Task GuestOfAnotherProperty_CannotBeReadOrChanged()
        {
            var fileId = ObjectId.GenerateNewId().ToString();
            async Task Refused(Func<IMongoDatabase, Task> act)
            {
                var (db, guests, files) = Db(Guest(propertyId: 2), bookingAtMyProperty: false);
                await Assert.ThrowsAsync<EntityNotFoundException>(() => act(db));
                guests.Verify(c => c.UpdateOneAsync(It.IsAny<FilterDefinition<BsonDocument>>(), It.IsAny<UpdateDefinition<BsonDocument>>(), It.IsAny<UpdateOptions>(), It.IsAny<CancellationToken>()), Times.Never);
                Assert.Empty(files.Invocations);
            }

            await Refused(db => new GuestQueryHandlers(db).Handle(new GetGuestDetailsQuery(Access, 5), default));
            await Refused(db => new GuestQueryHandlers(db).Handle(new GetGuestFileQuery(Access, 5, fileId, "document"), default));
            await Refused(db => new GuestCommandHandlers(db).Handle(new UpdateGuestCommand(Access, 7, 5, new SaveGuestRequest { FirstName = "A" }), default));
            await Refused(db => new GuestCommandHandlers(db).Handle(new AddGuestFileCommand(Access, 7, 5, "document", "Passport", "a.pdf", new byte[] { 1 }), default));
            await Refused(db => new GuestCommandHandlers(db).Handle(new DeleteGuestFileCommand(Access, 7, 5, fileId), default));
        }

        [Fact]
        public async Task GuestOfMyProperty_IsFound()
        {
            var (db, _, _) = Db(Guest(propertyId: 1), bookingAtMyProperty: false);
            Assert.NotNull(await GuestScope.Find(db, 5, new[] { 1 }, default));
        }

        // Every guest belongs to one property (its propertyId); a booking at my property no longer makes it mine
        [Theory]
        [InlineData(null)]
        [InlineData(2)]
        public async Task GuestWithoutMyPropertyId_IsNotFound_EvenWithABookingAtMyProperty(int? propertyId)
        {
            var (db, _, _) = Db(Guest(propertyId), bookingAtMyProperty: true);
            Assert.Null(await GuestScope.Find(db, 5, new[] { 1 }, default));
        }

        [Fact]
        public void GuestListScope_IsTheGuestsOwnProperty()
        {
            var rendered = GuestScope.Filter(new[] { 1, 3 }).Render(
                MongoDB.Bson.Serialization.BsonSerializer.LookupSerializer<BsonDocument>(), MongoDB.Bson.Serialization.BsonSerializer.SerializerRegistry);
            Assert.Equal(new BsonDocument
            {
                ["guestId"] = new BsonDocument("$exists", true),
                ["propertyId"] = new BsonDocument("$in", new BsonArray { 1, 3 })
            }, rendered);
        }

        [Fact]
        public async Task FileLookup_IsTiedToTheGuestAndTheKind()
        {
            FilterDefinition<BsonDocument>? used = null;
            var id = ObjectId.GenerateNewId();
            var (db, _, files) = Db(Guest(1), false, new BsonDocument { ["data"] = new byte[] { 1 }, ["contentType"] = "image/png", ["fileName"] = "a.png" });
            files.Setup(c => c.FindAsync(It.IsAny<FilterDefinition<BsonDocument>>(), It.IsAny<FindOptions<BsonDocument, BsonDocument>>(), It.IsAny<CancellationToken>()))
                .Callback<FilterDefinition<BsonDocument>, FindOptions<BsonDocument, BsonDocument>, CancellationToken>((f, _, _) => used = f)
                .ReturnsAsync(Mock.Of<IAsyncCursor<BsonDocument>>());

            await Assert.ThrowsAsync<EntityNotFoundException>(() => new GuestQueryHandlers(db).Handle(new GetGuestFileQuery(Access, 5, id.ToString(), "photo"), default));

            var rendered = used!.Render(MongoDB.Bson.Serialization.BsonSerializer.LookupSerializer<BsonDocument>(), MongoDB.Bson.Serialization.BsonSerializer.SerializerRegistry);
            Assert.Equal(new BsonDocument { ["_id"] = id, ["guestId"] = 5L, ["kind"] = "photo" }, rendered);
        }

        [Theory]
        [InlineData(2)]
        [InlineData(null)]
        public async Task NewGuest_NeedsAPropertyTheUserHas(int? propertyId)
        {
            var (db, guests, _) = Db(null, false);
            await Assert.ThrowsAsync<InputValidationException>(() =>
                new GuestCommandHandlers(db).Handle(new CreateGuestCommand(Access, 7, new SaveGuestRequest { FirstName = "A", PropertyId = propertyId }), default));
            Assert.Empty(guests.Invocations);
        }

        [Fact]
        public async Task NewGuest_GetsTheNextId_AndItsProperty()
        {
            BsonDocument? saved = null;
            var (db, guests, _) = Db(new BsonDocument("guestId", 41), false);
            guests.Setup(c => c.InsertOneAsync(It.IsAny<BsonDocument>(), It.IsAny<InsertOneOptions>(), It.IsAny<CancellationToken>()))
                .Callback<BsonDocument, InsertOneOptions, CancellationToken>((d, _, _) => saved = d).Returns(Task.CompletedTask);

            var id = await new GuestCommandHandlers(db).Handle(new CreateGuestCommand(Access, 7,
                new SaveGuestRequest { FirstName = " Asha ", PropertyId = 1, DateOfBirth = new DateTime(1990, 2, 3) }), default);

            Assert.Equal(42, id);
            Assert.Equal("Asha", saved!["firstName"].AsString);
            Assert.Equal(1, saved["propertyId"].AsInt32);
            Assert.Equal(new DateTime(1990, 2, 3, 0, 0, 0, DateTimeKind.Utc), saved["dateOfBirth"].ToUniversalTime());
        }
    }

    public class GuestMasterControllerTests
    {
        private static GuestMasterController Controller(GuestAccess access, Mock<IMediator> mediator, params Claim[] extra)
        {
            var service = new Mock<IGuestMasterAccess>();
            service.Setup(s => s.ForUser(7, It.IsAny<CancellationToken>())).ReturnsAsync(access);
            var identity = new ClaimsIdentity(extra.Append(new Claim("sub", "7")), "test");
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["GuestSettings:DemoPropertyId"] = "-1" }).Build();
            return new GuestMasterController(mediator.Object, service.Object, config)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) } }
            };
        }

        private static IFormFile Upload() => new FormFile(new MemoryStream(new byte[] { 1 }), 0, 1, "file", "a.pdf");

        private static async Task AllRefused(GuestMasterController c, bool writesOnly)
        {
            var calls = new List<Task<IActionResult>>
            {
                c.Create(new SaveGuestRequest(), default), c.Update(5, new SaveGuestRequest(), default), c.SetPhoto(5, Upload(), default),
                c.AddDocument(5, Upload(), "Passport", default), c.DeleteFile(5, "x", default),
            };
            if (!writesOnly) calls.AddRange(new[] { c.List(null, null, 0), c.Details(5, default), c.Photo(5, "x", default), c.Document(5, "x", default) });
            foreach (var call in calls) Assert.Equal(403, Assert.IsType<ObjectResult>(await call).StatusCode);
        }

        [Fact]
        public async Task NoPermission_RefusesEverything()
        {
            var mediator = new Mock<IMediator>();
            await AllRefused(Controller(GuestAccess.None, mediator), writesOnly: false);
            Assert.Empty(mediator.Invocations);
        }

        [Fact]
        public async Task ReadPermission_RefusesEveryChange()
        {
            var mediator = new Mock<IMediator>();
            await AllRefused(Controller(new GuestAccess(true, false, new[] { 1 }), mediator), writesOnly: true);
            Assert.Empty(mediator.Invocations);
        }

        [Fact]
        public async Task DemoGuestLogin_SeesOnlyTheDemoProperty_WhateverItsPermissions()
        {
            // Guest login is granted every visible menu automatically, so its own permissions are never used
            var mediator = new Mock<IMediator>();
            GetGuestsQuery? sent = null;
            mediator.Setup(m => m.Send(It.IsAny<GetGuestsQuery>(), It.IsAny<CancellationToken>()))
                .Callback<IRequest<GuestList>, CancellationToken>((q, _) => sent = (GetGuestsQuery)q);
            var c = Controller(new GuestAccess(true, true, new[] { 1, 2 }), mediator, new Claim("role", "Guest"));

            await c.List(null, null, 0, propertyIds: new List<int> { 1, -1 });

            Assert.NotNull(sent);
            Assert.Equal(new[] { -1 }, sent!.Access.PropertyIds);
            Assert.True(sent.Access.CanEdit);
        }

        [Fact]
        public async Task DemoGuestLogin_CanUploadFiles_ForTheDemoPropertyOnly()
        {
            var mediator = new Mock<IMediator>();
            AddGuestFileCommand? sent = null;
            mediator.Setup(m => m.Send(It.IsAny<AddGuestFileCommand>(), It.IsAny<CancellationToken>()))
                .Callback<IRequest<string>, CancellationToken>((cmd, _) => sent = (AddGuestFileCommand)cmd).ReturnsAsync("f1");
            var c = Controller(GuestAccess.None, mediator, new Claim("role", "Guest"));

            Assert.IsType<OkObjectResult>(await c.AddDocument(5, Upload(), "Passport", default));
            Assert.Equal(new[] { -1 }, sent!.Access.PropertyIds);
        }

        [Fact]
        public async Task Documents_AreNeverCachedOrSniffed()
        {
            var mediator = new Mock<IMediator>();
            mediator.Setup(m => m.Send(It.IsAny<GetGuestFileQuery>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new GuestFileContent(new byte[] { 1 }, "application/pdf", "a.pdf"));
            var c = Controller(new GuestAccess(true, false, new[] { 1 }), mediator);

            Assert.Equal("a.pdf", Assert.IsType<FileContentResult>(await c.Document(5, "x", default)).FileDownloadName);
            Assert.Equal("no-store", c.Response.Headers["Cache-Control"]);
            Assert.Equal("nosniff", c.Response.Headers["X-Content-Type-Options"]);
        }
    }
}
