using System.Net;

namespace PropertyMaster.Infrastructure.Authentication.Core.Services;

/// <summary>
/// Sent when someone signs up with an address that already has an activated account. The sign-up form answers
/// the same as for a new account (so it can't be used to find out who is registered); this email tells the owner.
/// </summary>
public static class AccountExistsEmail
{
    public const string Subject = "You already have a Property Master account";

    /// <summary>The EmailOutbox row type, also used for this email's per-address limit.</summary>
    public const string Type = "account-exists";

    public static string BuildHtml(string? username, string loginUrl)
    {
        var name = WebUtility.HtmlEncode(username ?? string.Empty);
        var link = WebUtility.HtmlEncode(loginUrl);

        return $@"<!DOCTYPE html>
<html>
<head>
    <meta charset=""utf-8"">
    <meta name=""viewport"" content=""width=device-width, initial-scale=1.0"">
    <title>{Subject}</title>
</head>
<body style=""margin: 0; padding: 0; font-family: Arial, sans-serif; background-color: #f4f4f4;"">
    <table role=""presentation"" style=""width: 100%; border-collapse: collapse;"">
        <tr>
            <td align=""center"" style=""padding: 40px 0;"">
                <table role=""presentation"" style=""width: 600px; border-collapse: collapse; background-color: #ffffff; border-radius: 8px; box-shadow: 0 2px 10px rgba(0,0,0,0.1);"">
                    <tr>
                        <td style=""padding: 40px 30px;"">
                            <h1 style=""color: #333333; margin: 0 0 20px 0; font-size: 24px; border-bottom: 3px solid #4CAF50; padding-bottom: 15px;"">
                                You already have an account
                            </h1>
                            <p style=""color: #555555; font-size: 16px; line-height: 1.6; margin: 20px 0;"">
                                Hi <strong>{name}</strong>,
                            </p>
                            <p style=""color: #555555; font-size: 14px; line-height: 1.6; margin: 20px 0;"">
                                Someone just tried to sign up for Property Master with this email address. It already has an account, so no new account was created and nothing has changed.
                            </p>
                            <table role=""presentation"" style=""margin: 30px auto;"">
                                <tr>
                                    <td align=""center"" style=""border-radius: 5px; background-color: #4CAF50;"">
                                        <a href=""{link}"" target=""_blank"" style=""display: inline-block; padding: 15px 30px; font-size: 16px; color: #ffffff; text-decoration: none; border-radius: 5px; font-weight: bold;"">
                                            Sign in
                                        </a>
                                    </td>
                                </tr>
                            </table>
                            <hr style=""border: none; border-top: 1px solid #eeeeee; margin: 30px 0;"">
                            <p style=""color: #888888; font-size: 12px; line-height: 1.6; margin: 10px 0;"">
                                If this wasn't you, you can ignore this email: your account and password are unchanged.
                            </p>
                            <p style=""color: #555555; font-size: 14px; line-height: 1.6; margin: 30px 0 0 0;"">
                                Best regards,<br>
                                <strong>Property Master Team</strong>
                            </p>
                        </td>
                    </tr>
                </table>
            </td>
        </tr>
    </table>
</body>
</html>";
    }
}
