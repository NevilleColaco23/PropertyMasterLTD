using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PropertyMaster.Application.Common.Dependencies.DataAccess;
using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories;
using PropertyMaster.Application.Dependencies.Services;
using PropertyMaster.Infrastructure.ApplicationDependencies.DataAccess;
using PropertyMaster.Infrastructure.ApplicationDependencies.DataAccess.Repositories;
using PropertyMaster.Infrastructure.ApplicationDependencies.DataAccess.Repositories.Mongo;
using PropertyMaster.Infrastructure.ApplicationDependencies.Services;
using System.Diagnostics.CodeAnalysis;
using PropertyMaster.Application.Services;
using PropertyMaster.Infrastructure.Services;
using PropertyMaster.Application.Common.Audit;
using PropertyMaster.Application.UserActivity.Services;
using PropertyMaster.Application.Bookings.Services;

namespace PropertyMaster.Infrastructure.ApplicationDependencies;

[ExcludeFromCodeCoverage]
internal static class Startup
{
    public static void ConfigureServices(this IServiceCollection services, IConfiguration configuration)
    {
        //NOTE: Also update IUnitOfWork class constructor when adding new repositories
        services.AddScoped<ICounterService, CounterService>();
        services.AddScoped<IPropertyRepository, PropertyRepositoryMongo>();
        services.AddScoped<IRoomRepository, RoomRepositoryMongo>();
        services.AddScoped<IPropertyAuditRepository, PropertyAuditRepositoryMongo>();
        services.AddScoped<IRoomAuditRepository, RoomAuditRepositoryMongo>();
        services.AddScoped<IUsersRepository, UsersRepositoryMongo>();
        services.AddScoped<IMenuRepository, MenuRepositoryMongo>();
        services.AddScoped<IMenuPermissionRepository, MenuPermissionRepositoryMongo>();
        services.AddScoped<IBookingsRepository, BookingsRepositoryMongo>();
        services.AddScoped<ISystemMessagesRepository, SystemMessagesRepositoryMongo>();
        services.AddScoped<IAuditLogRepository, AuditLogRepositoryMongo>();
        services.AddScoped<IUserActivityRepository, UserActivityRepositoryMongo>();
        services.AddScoped<IPostsRepository, PostsRepositoryMongo>();
        services.AddScoped<IGroupRepository, GroupRepositoryMongo>();
        services.AddScoped<IFeedSettingsRepository, FeedSettingsRepositoryMongo>();
        services.AddScoped<IUserThemeRepository, UserThemeRepositoryMongo>();
        services.AddScoped<IUnitOfWork, UnitOfWork>();

        services.AddTransient<IDateTime, DateTimeService>();
        services.AddScoped<IAuditService, AuditService>();
        services.AddHttpContextAccessor();
        services.AddScoped<IActivityLogWriter, ActivityLogWriter>();  // every activity-log write goes through this
        services.AddScoped<ActivityDetails>();  // what the current request's action did, for its activity-log record
        services.AddScoped<UserActivityService>();
        services.AddScoped<ActivityDisplayMessageBuilder>();  // ⭐ Centralized message builder
        if (!configuration.GetValue<bool>("IsConsoleApp")) services.AddHostedService<SavedDataQueryIndexInitializer>();
        services.AddScoped<BookingActivityLogger>();  // ⭐ Booking operations activity logger
    }
}
