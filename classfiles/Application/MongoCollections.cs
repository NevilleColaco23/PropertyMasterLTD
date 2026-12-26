namespace PropertyMaster.Application;

public static class MongoCollections
{
    public const string PropertyCollection = "Property";
    public const string UsersCollection = "Users";
    public const string SystemAdminsCollection = "SystemAdmins";
    public const string UsersPropertyMapCollection = "UsersPropertyMap";
    public const string KeyCounterCollection = "KeyCounter";
    public const string RoomCollection = "Room";
    public const string AccessLogCollection = "AccessLog";
    public const string MenuCollection = "Menus";
    public const string MenuPermissionsCollection = "MenuPermissions";
    public const string BookingsCollection = "Bookings";
    public const string BookingStatusesCollection = "BookingStatuses";   // master data: one row per booking status
    public const string SystemMessagesCollection = "systemMessages";
    public const string EmailOutboxCollection = "EmailOutbox";
    public const string RefreshTokensCollection = "RefreshTokens";
    public const string ApiTokensCollection = "ApiTokens";   // read-only API tokens (metadata only, never the token)
    // Two-step login, one document per user (_id = user id): encrypted key and hashed recovery codes. Not in Users,
    // because whole user documents are saved in several places and a field one of them doesn't know would be lost
    public const string TwoFactorLoginsCollection = "TwoFactorLogins";
    public const string TwoFactorKeyCheckCollection = "TwoFactorKeyCheck";   // tells whether TwoFactor:EncryptionKey is the right one
    public const string AuditLogsCollection = "AuditLogs";
    public const string PropertyAuditCollection = "PropertyAudit";
    public const string RoomAuditCollection = "RoomAudit";
    public const string RoomBlocksCollection = "RoomBlocks";
    public const string GuestsCollection = "Guests";
    public const string GuestFilesCollection = "GuestFiles";   // guest photos and documents (private, served only through the API)

    // Staff Master: staff (each can work at several properties) and the shared department and position lists
    public const string StaffCollection = "staff";
    public const string DepartmentsCollection = "Departments";
    public const string PositionsCollection = "Positions";

    // Dashboard collections
    public const string DashboardConfigurationsCollection = "DashboardConfigurations";
    public const string WidgetLibraryCollection = "WidgetLibrary";
    public const string DashboardTemplatesCollection = "DashboardTemplates";

    // User Activity Tracking
    public const string UserActivityLogsCollection = "UserActivityLogs";

    // Profile Feed
    public const string PostsCollection = "Posts";
    public const string PostFilesCollection = "PostFiles";    // Team Feed photos and PDFs (private, served only through the API)
    public const string NotificationsCollection = "Notifications";   // in-app notifications (the bell), one per recipient

    // Groups (post targeting)
    public const string GroupsCollection = "Groups";

    // System-wide settings (shared collection for various per-user/per-app settings documents)
    public const string SystemSettingsCollection = "SystemSettings";

    // How the app looks, one document per user (_id = user id)
    public const string UserThemesCollection = "UserThemes";
    public const string UserBackgroundPhotosCollection = "UserBackgroundPhotos";   // private, served only to that user through the API

    // Query Builder: each user's saved queries. Private to the user; conditions and names can hold guest names
    public const string SavedDataQueriesCollection = "SavedDataQueries";

    // Master admin on/off settings (Admin Settings page): one document per setting key
    public const string AppFeatureSettingsCollection = "AppFeatureSettings";

    // AI assistant: per-user access (_id = user id), messages sent per day (_id = "subject|yyyy-MM-dd"),
    // and actions waiting for the user's confirmation (_id = short action id)
    public const string AssistantAccessCollection = "AssistantAccess";
    public const string AssistantUsageCollection = "AssistantUsage";
    public const string AssistantPendingActionsCollection = "AssistantPendingActions";
    public const string AssistantDocumentChunksCollection = "AssistantDocumentChunks";
    public const string AssistantDocumentSourcesCollection = "AssistantDocumentSources";
}
