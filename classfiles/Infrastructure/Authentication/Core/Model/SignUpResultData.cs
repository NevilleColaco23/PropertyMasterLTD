
namespace PropertyMaster.Infrastructure.Authentication.Core.Model
{
    public class SignUpResultData
    {
        /// <summary>The new user's id; 0 when the address already had an account (nothing was created).</summary>
        public int UserId { get; init; }
        public string? Email { get; init; }

        /// <summary>Names of the properties found for the entered codes. Access to them waits for a system admin's approval.</summary>
        public List<string> LinkedProperties { get; init; } = new();

        /// <summary>Entered property codes that match no active property (so no access was given for them).</summary>
        public List<string> UnknownPropertyCodes { get; init; } = new();
    }
}
