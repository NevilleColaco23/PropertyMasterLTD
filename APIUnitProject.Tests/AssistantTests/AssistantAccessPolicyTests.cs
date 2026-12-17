using PropertyMaster.Application.AdminSettings;
using PropertyMaster.Application.Assistant;

namespace APIUnitProject.Tests.AssistantTests
{
    /// <summary>The rule behind the "Assistant" feature: master switch, demo guest switch, per-user flag, end date and daily limits.</summary>
    public class AssistantAccessPolicyTests
    {
        private static readonly DateOnly Today = new(2026, 12, 17);
        private static readonly AssistantCaller User = new(7, false);
        private static readonly AssistantCaller Guest = new(99, true);

        private readonly FakeClock _clock = new();
        private readonly FakeUsageStore _usage = new();
        private readonly FakeAccessStore _access = new();

        private AssistantAccessPolicy Policy(bool master = true, bool guest = true, int guestLimit = 5, int userLimit = 20) =>
            new(Settings.With(master, guest, guestLimit, userLimit).Object, _access, _usage, _clock);

        private void Enable(int userId, DateTime? until = null, int? limit = null) =>
            _access.Items[userId] = new AssistantUserAccess(userId, true, until, limit);

        [Fact]
        public async Task Everything_is_off_by_default_for_everyone()
        {
            Assert.Equal(AssistantAccessStatus.Disabled, (await Policy(master: false).CheckAsync(User)).Status);
            Assert.Equal(AssistantAccessStatus.Disabled, (await Policy(master: false).CheckAsync(Guest)).Status);
            // the catalog really ships "off"
            Assert.False(AppSettingKeys.Find(AppSettingKeys.AssistantEnabled)!.DefaultValue);
            Assert.False(AppSettingKeys.Find(AppSettingKeys.AssistantGuestEnabled)!.DefaultValue);
        }

        [Fact]
        public async Task Master_switch_off_blocks_even_an_enabled_user_and_the_guest()
        {
            Enable(7);
            var policy = Policy(master: false, guest: true);

            Assert.Equal(AssistantAccessStatus.Disabled, (await policy.CheckAsync(User)).Status);
            Assert.Equal(AssistantAccessStatus.Disabled, (await policy.CheckAsync(Guest)).Status);
        }

        [Fact]
        public async Task Demo_guest_needs_the_guest_switch()
        {
            Assert.Equal(AssistantAccessStatus.GuestDisabled, (await Policy(guest: false).CheckAsync(Guest)).Status);
            Assert.True((await Policy(guest: true).CheckAsync(Guest)).IsAllowed);
        }

        [Fact]
        public async Task Guest_switch_does_not_open_the_assistant_to_real_users()
        {
            Assert.Equal(AssistantAccessStatus.NotEnabled, (await Policy(guest: true).CheckAsync(User)).Status);
        }

        [Fact]
        public async Task User_without_a_flag_or_with_the_flag_off_is_refused()
        {
            Assert.Equal(AssistantAccessStatus.NotEnabled, (await Policy().CheckAsync(User)).Status);

            _access.Items[7] = new AssistantUserAccess(7, false, null, null);
            Assert.Equal(AssistantAccessStatus.NotEnabled, (await Policy().CheckAsync(User)).Status);
        }

        [Fact]
        public async Task User_with_the_flag_on_is_allowed()
        {
            Enable(7);
            var result = await Policy().CheckAsync(User);

            Assert.True(result.IsAllowed);
            Assert.Equal(20, result.Limit);
            Assert.Equal(20, result.Remaining);
        }

        [Fact]
        public async Task The_demo_guest_ignores_the_per_user_flag_of_its_own_account()
        {
            // The guest account id has no flag and still works through the guest switch alone
            Assert.True((await Policy(guest: true).CheckAsync(Guest)).IsAllowed);
        }

        [Fact]
        public async Task End_date_is_the_last_day_of_access_and_after_it_the_user_is_expired()
        {
            Enable(7, until: new DateTime(2026, 12, 17));            // today
            Assert.True((await Policy().CheckAsync(User)).IsAllowed);

            _clock.Now = new DateTimeOffset(2026, 12, 17, 23, 59, 0, TimeSpan.Zero); // still the last day
            Assert.True((await Policy().CheckAsync(User)).IsAllowed);

            _clock.Now = new DateTimeOffset(2026, 12, 18, 0, 0, 1, TimeSpan.Zero);   // the day after
            Assert.Equal(AssistantAccessStatus.Expired, (await Policy().CheckAsync(User)).Status);
        }

        [Fact]
        public async Task An_end_date_in_the_past_is_expired()
        {
            Enable(7, until: new DateTime(2026, 12, 1));
            Assert.Equal(AssistantAccessStatus.Expired, (await Policy().CheckAsync(User)).Status);
        }

