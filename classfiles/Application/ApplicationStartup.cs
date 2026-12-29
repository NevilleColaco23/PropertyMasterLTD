using Microsoft.Extensions.DependencyInjection;
using PropertyMaster.Application.Common.Behaviors;
using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories;
using PropertyMaster.Application.Services;
using System.Reflection;

namespace PropertyMaster.Application;

public static class ApplicationStartup
{
    public static void AddMyApplicationDependencies(this IServiceCollection services)
    {
        services.AddValidatorsFromAssembly(Assembly.GetExecutingAssembly());
        services.AddMediatR(Assembly.GetExecutingAssembly());

        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(ExceptionLoggingBehavior<,>));
        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(RequestValidationBehavior<,>));

        services.AddScoped<PropertyMaster.Application.Reports.IReportAccessService, PropertyMaster.Application.Reports.ReportAccessService>();
        services.AddScoped<PropertyMaster.Application.DataQueries.IDataQueryAccess, PropertyMaster.Application.DataQueries.DataQueryAccess>();
        services.AddScoped<PropertyMaster.Application.DataQueries.IAdminQueryData, PropertyMaster.Application.DataQueries.AdminQueryData>();
        services.AddScoped<PropertyMaster.Application.DataQueries.ISavedDataQueryStore, PropertyMaster.Application.DataQueries.MongoSavedDataQueryStore>();
        services.AddScoped<PropertyMaster.Application.Guests.IGuestMasterAccess, PropertyMaster.Application.Guests.GuestMasterAccess>();
        services.AddScoped<PropertyMaster.Application.Posts.IPostFileStore, PropertyMaster.Application.Posts.MongoPostFileStore>();
        services.AddScoped<PropertyMaster.Application.StaffMaster.IStaffMasterAccess, PropertyMaster.Application.StaffMaster.StaffMasterAccess>();
        services.AddScoped<PropertyMaster.Application.StaffMaster.IStaffDirectory, PropertyMaster.Application.StaffMaster.StaffDirectory>();
        services.AddScoped<PropertyMaster.Application.Notifications.INotificationStore, PropertyMaster.Application.Notifications.MongoNotificationStore>();
        services.AddScoped<PropertyMaster.Application.UserAccounts.ISystemAdminStore, PropertyMaster.Application.UserAccounts.MongoSystemAdminStore>();
        services.AddScoped<PropertyMaster.Application.AdminSettings.IAppSettings, PropertyMaster.Application.AdminSettings.MongoAppSettings>();
        services.AddScoped<PropertyMaster.Application.DatabaseBackups.IDatabaseBackup, PropertyMaster.Application.DatabaseBackups.MongoDatabaseBackup>();
        services.AddScoped<PropertyMaster.Application.AccessReport.IAccessReportStore, PropertyMaster.Application.AccessReport.MongoAccessReportStore>();
        services.AddScoped<PropertyMaster.Application.UserAccessReport.IUserAccessReportStore, PropertyMaster.Application.UserAccessReport.MongoUserAccessReportStore>();
        services.AddScoped<PropertyMaster.Application.Rooms.IRoomsMasterAccess, PropertyMaster.Application.Rooms.RoomsMasterAccess>();
        services.AddScoped<PropertyMaster.Application.Common.MenuPermissions.IMenuPageAccess, PropertyMaster.Application.Common.MenuPermissions.MongoMenuPageAccess>();
        services.AddScoped<PropertyMaster.Application.Bookings.IBookingWriteAccess, PropertyMaster.Application.Bookings.BookingWriteAccess>();

        // AI assistant: access rules, daily counters (database), actions waiting for confirmation. The agent itself is registered in Infrastructure.
        Microsoft.Extensions.DependencyInjection.Extensions.ServiceCollectionDescriptorExtensions.TryAddSingleton(services, TimeProvider.System);
        services.AddScoped<PropertyMaster.Application.Assistant.IAssistantAccessStore, PropertyMaster.Application.Assistant.MongoAssistantAccessStore>();
        services.AddScoped<PropertyMaster.Application.Assistant.IAssistantUsageStore, PropertyMaster.Application.Assistant.MongoAssistantUsageStore>();
        services.AddScoped<PropertyMaster.Application.Assistant.IAssistantAccessPolicy, PropertyMaster.Application.Assistant.AssistantAccessPolicy>();
        services.AddScoped<PropertyMaster.Application.Assistant.IAssistantPendingActions, PropertyMaster.Application.Assistant.MongoAssistantPendingActions>();
        services.AddScoped<PropertyMaster.Application.Assistant.AssistantTurnContext>();
        services.AddScoped<PropertyMaster.Application.Assistant.IDocumentChunkStore, PropertyMaster.Application.Assistant.MongoDocumentChunkStore>();
        services.AddScoped<PropertyMaster.Application.Assistant.IDocumentSearch, PropertyMaster.Application.Assistant.DocumentSearch>();
        services.AddScoped<PropertyMaster.Application.Assistant.IUserPropertyIds, PropertyMaster.Application.Assistant.MongoUserPropertyIds>();
        services.AddScoped<PropertyMaster.Application.Assistant.IDocumentWriteAccess, PropertyMaster.Application.Assistant.DocumentWriteAccess>();
    }
}
