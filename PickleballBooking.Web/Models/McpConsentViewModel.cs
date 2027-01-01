namespace PickleballBooking.Web.Models;

public sealed record McpConsentViewModel(
    string ClientName,
    bool IncludesOfflineAccess,
    string PostUrl);

public sealed record McpAccessViewModel(bool HasActiveAuthorization);
