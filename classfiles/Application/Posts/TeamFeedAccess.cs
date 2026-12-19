using System.Text.RegularExpressions;
using PropertyMaster.Application.Common.Dependencies.DataAccess;
using PropertyMaster.Application.Common.Exceptions;
using PropertyMaster.Application.Dependencies.Services;
using Group = PropertyMaster.Domain.Groups.Group;
using PropertyMaster.Domain.Posts;
using PropertyMaster.Application.StaffMaster;

namespace PropertyMaster.Application.Posts;

/// <summary>A user who can take part in a property's Team Feed: someone with active access to that property.</summary>
/// <param name="FullName">The real name from the staff record linked to this user (Staff Master), if any.</param>
/// <param name="Position">The position from that staff record, if any.</param>
public sealed record FeedMember(int Id, string UserName, string? Alias, string? FullName = null, string? Position = null);

/// <summary>
/// Who is using the Team Feed, and in which property. Made only for a user with active access to the property, so
/// holding one means "this user belongs to this property".
/// </summary>
public sealed record FeedViewer(int UserId, string UserName, string? Alias, int PropertyId, IReadOnlyCollection<int> GroupIds)
{
    /// <summary>
    /// The Team Feed visibility rule, used for listing, commenting, acknowledging and serving files:
    /// the post must be from this property, and either for the whole property, for a group the viewer is in, or the viewer's own.
    /// </summary>
    public bool CanSee(Post post) =>
        post.PropertyId == PropertyId
        && (post.TargetGroupId is null || post.UserId == UserId || GroupIds.Contains(post.TargetGroupId.Value));
}

/// <summary>Shared Team Feed rules: resolving the viewer, the property's members, and @mentions.</summary>
public static class TeamFeedAccess
{
    public static int CurrentUserId(ICurrentUserService currentUser)
        => int.TryParse(currentUser.UserId, out var id) ? id : 0;

    /// <summary>
    /// The signed-in user as a viewer of the given property's feed. Throws a validation error when no property is
    /// selected or the user has no active access to it, so nothing of another property can be read or written.
    /// </summary>
    public static async Task<FeedViewer> ResolveViewerAsync(IUnitOfWork unitOfWork, ICurrentUserService currentUser, int? propertyId)
    {
        if (propertyId is null or 0) // the demo property's id is -1
            throw new InputValidationException(("Property", "Select a property first."));

        var userId = CurrentUserId(currentUser);
        var user = userId > 0 ? await unitOfWork.Users!.GetByIdAsync(userId) : null;
        var hasAccess = user?.PropertyAccessList?.Any(p => p.IsActive && p.Id == propertyId) ?? false;
        if (user == null || !hasAccess)
            throw new InputValidationException(("Property", "You do not have access to this property."));

        var groups = await unitOfWork.Groups!.GetByPropertyAsync(propertyId.Value);
        var myGroupIds = groups.Where(g => g.MemberUserIds.Contains(userId)).Select(g => g.Id).ToList();

        return new FeedViewer(userId, user.UserName, user.Alias, propertyId.Value, myGroupIds);
    }

    /// <summary>The post, if it exists and the viewer may see it; otherwise "not found" (never reveals that a hidden post exists).</summary>
    public static async Task<Post> RequireVisiblePostAsync(IUnitOfWork unitOfWork, FeedViewer viewer, int postId)
    {
        var post = await unitOfWork.Posts!.GetByIdAsync(postId);
        if (post == null || !viewer.CanSee(post))
            throw new EntityNotFoundException(nameof(Post), postId);
        return post;
    }

    /// <summary>
    /// The users with active access to the property: the people who belong to it, as ResolveViewerAsync decides. (Not filtered on
    /// LockoutEnabled: in Identity that only means lockout is possible, and it is true for every account the Users constructor makes.)
    /// </summary>
    public static async Task<List<FeedMember>> PropertyMembersAsync(IUnitOfWork unitOfWork, int propertyId)
    {
        var users = await unitOfWork.Users!.GetFiltered(
            u => u.PropertyAccessList.Any(p => p.Id == propertyId && p.IsActive), readOnly: true);

        return users
            .Select(u => new FeedMember(u.Id, u.UserName, u.Alias))
            .ToList();
    }

    /// <summary>Adds the real name and position of the people who are linked to a staff record.</summary>
    public static async Task<List<FeedMember>> WithStaffAsync(List<FeedMember> members, IStaffDirectory? staff, CancellationToken ct = default)
    {
        if (staff == null || members.Count == 0) return members;
        var profiles = await staff.ForUsersAsync(members.Select(m => m.Id), ct);
        return members.Select(m => profiles.TryGetValue(m.Id, out var p)
                ? m with { FullName = string.IsNullOrWhiteSpace(p.FullName) ? null : p.FullName, Position = string.IsNullOrWhiteSpace(p.Position) ? null : p.Position }
                : m)
            .ToList();
    }

    /// <summary>
    /// Who can be mentioned in a post (and its comments): for a group post the group's members (who are still in the
    /// property), otherwise everyone in the property.
    /// </summary>
    public static async Task<List<FeedMember>> AudienceAsync(IUnitOfWork unitOfWork, int propertyId, int? targetGroupId)
    {
        var members = await PropertyMembersAsync(unitOfWork, propertyId);
        if (targetGroupId is not int groupId)
            return members;

        var group = await unitOfWork.Groups!.GetByIdAsync(groupId);
        if (group == null || group.PropertyId != propertyId)
            return new List<FeedMember>();
        return members.Where(m => group.MemberUserIds.Contains(m.Id)).ToList();
    }

    /// <summary>
    /// The usernames @mentioned in the text who are in the audience: "@" then their username or alias (ignoring case),
    /// not followed by more name characters. Usernames have no fixed format (they may hold spaces or dots), so each
    /// person's names are looked for, rather than guessing where a name ends. Anything else after an @ is ordinary text.
    /// </summary>
    /// <summary>The user ids of the mentioned people (as ResolveMentions returned them), leaving out the author.</summary>
    public static List<int> MentionedUserIds(IEnumerable<string> mentions, IEnumerable<FeedMember> audience, int authorId)
    {
        var names = new HashSet<string>(mentions, StringComparer.OrdinalIgnoreCase);
        return audience.Where(m => names.Contains(m.UserName) && m.Id != authorId).Select(m => m.Id).Distinct().ToList();
    }

    public static List<string> ResolveMentions(string text, IEnumerable<FeedMember> audience)
    {
        var result = new List<string>();
        if (string.IsNullOrEmpty(text) || !text.Contains('@'))
            return result;

        foreach (var person in audience)
        {
            var names = new[] { person.UserName, person.Alias }.Where(n => !string.IsNullOrWhiteSpace(n));
            var mentioned = names.Any(name => Regex.IsMatch(text,
                @"(?<![\w.@])@" + Regex.Escape(name!) + @"(?![\w\-]|\.\w)",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));

            if (mentioned && !result.Contains(person.UserName, StringComparer.OrdinalIgnoreCase))
                result.Add(person.UserName);
        }

        return result;
    }

    /// <summary>A group of the viewer's property that the viewer is in, or a validation error.</summary>
    public static async Task<Group> RequireOwnGroupAsync(IUnitOfWork unitOfWork, FeedViewer viewer, int groupId)
    {
        var group = await unitOfWork.Groups!.GetByIdAsync(groupId);
        if (group == null || group.PropertyId != viewer.PropertyId || !group.MemberUserIds.Contains(viewer.UserId))
            throw new InputValidationException(("TargetGroupId", "You can only post to a group of this property that you are in."));
        return group;
    }
}
