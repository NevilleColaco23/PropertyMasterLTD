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
        services.AddAutoMapper(Assembly.GetExecutingAssembly());
        services.AddValidatorsFromAssembly(Assembly.GetExecutingAssembly());
        services.AddMediatR(Assembly.GetExecutingAssembly());

        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(ExceptionLoggingBehavior<,>));
        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(RequestValidationBehavior<,>));

        services.AddScoped<PropertyMaster.Application.Reports.IReportAccessService, PropertyMaster.Application.Reports.ReportAccessService>();
        services.AddScoped<PropertyMaster.Application.Guests.IGuestMasterAccess, PropertyMaster.Application.Guests.GuestMasterAccess>();
        services.AddScoped<PropertyMaster.Application.Posts.IPostFileStore, PropertyMaster.Application.Posts.MongoPostFileStore>();
        services.AddScoped<PropertyMaster.Application.StaffMaster.IStaffMasterAccess, PropertyMaster.Application.StaffMaster.StaffMasterAccess>();
        services.AddScoped<PropertyMaster.Application.StaffMaster.IStaffDirectory, PropertyMaster.Application.StaffMaster.StaffDirectory>();
        services.AddScoped<PropertyMaster.Application.Notifications.INotificationStore, PropertyMaster.Application.Notifications.MongoNotificationStore>();
        services.AddScoped<PropertyMaster.Application.UserAccounts.ISystemAdminStore, PropertyMaster.Application.UserAccounts.MongoSystemAdminStore>();
        services.AddScoped<PropertyMaster.Application.AdminSettings.IAppSettings, PropertyMaster.Application.AdminSettings.MongoAppSettings>();
        services.AddScoped<PropertyMaster.Application.Rooms.IRoomsMasterAccess, PropertyMaster.Application.Rooms.RoomsMasterAccess>();
        services.AddScoped<PropertyMaster.Application.Common.MenuPermissions.IMenuPageAccess, PropertyMaster.Application.Common.MenuPermissions.MongoMenuPageAccess>();

        // Register AutoMapper
        services.AddAutoMapper(typeof(ApplicationStartup));
    }
}
