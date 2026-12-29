using System.Text.RegularExpressions;
using MongoDB.Bson;
using PropertyMaster.Application;
using PropertyMaster.Application.DataQueries;

namespace APIUnitProject.Tests.ApplicationTests.DataQueries
{
    /// <summary>What the Query Builder must never offer, to anybody. A new catalog field that breaks this fails here.</summary>
    public class DataQueryPrivacyTests
    {
        /// <summary>The only data the catalog may read. Not tokens, two-step login, emails, files, posts or settings.</summary>
        private static readonly string[] AllowedCollections =
        {
            MongoCollections.BookingsCollection, MongoCollections.GuestsCollection, MongoCollections.RoomCollection, MongoCollections.StaffCollection,
            MongoCollections.RoomBlocksCollection, MongoCollections.PropertyCollection
        };

        /// <summary>And these only for system admins.</summary>
        private static readonly string[] AdminCollections =
        {
            MongoCollections.UsersCollection, MongoCollections.MenuPermissionsCollection, MongoCollections.UserActivityLogsCollection
        };

        /// <summary>Parts of the names of stored fields that hold identity papers, birth details, secrets, logs, texts and files.</summary>
        private static readonly Regex Forbidden = new(
            "idnumber|idproof|idtype|iddocument|identity|passport|licen[cs]e|visa|aadha+r|birth|dob$|password|passwd|pwd|(?<!time)stamp$|secret|twofactor|twostep|totp|otp$|recovery|backupcode|token|apikey|encrypt|hash|salt"
            + "|outbox|html|subject|body|snapshot|oldvalue|newvalue|before$|after$|audit|^log$|^logs$|photo|file|attachment|image|logourl|post$|posts|settings?$"
            + "|^ip|ipaddress|useragent|browser|device|session|metadata|stack|trace|exception|error", RegexOptions.IgnoreCase);

        /// <summary>Every stored field and collection an expression or a stage reads, at any depth.</summary>
        private static IEnumerable<string> Reads(BsonValue value) => value switch
        {
            BsonString s when s.AsString.StartsWith('$') && !s.AsString.StartsWith("$$") => new[] { s.AsString[1..] },
            BsonArray list => list.SelectMany(Reads),
            BsonDocument document => document.SelectMany(e => Reads(e.Value)),
            _ => Array.Empty<string>()
        };

        private static bool IsForbidden(DataField field) =>
            Reads(field.Expression)
            // It only says yes or no, from a list of ids: see TheTwoStepLogin_IsOnlyAYesOrNo
            .Append(field.Key == "twoStepLogin" ? "" : field.Key).Any(path => path.Split('.').Any(part => Forbidden.IsMatch(part)));

        [Fact]
        public void NoCatalogField_PointsToForbiddenData() => Assert.All(DataQueryCatalog.DataSets.SelectMany(s => s.Fields), field =>
        {
            Assert.NotEmpty(Reads(field.Expression));
            Assert.False(IsForbidden(field), $"{field.Key} reads {string.Join(", ", Reads(field.Expression))}, which nobody may query.");
        });

        [Fact]
        public void TheTwoStepLogin_IsOnlyAYesOrNo()
        {
            var field = DataQueryCatalog.DataSets.Single(s => s.Key == "users").Fields.Single(f => f.Key == "twoStepLogin");
            Assert.Equal(DataFieldType.Boolean, field.Type);
            Assert.Equal(new[] { "_id" }, Reads(field.Expression));
        }

        [Fact]
        public void NoDataSet_ReadsAnotherCollection()
        {
            Assert.All(DataQueryCatalog.DataSets, s => Assert.Contains(s.Collection, s.Page == DataQueryCatalog.SystemAdminsOnly ? AdminCollections : AllowedCollections));
            Assert.All(DataQueryCatalog.DataSets.SelectMany(s => s.Fields).Where(f => f.Lookup != null),
                f => Assert.Contains(f.Lookup!["$lookup"]["from"].AsString, AllowedCollections));
        }

        /// <summary>The check itself works, with the names the app really stores.</summary>
        [Theory]
        [InlineData("idNumber")]
        [InlineData("passportNumber")]
        [InlineData("dateOfBirth")]
        [InlineData("placeOfBirth")]
        [InlineData("Password")]
        [InlineData("SecurityStamp")]
        [InlineData("twoFactor.secret")]
        [InlineData("recoveryHashes")]
        [InlineData("tokenHash")]
        [InlineData("htmlBody")]
        [InlineData("log")]
        [InlineData("GuestSnapshot")]
        [InlineData("fileId")]
        [InlineData("PasswordHash")]
        [InlineData("ConcurrencyStamp")]
        [InlineData("EmailConfirmationTokenHash")]
        [InlineData("IPAddress")]
        [InlineData("ip")]
        [InlineData("UserAgent")]
        [InlineData("SessionId")]
        [InlineData("Metadata.field")]
        [InlineData("StackTrace")]
        [InlineData("ErrorMessage")]
        public void AForbiddenField_WouldBeFound(string stored) =>
            Assert.True(IsForbidden(new DataField("harmless", "Harmless", DataFieldType.Text, new BsonDocument("$ifNull", new BsonArray { "$firstName", "$" + stored }))));

        [Fact]
        public void PrivateFields_AreExactlyThese_AndCannotBeGroupedOrShownByDefault()
        {
            var found = DataQueryCatalog.DataSets.SelectMany(s => s.Fields.Where(f => f.Private != PrivateData.None).Select(f => (Set: s, Field: f))).ToList();
            Assert.Equal(new[]
            {
                "activity.message", "bookings.checkOutNotes", "bookings.remarks", "bookings.roomPreferences", "bookings.specialRequests",
                "guests.address", "guests.email", "guests.phone", "staff.email", "staff.phone", "users.email"
            }, found.Select(f => $"{f.Set.Key}.{f.Field.Key}").Order(StringComparer.Ordinal));
            Assert.All(found, f =>
            {
                Assert.False(f.Field.CanGroup);
                Assert.DoesNotContain(f.Field.Key, f.Set.DefaultColumns);
                Assert.DoesNotContain(f.Set.DefaultConditions, c => c.Field == f.Field.Key);
            });
        }
    }
}
