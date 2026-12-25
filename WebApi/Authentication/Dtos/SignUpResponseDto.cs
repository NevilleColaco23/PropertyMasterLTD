namespace PropertyMaster.Infrastructure.Authentication.Dtos
{
    public class SignUpResponseDto
    {
        public string? Email { get; init; } = null!;

        /// <summary>Names of the properties found for the entered codes. Access to them waits for a system admin's approval.</summary>
        public List<string> LinkedProperties { get; init; } = new();

        /// <summary>Entered property codes that match no active property.</summary>
        public List<string> UnknownPropertyCodes { get; init; } = new();
    }
}
