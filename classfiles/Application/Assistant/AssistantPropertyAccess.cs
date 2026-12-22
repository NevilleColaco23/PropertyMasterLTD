namespace PropertyMaster.Application.Assistant;

/// <summary>
/// The one property check every assistant tool uses: a property is allowed only if it is one of the properties the caller
/// may work with (their own, or only the demo property for the demo guest). Always read on the server, never from the client.
/// </summary>
public static class AssistantPropertyAccess
{
    public const string RefusalMessage = "You do not have access to this property.";

    public static async Task<bool> IsAllowedAsync(this IAssistantCallerContext caller, int propertyId, CancellationToken ct = default) =>
        (await caller.AllowedPropertyIdsAsync(ct)).Contains(propertyId);
}
