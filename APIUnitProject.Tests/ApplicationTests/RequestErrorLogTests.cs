using APIUnitProject.Tests.AuthTests;
using PropertyMaster.Application.Bookings.Commands;
using PropertyMaster.Application.Common.Behaviors;
using PropertyMaster.Application.Common.Exceptions;

namespace APIUnitProject.Tests.ApplicationTests
{
    /// <summary>A failed check-in must not leave the guest's details in the log.</summary>
    public class RequestErrorLogTests
    {
        private static async Task<string> LoggedFor(Exception failure)
        {
            var log = new ListLogger<CheckInBookingCommand>();
            var command = new CheckInBookingCommand("BK00000001", new CheckInBookingRequest { Guest = new CheckInGuestRequest { IdNumber = "ID-998877" } });

            await Assert.ThrowsAsync(failure.GetType(), () =>
                new ExceptionLoggingBehavior<CheckInBookingCommand, bool>(log).Handle(command, CancellationToken.None, () => throw failure));

            var line = Assert.Single(log.Lines);
            Assert.Contains(nameof(CheckInBookingCommand), line);
            Assert.DoesNotContain("ID-998877", line);
            Assert.DoesNotContain("Payload", line);
            return line;
        }

        [Fact]
        public async Task Exception_IsLoggedWithoutTheRequest()
            => Assert.Contains("database unreachable", await LoggedFor(new TimeoutException("database unreachable")));

        [Fact]
        public async Task ValidationError_IsLoggedWithTheFieldNamesOnly()
            => Assert.Contains("Invalid fields: Guest.IdNumber",
                await LoggedFor(new InputValidationException(("Guest.IdNumber", "'ID-998877' is not a valid ID number"))));
    }
}
