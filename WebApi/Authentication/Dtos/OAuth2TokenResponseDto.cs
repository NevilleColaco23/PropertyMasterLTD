using System.Text.Json.Serialization;

namespace PropertyMaster.WebApi.Authentication.Dtos
{
    public class OAuth2TokenResponseDto
    {
        [JsonPropertyName("access_token")]
        public string AccessToken { get; set; } 

        [JsonPropertyName("token_type")]
        public string TokenType { get; set; }

        [JsonPropertyName("expires_in")]
        public int ExpiresIn { get; set; }
    }
}
