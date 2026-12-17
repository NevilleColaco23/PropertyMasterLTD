using Moq;
using PropertyMaster.Domain.UserActivity;
using PropertyMaster.Infrastructure.Authentication.Core.Model;

namespace APIUnitProject.Tests.AuthTests
{
    public class RefreshTokenServiceTests
    {
        private readonly RefreshTokenHarness _h = new();

        [Fact]
        public async Task Issue_StoresOnlyTheHashOfA64ByteRandomValue()
        {
            var issued = await _h.LogIn();

            Assert.Equal(86, issued.Value.Length); // 64 bytes, base64url without padding
            Assert.DoesNotContain('.', issued.Value); // not a JWT
            var record = Assert.Single(_h.Store.Tokens);
            Assert.NotEqual(issued.Value, record.TokenHash);
            Assert.Equal(64, record.TokenHash.Length);
            Assert.Equal("1.2.3.4", record.CreatedByIp);
            Assert.Equal(_h.Clock.Time.UtcDateTime.AddDays(7), record.ExpiresAt);
        }

        [Fact]
        public async Task Rotate_IssuesANewTokenInTheSameFamily_AndRevokesTheOld()
        {
            var first = await _h.LogIn();

            var session = await _h.Rotate(first.Value);

            Assert.NotNull(session);
            Assert.NotEqual(first.Value, session!.RefreshToken.Value);
            var old = _h.Record(first.Value);
            var next = _h.Record(session.RefreshToken.Value);
            Assert.NotNull(old.RevokedAt);
            Assert.Equal(next.TokenHash, old.ReplacedByHash);
            Assert.Null(next.RevokedAt);
            Assert.Equal(old.FamilyId, next.FamilyId);
            _h.VerifySecurityEvents(Times.Never());
        }

        [Fact]
        public async Task Reuse_OfARotatedToken_RevokesTheWholeFamily_AndLogsASecurityEventWithoutTheToken()
        {
            var first = await _h.LogIn();
            var second = (await _h.Rotate(first.Value))!.RefreshToken;
            var otherDevice = await _h.LogIn();
            UserActivityLog? logged = null;
            _h.ActivityLog.Setup(w => w.WriteAsync(It.IsAny<UserActivityLog>(), It.IsAny<CancellationToken>()))
                .Callback<UserActivityLog, CancellationToken>((a, _) => logged = a)
                .Returns(Task.CompletedTask);

            Assert.Null(await _h.Rotate(first.Value));

            Assert.NotNull(_h.Record(second.Value).RevokedAt);
            Assert.Null(await _h.Rotate(second.Value));
            Assert.Null(_h.Record(otherDevice.Value).RevokedAt); // another login is another family
            Assert.NotNull(logged);
            Assert.Equal(7, logged!.UserId);
            var text = System.Text.Json.JsonSerializer.Serialize(logged);
            foreach (var secret in new[] { first.Value, second.Value, _h.Record(first.Value).TokenHash })
                Assert.DoesNotContain(secret, text);
        }

        [Fact]
        public async Task ExpiredToken_IsRefused()
        {
            var first = await _h.LogIn();
            _h.Clock.Advance(TimeSpan.FromDays(7));

            Assert.Null(await _h.Rotate(first.Value));
            Assert.Single(_h.Store.Tokens);
        }

        [Fact]
        public async Task RegularUse_CannotExtendASessionPast30DaysFromLogin()
        {
            var start = _h.Clock.Time.UtcDateTime;
            var token = await _h.LogIn();

            for (var day = 6; day < 30; day += 6)
            {
                _h.Clock.Time = new DateTimeOffset(start.AddDays(day));
                token = (await _h.Rotate(token.Value))!.RefreshToken;
            }

            Assert.Equal(start.AddDays(30), token.ExpiresAt); // day 24 + 7 is capped
            _h.Clock.Time = new DateTimeOffset(start.AddDays(30));
            Assert.Null(await _h.Rotate(token.Value));
        }

        [Fact]
        public async Task Logout_RevokesTheFamily_AndPresentingItAgainIsNotReportedAsTheft()
        {
            var first = await _h.LogIn();
            var second = (await _h.Rotate(first.Value))!.RefreshToken;

            await _h.Service.RevokeSessionAsync(second.Value);

            Assert.All(_h.Store.Tokens, t => Assert.NotNull(t.RevokedAt));
            Assert.Null(await _h.Rotate(second.Value));
            _h.VerifySecurityEvents(Times.Never());
        }

        [Fact]
        public async Task PasswordChange_ChangesTheSecurityStamp_AndEndsTheSession()
        {
            var first = await _h.LogIn();

            Assert.Null(await _h.Rotate(first.Value, stamp: "stamp-after-password-change"));

            Assert.All(_h.Store.Tokens, t => Assert.NotNull(t.RevokedAt));
        }

        [Fact]
        public async Task RevokeAllForUser_EndsEveryFamilyOfThatUserOnly()
        {
            var phone = await _h.LogIn("7");
            var laptop = await _h.LogIn("7");
            var someoneElse = await _h.LogIn("8");

            await _h.Service.RevokeAllForUserAsync("7");

            Assert.Null(await _h.Rotate(phone.Value));
            Assert.Null(await _h.Rotate(laptop.Value));
            Assert.NotNull(await _h.Rotate(someoneElse.Value));
        }

        [Fact]
        public async Task UserWhoMayNoLongerSignIn_IsRefused()
        {
            var first = await _h.LogIn();

            var session = await _h.Service.RotateAsync(first.Value, null, _ => Task.FromResult<SignInData?>(null));

            Assert.Null(session);
            Assert.NotNull(_h.Record(first.Value).RevokedAt);
        }

        [Fact]
        public async Task LogoutDuringARotation_LeavesNoUsableToken()
        {
            var first = await _h.LogIn();
            _h.Store.AfterInsert = () => _h.Service.RevokeSessionAsync(first.Value);

            Assert.Null(await _h.Rotate(first.Value));

            Assert.All(_h.Store.Tokens, t => Assert.NotNull(t.RevokedAt));
        }

        [Fact]
        public async Task UnknownToken_IsRefused()
        {
            Assert.Null(await _h.Rotate("not-a-token"));
        }
    }
}
