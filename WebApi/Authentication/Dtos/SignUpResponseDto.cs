namespace PropertyMaster.Infrastructure.Authentication.Dtos
{
    public class SignUpResponseDto
    {
        public int UserId { get; init; }
        public string? Email { get; init; } = null!;

        /// <summary>Names of the properties the new user was given access to, from the property codes they entered.</summary>
        public List<string> LinkedProperties { get; init; } = new();

        /// <summary>Entered property codes that match no active property.</summary>
        public List<string> UnknownPropertyCodes { get; init; } = new();
    }
}
