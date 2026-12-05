using Microsoft.Extensions.DependencyInjection;
using MyWarehouse.Application.Common.Behaviors;
using MyWarehouse.Application.Common.Dependencies.DataAccess.Repositories;
using MyWarehouse.Application.Services;
using System.Reflection;

namespace MyWarehouse.Application;

public static class ApplicationStartup
{
    public static void AddMyApplicationDependencies(this IServiceCollection services)
    {
        services.AddAutoMapper(Assembly.GetExecutingAssembly());
        services.AddValidatorsFromAssembly(Assembly.GetExecutingAssembly());
        services.AddMediatR(Assembly.GetExecutingAssembly());

        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(ExceptionLoggingBehavior<,>));
        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(RequestValidationBehavior<,>));

        services.AddScoped<MyWarehouse.Application.Reports.IReportAccessService, MyWarehouse.Application.Reports.ReportAccessService>();
        services.AddScoped<MyWarehouse.Application.Guests.IGuestMasterAccess, MyWarehouse.Application.Guests.GuestMasterAccess>();
        services.AddScoped<MyWarehouse.Application.Posts.IPostFileStore, MyWarehouse.Application.Posts.MongoPostFileStore>();
        services.AddScoped<MyWarehouse.Application.StaffMaster.IStaffMasterAccess, MyWarehouse.Application.StaffMaster.StaffMasterAccess>();
        services.AddScoped<MyWarehouse.Application.StaffMaster.IStaffDirectory, MyWarehouse.Application.StaffMaster.StaffDirectory>();
        services.AddScoped<MyWarehouse.Application.Notifications.INotificationStore, MyWarehouse.Application.Notifications.MongoNotificationStore>();
        services.AddScoped<MyWarehouse.Application.UserAccounts.ISystemAdminStore, MyWarehouse.Application.UserAccounts.MongoSystemAdminStore>();
        services.AddScoped<MyWarehouse.Application.Rooms.IRoomsMasterAccess, MyWarehouse.Application.Rooms.RoomsMasterAccess>();
        services.AddScoped<MyWarehouse.Application.Common.MenuPermissions.IMenuPageAccess, MyWarehouse.Application.Common.MenuPermissions.MongoMenuPageAccess>();

        // Register AutoMapper
        services.AddAutoMapper(typeof(ApplicationStartup));
    }
}
