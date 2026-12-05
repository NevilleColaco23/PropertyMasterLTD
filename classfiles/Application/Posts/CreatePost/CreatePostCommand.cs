using System.Text.Json.Serialization;
using PropertyMaster.Application.Common.Dependencies.DataAccess;
using PropertyMaster.Application.Common.Exceptions;
using PropertyMaster.Application.Dependencies.Services;
using PropertyMaster.Application.Notifications;
using PropertyMaster.Domain.Posts;

namespace PropertyMaster.Application.Posts.CreatePost;

public class CreatePostCommand : IRequest<int>
{
    /// <summary>The property selected in the app (from the X-Selected-Property header, set by the controller, never by the body).</summary>
    [JsonIgnore]
    public int? PropertyId { get; set; }

    public string Text { get; init; } = string.Empty;
    public PostType PostType { get; init; } = PostType.General;

    /// <summary>Null: everyone in the property. Otherwise one of the author's own groups in this property.</summary>
    public int? TargetGroupId { get; init; }

    /// <summary>Ids returned by the upload endpoint (POST posts/files), in the order they should be shown.</summary>
    public List<string> AttachmentFileIds { get; init; } = new();
}

public class CreatePostCommandValidator : AbstractValidator<CreatePostCommand>
{
    public const int TextMaxLength = 1000;

    public CreatePostCommandValidator()
    {
        // A post needs some text, unless it is only photos or files
        RuleFor(x => x.Text)
            .NotEmpty()
            .When(x => x.AttachmentFileIds.Count == 0)
            .WithMessage("Write something or attach a file.");

        RuleFor(x => x.Text)
            .MaximumLength(TextMaxLength);

        RuleFor(x => x.AttachmentFileIds)
            .Must(ids => ids.Distinct().Count() <= PostFileRules.MaxFilesPerPost)
            .WithMessage($"A post can have at most {PostFileRules.MaxFilesPerPost} attachments.");
    }
}

public class CreatePostCommandHandler : IRequestHandler<CreatePostCommand, int>
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUserService _currentUserService;
    private readonly IPostFileStore _files;
    private readonly INotificationStore? _notifications;

    public CreatePostCommandHandler(IUnitOfWork unitOfWork, ICurrentUserService currentUserService, IPostFileStore files,
        INotificationStore? notifications = null)
    {
        _unitOfWork = unitOfWork;
        _currentUserService = currentUserService;
        _files = files;
        _notifications = notifications;
    }

    public async Task<int> Handle(CreatePostCommand request, CancellationToken cancellationToken)
    {
        var viewer = await TeamFeedAccess.ResolveViewerAsync(_unitOfWork, _currentUserService, request.PropertyId);

        if (request.TargetGroupId is int groupId)
            await TeamFeedAccess.RequireOwnGroupAsync(_unitOfWork, viewer, groupId);

        var fileIds = request.AttachmentFileIds.Distinct().ToList();
        var files = fileIds.Count == 0
            ? new List<PostFileInfo>()
            : await _files.FindUnattachedAsync(fileIds, viewer.PropertyId, viewer.UserId, cancellationToken);
        if (files.Count != fileIds.Count)
            throw new InputValidationException(("AttachmentFileIds", "An attachment is missing or was already used. Attach it again."));

        var trimmedText = (request.Text ?? string.Empty).Trim();
        var audience = await TeamFeedAccess.AudienceAsync(_unitOfWork, viewer.PropertyId, request.TargetGroupId);

        var post = new Post(viewer.UserId, viewer.UserName, trimmedText)
        {
            AuthorAlias = viewer.Alias,
            PostType = request.PostType,
            PropertyId = viewer.PropertyId,
            TargetGroupId = request.TargetGroupId,
            Mentions = TeamFeedAccess.ResolveMentions(trimmedText, audience),
            Attachments = fileIds
                .Select(id => files.First(f => f.Id == id))
                .Select(f => new PostAttachment { FileId = f.Id, FileName = f.FileName, ContentType = f.ContentType, Size = f.Size })
                .ToList(),
            CreatedAt = DateTime.UtcNow,
            CreatedBy = viewer.UserId
        };

        var added = await _unitOfWork.Posts!.Add(post, cancellationToken);

        if (fileIds.Count > 0)
            await _files.AttachAsync(fileIds, added.Id, cancellationToken);

        // Tell the people mentioned (never the author); the store never throws, so the post stands either way
        if (_notifications != null)
        {
            var recipients = TeamFeedAccess.MentionedUserIds(post.Mentions, audience, viewer.UserId);
            if (recipients.Count > 0)
                await _notifications.AddMentionsAsync(recipients, viewer.PropertyId, added.Id, null,
                    viewer.UserId, viewer.UserName, trimmedText, cancellationToken);
        }

        return added.Id;
    }
}
