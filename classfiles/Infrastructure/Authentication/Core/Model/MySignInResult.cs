namespace PropertyMaster.Infrastructure.Authentication.Core.Model;

// Used instead of Identity.SignInResult to avoid unnecessary coupling
// between authentication pipeline participants and Identity.
public enum MySignInResult
{
    Failed,
    Success,
    LockedOut,
    NotAllowed,

    /// <summary>The password is right, but nobody is signed in yet: a two-step code is needed.</summary>
    TwoFactorRequired,
    TwoFactorWrongCode,

    /// <summary>The ticket is too old, used, or not valid any more: start with the password again.</summary>
    TwoFactorExpired,
    TwoFactorAppCodesUnavailable
}
