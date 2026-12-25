using System.Text;
using MongoDB.Bson;
using PropertyMaster.Infrastructure.Authentication.TwoFactor;

namespace APIUnitProject.Tests.AuthTests
{
    public class TwoFactorServiceTests
    {
        private readonly TwoFactorHarness _h = new();
        private Task<TwoFactorCheck> Check(string code, string? ticket = null) => _h.Service.CheckAsync(_h.User, code, ticket);

        [Theory] // RFC 6238, appendix B (the last 6 of its 8 digits)
        [InlineData(59, "287082")]
        [InlineData(1111111109, "081804")]
        [InlineData(1111111111, "050471")]
        [InlineData(1234567890, "005924")]
        [InlineData(2000000000, "279037")]
        [InlineData(20000000000, "353130")]
        public void TheCodes_AreThoseOfTheStandard(long seconds, string code) =>
            Assert.Equal(code, Totp.Code(Encoding.ASCII.GetBytes("12345678901234567890"), Totp.StepAt(DateTimeOffset.FromUnixTimeSeconds(seconds))));

        [Theory] // RFC 4648
        [InlineData("f", "MY")]
        [InlineData("fooba", "MZXW6YTB")]
        [InlineData("foobar", "MZXW6YTBOI")]
        public void TheKey_IsWrittenInBase32(string data, string text) => Assert.Equal(text, Totp.Base32(Encoding.ASCII.GetBytes(data)));

        [Fact]
        public async Task ItIsOffUntilTheFirstCodeIsAccepted()
        {
            var setup = await _h.Service.StartSetupAsync(_h.User);
            Assert.StartsWith("otpauth://totp/Property%20Master%3Aowner%40example.test?secret=" + setup!.Key + "&issuer=Property%20Master", setup.Uri);
            Assert.False(await _h.Service.IsEnabledAsync(7));
            Assert.Equal(TwoFactorCheck.Wrong, (await _h.Service.FinishSetupAsync(_h.User, _h.WrongCode())).result);
            Assert.False(await _h.Service.IsEnabledAsync(7));

            var (result, codes) = await _h.Service.FinishSetupAsync(_h.User, _h.Code());

            Assert.Equal(TwoFactorCheck.Accepted, result);
            Assert.Equal(10, codes.Distinct().Count());
            Assert.Equal(new TwoFactorStatus(true, true, 10), await _h.Service.StatusAsync(7));
        }

        [Fact]
        public async Task ASetup_EndsAfterFifteenMinutes_AndCantReplaceOneThatIsOn()
        {
            await _h.Service.StartSetupAsync(_h.User);
            _h.Clock.Advance(TimeSpan.FromMinutes(16));
            Assert.Equal(TwoFactorCheck.StartAgain, (await _h.Service.FinishSetupAsync(_h.User, _h.Code())).result);

            await _h.SwitchOn();
            Assert.Null(await _h.Service.StartSetupAsync(_h.User));
            Assert.Equal(TwoFactorCheck.StartAgain, (await _h.Service.FinishSetupAsync(_h.User, _h.Code())).result);
            Assert.True(await _h.Service.IsEnabledAsync(7));
        }

        [Theory]
        [InlineData(-2, false)]
        [InlineData(-1, true)]
        [InlineData(0, true)]
        [InlineData(1, true)]
        [InlineData(2, false)]
        public async Task ACode_MayBeOneStepEarlyOrLate_NotMore(int steps, bool accepted)
        {
            await _h.SwitchOn();
            Assert.Equal(accepted ? TwoFactorCheck.Accepted : TwoFactorCheck.Wrong, await Check(_h.Code(steps)));
        }

        [Fact]
        public async Task AnAppCode_WorksOnce_AlsoTheOneThatSwitchedItOn()
        {
            await _h.Service.StartSetupAsync(_h.User);
            var first = _h.Code();
            await _h.Service.FinishSetupAsync(_h.User, first);
            Assert.Equal(TwoFactorCheck.Wrong, await Check(first));

            _h.Clock.Advance(TimeSpan.FromMinutes(2));
            var code = _h.Code();
            Assert.Equal(TwoFactorCheck.Accepted, await Check($" {code[..3]} {code[3..]} "));
            Assert.Equal(TwoFactorCheck.Wrong, await Check(code));
            Assert.Equal(TwoFactorCheck.Wrong, await Check(_h.Code(-1))); // an older one either
        }

        [Fact]
        public async Task ARecoveryCode_WorksOnce_HoweverItIsTyped()
        {
            var codes = await _h.SwitchOn();
            Assert.Equal(TwoFactorCheck.Accepted, await Check(codes[0].ToLowerInvariant().Replace("-", " ")));
            Assert.Equal(TwoFactorCheck.Wrong, await Check(codes[0]));
            Assert.Equal(9, (await _h.Service.StatusAsync(7)).RecoveryCodesLeft);
        }

        [Fact]
        public async Task NewRecoveryCodes_ReplaceTheOldOnes()
        {
            var old = await _h.SwitchOn();
            await Check(old[0]);
            var codes = await _h.Service.NewRecoveryCodesAsync(7);

            Assert.Equal(10, (await _h.Service.StatusAsync(7)).RecoveryCodesLeft);
            Assert.Equal(TwoFactorCheck.Wrong, await Check(old[1]));
            Assert.Equal(TwoFactorCheck.Accepted, await Check(codes![1]));
            Assert.Null(await _h.Service.NewRecoveryCodesAsync(8));
        }