        [Fact]
        public async Task No_end_date_never_expires()
        {
            Enable(7, until: null);
            _clock.Now = new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero);
            Assert.True((await Policy().CheckAsync(User)).IsAllowed);
        }

        [Fact]
        public async Task User_uses_the_admin_settings_limit_when_they_have_no_own_limit()
        {
            Enable(7);
            _usage.Set(AssistantUsageKey.ForUser(7), Today, 2);

            var result = await Policy(userLimit: 3).CheckAsync(User);
            Assert.True(result.IsAllowed);
            Assert.Equal(1, result.Remaining);

            _usage.Set(AssistantUsageKey.ForUser(7), Today, 3);
            Assert.Equal(AssistantAccessStatus.LimitReached, (await Policy(userLimit: 3).CheckAsync(User)).Status);
        }

        [Fact]
        public async Task A_per_user_limit_overrides_the_admin_settings_default()
        {
            Enable(7, limit: 1);
            _usage.Set(AssistantUsageKey.ForUser(7), Today, 1);

            // the default would still allow it (20), the user's own limit of 1 does not
            Assert.Equal(AssistantAccessStatus.LimitReached, (await Policy(userLimit: 20).CheckAsync(User)).Status);
        }

        [Fact]
        public async Task A_per_user_limit_can_be_higher_than_the_default()
        {
            Enable(7, limit: 50);
            _usage.Set(AssistantUsageKey.ForUser(7), Today, 30);
            Assert.True((await Policy(userLimit: 20).CheckAsync(User)).IsAllowed);
        }

        [Fact]
        public async Task A_limit_of_zero_means_no_messages()
        {
            Enable(7, limit: 0);
            Assert.Equal(AssistantAccessStatus.LimitReached, (await Policy().CheckAsync(User)).Status);
        }

        [Fact]
        public async Task Users_do_not_share_their_counters()
        {
            Enable(7);
            Enable(8);
            _usage.Set(AssistantUsageKey.ForUser(7), Today, 20);

            Assert.Equal(AssistantAccessStatus.LimitReached, (await Policy().CheckAsync(User)).Status);
            Assert.True((await Policy().CheckAsync(new AssistantCaller(8, false))).IsAllowed);
        }

        [Fact]
        public async Task The_counter_starts_again_the_next_utc_day()
        {
            Enable(7);
            _usage.Set(AssistantUsageKey.ForUser(7), Today, 20);
            Assert.Equal(AssistantAccessStatus.LimitReached, (await Policy().CheckAsync(User)).Status);

            _clock.Now = new DateTimeOffset(2026, 12, 18, 0, 0, 5, TimeSpan.Zero);
            Assert.True((await Policy().CheckAsync(User)).IsAllowed);
        }

        [Fact]
        public async Task Guest_limit_is_one_total_for_every_visitor_not_per_visitor()
        {
            var policy = Policy(guestLimit: 5);
            // The same one guest account: whoever sends the message, it is the same "guest" counter
            Assert.Equal("guest", AssistantUsageKey.For(new AssistantCaller(99, true)));
            Assert.Equal("guest", AssistantUsageKey.For(new AssistantCaller(12345, true)));

            for (var i = 0; i < 5; i++)
                Assert.True(await _usage.TryConsumeAsync(AssistantUsageKey.For(Guest), Today, 5));

            var result = await policy.CheckAsync(Guest);
            Assert.Equal(AssistantAccessStatus.GuestLimitReached, result.Status);
            Assert.Equal(0, result.Remaining);
        }

        [Fact]
        public async Task Guest_default_is_five_messages_a_day_in_total()
        {
            Assert.Equal(5, AppSettingKeys.Find(AppSettingKeys.AssistantGuestDailyLimit)!.IntDefault);
            Assert.Equal(20, AppSettingKeys.Find(AppSettingKeys.AssistantUserDailyLimit)!.IntDefault);

            _usage.Set(AssistantUsageKey.Guest, Today, 4);
            var result = await Policy(guestLimit: 5).CheckAsync(Guest);
            Assert.True(result.IsAllowed);
            Assert.Equal(1, result.Remaining);
        }

        [Fact]
        public async Task Guest_limit_follows_the_admin_setting()
        {
            _usage.Set(AssistantUsageKey.Guest, Today, 5);
            Assert.Equal(AssistantAccessStatus.GuestLimitReached, (await Policy(guestLimit: 5).CheckAsync(Guest)).Status);
            Assert.True((await Policy(guestLimit: 6).CheckAsync(Guest)).IsAllowed);
        }

        [Fact]
        public async Task Guest_messages_do_not_use_up_a_real_users_messages()
        {
            Enable(7);
            _usage.Set(AssistantUsageKey.Guest, Today, 5);
            Assert.True((await Policy().CheckAsync(User)).IsAllowed);
        }
    }
}
