using System.Net;

namespace PropertyMaster.Infrastructure.Authentication.Core.Services;

/// <summary>The email with the link to choose a new password. The username was typed by a user, so it is HTML-encoded.</summary>
public static class PasswordResetEmail
{
    public const string Subject = "Reset your Property Master password";

    /// <summary>The EmailOutbox row type, also used for this email's per-address limit.</summary>
    public const string Type = "password-reset";

    public static string BuildHtml(string? username, string resetLink)
    {
        var name = WebUtility.HtmlEncode(username ?? string.Empty);
        var link = WebUtility.HtmlEncode(resetLink);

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
                                Reset your password
                            </h1>
                            <p style=""color: #555555; font-size: 16px; line-height: 1.6; margin: 20px 0;"">
                                Hi <strong>{name}</strong>,
                            </p>
                            <p style=""color: #555555; font-size: 14px; line-height: 1.6; margin: 20px 0;"">
                                Someone asked to reset the password of your Property Master account. Click the button below to choose a new one:
                            </p>
                            <table role=""presentation"" style=""margin: 30px auto;"">
                                <tr>
                                    <td align=""center"" style=""border-radius: 5px; background-color: #4CAF50;"">
                                        <a href=""{link}"" target=""_blank"" style=""display: inline-block; padding: 15px 30px; font-size: 16px; color: #ffffff; text-decoration: none; border-radius: 5px; font-weight: bold;"">
                                            Choose a new password
                                        </a>
                                    </td>
                                </tr>
                            </table>
                            <p style=""color: #888888; font-size: 12px; line-height: 1.6; margin: 20px 0;"">
                                Or copy and paste this link into your browser:
                            </p>
                            <p style=""color: #4CAF50; font-size: 12px; word-break: break-all; background-color: #f9f9f9; padding: 10px; border-radius: 4px;"">
                                {link}
                            </p>
                            <hr style=""border: none; border-top: 1px solid #eeeeee; margin: 30px 0;"">
                            <p style=""color: #888888; font-size: 12px; line-height: 1.6; margin: 10px 0;"">
                                <strong>Note:</strong> This link works once and expires in 1 hour.
                            </p>
                            <p style=""color: #888888; font-size: 12px; line-height: 1.6; margin: 10px 0;"">
                                If you did not ask for this, you can ignore this email: your password is unchanged. Do not share the link with anyone.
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
