using PropertyMaster.Application.Common.Dependencies.DataAccess;
using PropertyMaster.Application.Common.Exceptions;
using PropertyMaster.Application.Dependencies.Services;

namespace PropertyMaster.Application.Posts.PostFiles;

/// <summary>Uploads a photo or PDF for a post the user is about to make in the selected property.</summary>
public sealed record UploadPostFileCommand(int? PropertyId, string FileName, byte[] Data) : IRequest<PostFileInfo>;

/// <summary>A file of a post, for someone who can see the post.</summary>
public sealed record GetPostFileQuery(int? PropertyId, int PostId, string FileId) : IRequest<PostFileContent>;

public class PostFileHandlers :
    IRequestHandler<UploadPostFileCommand, PostFileInfo>,
    IRequestHandler<GetPostFileQuery, PostFileContent>
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUserService _currentUserService;
    private readonly IPostFileStore _files;

    public PostFileHandlers(IUnitOfWork unitOfWork, ICurrentUserService currentUserService, IPostFileStore files)
    {
        _unitOfWork = unitOfWork;
        _currentUserService = currentUserService;
        _files = files;
    }

    public async Task<PostFileInfo> Handle(UploadPostFileCommand request, CancellationToken cancellationToken)
    {
        var viewer = await TeamFeedAccess.ResolveViewerAsync(_unitOfWork, _currentUserService, request.PropertyId);

        var (contentType, error) = PostFileRules.Check(request.Data);
        if (error != null)
            throw new InputValidationException(("File", error));

        // Tidy up this user's earlier uploads that were never posted (a closed tab, a removed attachment)
        await _files.DeleteUnattachedAsync(viewer.UserId, DateTime.UtcNow - PostFileRules.UnusedUploadLifetime, cancellationToken);

        return await _files.AddAsync(viewer.PropertyId, viewer.UserId, request.FileName, contentType!, request.Data, cancellationToken);
    }

    public async Task<PostFileContent> Handle(GetPostFileQuery request, CancellationToken cancellationToken)
    {
        var viewer = await TeamFeedAccess.ResolveViewerAsync(_unitOfWork, _currentUserService, request.PropertyId);
        var post = await TeamFeedAccess.RequireVisiblePostAsync(_unitOfWork, viewer, request.PostId);

        var missing = new EntityNotFoundException("Post file", (object)request.FileId);
        if (!post.Attachments.Any(a => a.FileId == request.FileId))
            throw missing;

        return await _files.GetAsync(request.FileId, post.Id, cancellationToken) ?? throw missing;
    }
}
