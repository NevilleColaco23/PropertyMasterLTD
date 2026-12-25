using PropertyMaster.Infrastructure.Authentication.Core.Model;

namespace PropertyMaster.Infrastructure.Authentication.Core.Services;

public interface IUserService
{
    /// <summary>Signs in with a password. The demo guest is refused here, like a wrong password: see <see cref="SignInGuestAsync"/>.</summary>
    /// <remarks>With two-step login on, the answer is TwoFactorRequired with a ticket and no token: see <see cref="SignInWithCodeAsync"/>.</remarks>
    Task<(MySignInResult result, SignInData? data)> SignIn(string username, string password);

    /// <summary>The second step: the ticket of a correct password, and a code of the authenticator app or a recovery code.</summary>
    Task<(MySignInResult result, SignInData? data)> SignInWithCodeAsync(string? ticket, string? code);

    /// <summary>
    /// Only whether the password is right, and whose it is, checked and counted like a sign-in. A user with two-step
    /// login gets Success too. For someone who is signed in already.
    /// </summary>
    Task<(MySignInResult result, int? userId)> CheckPasswordAsync(string username, string password);

    /// <summary>
    /// Signs in the demo guest for the guest-login button, without a password. A temporary lock is cleared. Refused for
    /// any other account, while the guest login is switched off, and when an admin has deactivated the guest.
    /// </summary>
    Task<(MySignInResult result, SignInData? data)> SignInGuestAsync(string email);

    /// <summary>
    /// Whether the password is the right one for this user, checked like a sign-in (including the lock-out after
    /// repeated failures) but without signing anyone in. For actions that ask a signed-in user to prove it is really them.
    /// </summary>
    Task<bool> ConfirmPasswordAsync(int userId, string username, string password);
    /// <summary>
    /// A new access token and current user data for a session being refreshed. Null when the user no longer exists,
    /// is not activated, or is locked or deactivated.
    /// </summary>
    Task<SignInData?> RefreshSignInAsync(int userId);

    Task<(SignUpResult result, SignUpResultData? data)> SignUp(string username, string email, string password, string phoneNumber, string? propertyCode = null);
    Task<(bool success, string message)> ConfirmEmail(int userId, string token);
    Task<(bool success, string message)> ResendActivationEmail(string email);

    /// <summary>
    /// Ensures the guest demo user exists with a confirmed email and demo property access.
    /// Creates the user automatically on first call — idempotent, safe to call every login.
    /// </summary>
    Task EnsureGuestUserAsync(string email, string password, int demoPropertyId);
}
