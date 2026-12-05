using MyWarehouse.Application.Common.Dependencies.DataAccess;
using MyWarehouse.Application.Common.Dependencies.DataAccess.Repositories;

namespace MyWarehouse.Infrastructure.ApplicationDependencies.DataAccess;

internal class UnitOfWork : IUnitOfWork
{
    public IPropertyRepository Properties { get; }
    public IRoomRepository Rooms { get; }
    public IPropertyAuditRepository PropertyAudits { get; }
    public IRoomAuditRepository RoomAudits { get; }
    public IUsersRepository Users { get; }
    public IMenuRepository Menus { get; }
    public IMenuPermissionRepository MenuPermissions { get; }
    public IBookingsRepository Bookings { get; }
    public ISystemMessagesRepository SystemMessages { get; }
    public IEmailOutboxRepository EmailOutbox { get; }
    public IAuditLogRepository AuditLogs { get; }
    public IPostsRepository Posts { get; }
    public IGroupRepository Groups { get; }
    public IFeedSettingsRepository FeedSettings { get; }

    public UnitOfWork(IPropertyRepository properties, IRoomRepository rooms, IPropertyAuditRepository propertyAudits, IRoomAuditRepository roomAudits, IUsersRepository users, IMenuRepository menus, IMenuPermissionRepository menusPermissions, IBookingsRepository bookings, ISystemMessagesRepository systemMessages, IEmailOutboxRepository emailOutbox, IAuditLogRepository auditLogs, IPostsRepository posts, IGroupRepository groups, IFeedSettingsRepository feedSettings)
    {
        Properties = properties;
        Rooms = rooms;
        PropertyAudits = propertyAudits;
        RoomAudits = roomAudits;
        Users = users;
        Menus = menus;
        MenuPermissions = menusPermissions;
        Bookings = bookings;
        SystemMessages = systemMessages;
        EmailOutbox = emailOutbox;
        AuditLogs = auditLogs;
        Posts = posts;
        Groups = groups;
        FeedSettings = feedSettings;
    }

    // The repositories are MongoDB-based and write immediately, so there is
    // nothing to dispose or flush here. SaveChanges is kept so existing
    // handlers can keep calling it.
    public void Dispose()
    {
    }

    public Task SaveChanges()
        => Task.CompletedTask;
}