        [Fact]
        public async Task FiveWrongCodes_LockTheAccount_AlsoForARightCode()
        {
            var codes = await _h.SwitchOn();
            _h.User.AccessFailedCount = 1; // a wrong password before
            for (var i = 0; i < 3; i++) Assert.Equal(TwoFactorCheck.Wrong, await Check(i == 0 ? "ABCDE-FGHJK" : _h.WrongCode()));
            Assert.Equal(TwoFactorCheck.LockedOut, await Check(""));

            Assert.InRange(_h.User.LockoutEnd!.Value - DateTimeOffset.UtcNow, TimeSpan.FromMinutes(14), TimeSpan.FromMinutes(15));
            Assert.Equal(TwoFactorCheck.LockedOut, await Check(_h.Code()));
            Assert.Equal(TwoFactorCheck.LockedOut, await Check(codes[0]));
            Assert.Equal(10, (await _h.Service.StatusAsync(7)).RecoveryCodesLeft);
        }

        [Fact]
        public async Task ARightCode_ClearsTheCount()
        {
            await _h.SwitchOn();
            for (var i = 0; i < 4; i++) await Check(_h.WrongCode());
            Assert.Equal(TwoFactorCheck.Accepted, await Check(_h.Code()));
            Assert.Equal(0, _h.User.AccessFailedCount);
        }

        [Fact]
        public async Task ATicket_LivesFiveMinutes_AndWorksForOneAcceptedCode()
        {
            var codes = await _h.SwitchOn();
            var text = _h.Service.CreateTicket(_h.User);
            var ticket = _h.Service.ReadTicket(text)!;
            Assert.Equal((7, "stamp"), (ticket.UserId, ticket.Stamp));
            Assert.Null(_h.Service.ReadTicket(text + "x"));
            Assert.Null(_h.Service.ReadTicket("not a ticket"));

            Assert.Equal(TwoFactorCheck.Wrong, await Check(_h.WrongCode(), ticket.Id)); // a wrong code doesn't use it up
            Assert.Equal(TwoFactorCheck.Accepted, await Check(_h.Code(), ticket.Id));
            Assert.Equal(TwoFactorCheck.StartAgain, await Check(codes[0], ticket.Id));
            Assert.Equal(TwoFactorCheck.Accepted, await Check(codes[0], _h.Service.ReadTicket(_h.Service.CreateTicket(_h.User))!.Id));

            _h.Clock.Advance(TimeSpan.FromMinutes(5));
            Assert.Null(_h.Service.ReadTicket(text));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("not base64 !")]
        [InlineData("c2hvcnQ=")]
        [InlineData(TwoFactorHarness.OtherSecret)]
        public async Task WithoutTheRightSecret_NobodyCanSwitchItOn_AndOnlyRecoveryCodesWork(string? secret)
        {
            var codes = await _h.SwitchOn();
            var other = _h.With(secret);

            Assert.Equal(new TwoFactorStatus(true, false, 10), await other.StatusAsync(7));
            Assert.Null(await other.StartSetupAsync(new() { Id = 8, Email = "new@example.test" }));
            Assert.True(await other.IsEnabledAsync(7));
            Assert.Equal(TwoFactorCheck.AppCodesUnavailable, await other.CheckAsync(_h.User, _h.Code()));
            Assert.Equal(0, _h.User.AccessFailedCount); // not the user's fault
            Assert.Equal(TwoFactorCheck.Accepted, await other.CheckAsync(_h.User, codes[0]));
        }

        [Fact]
        public async Task WhatIsStoredAndLogged_HoldsNoKeyOrCode()
        {
            var setup = await _h.Service.StartSetupAsync(_h.User);
            var typed = new List<string> { _h.Code() };
            var codes = (await _h.Service.FinishSetupAsync(_h.User, typed[0])).recoveryCodes;
            _h.Clock.Advance(TimeSpan.FromMinutes(2));
            typed.Add(_h.WrongCode());
            await Check(typed[1]);
            await _h.With(null).CheckAsync(_h.User, _h.Code());

            var secrets = codes.Concat(codes.Select(c => c.Replace("-", ""))).Append(setup!.Key).ToList();
            var stored = _h.Store.Logins[7].ToBsonDocument().ToString();
            var log = string.Join("\n", _h.Log.Lines);
            Assert.All(secrets, s => { Assert.DoesNotContain(s, stored); Assert.DoesNotContain(s, log); });
            Assert.All(typed.Concat(_h.Store.Logins[7].RecoveryHashes).Append(_h.Store.Logins[7].Key), s => Assert.DoesNotContain(s, log));
        }

        [Fact]
        public async Task AKey_CantBeReadForAnotherUser()
        {
            await _h.SwitchOn();
            Assert.Null(TwoFactorHarness.Protector(TwoFactorHarness.Secret).Unprotect(8, _h.Store.Logins[7].Key));
        }

        [Fact]
        public async Task TurningItOff_RemovesEverything()
        {
            await _h.SwitchOn();
            Assert.True(await _h.Service.TurnOffAsync(7));
            Assert.Empty(_h.Store.Logins);
            Assert.False(await _h.Service.TurnOffAsync(7));
            Assert.Equal(TwoFactorCheck.StartAgain, await Check("123456")); // a login that was waiting for a code is never let through
        }
    }
}
