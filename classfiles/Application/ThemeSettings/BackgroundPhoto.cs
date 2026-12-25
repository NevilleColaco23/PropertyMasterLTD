using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories;
using PropertyMaster.Application.Common.Exceptions;
using PropertyMaster.Application.Guests;
using PropertyMaster.Domain.SystemSettings;

namespace PropertyMaster.Application.ThemeSettings;

/// <summary>Stores the user's background photo in place of the one they had. Returns its id.</summary>
public sealed record SaveBackgroundPhotoCommand(int UserId, byte[] Data) : IRequest<string>;

public sealed record GetBackgroundPhotoQuery(int UserId, string PhotoId) : IRequest<UserBackgroundPhoto?>;

public sealed record DeleteBackgroundPhotoCommand(int UserId) : IRequest<Unit>;

public static class BackgroundPhotoRules
{
    /// <summary>The browser shrinks photos first, so most are far smaller. They are kept in the database, one per user.</summary>
    public const int MaxBytes = 2 * 1024 * 1024;

    public static (string? ContentType, string? Error) Check(byte[] data)
    {
        if (data.Length == 0) return (null, "The file is empty");
        if (data.Length > MaxBytes) return (null, "The photo is larger than 2 MB");
        var detected = GuestFileRules.DetectContentType(data);
        return detected?.StartsWith("image/") == true ? (detected, null) : (null, "Choose a JPEG, PNG or WebP photo");
    }
}

public class BackgroundPhotoHandlers :
    IRequestHandler<SaveBackgroundPhotoCommand, string>,
    IRequestHandler<GetBackgroundPhotoQuery, UserBackgroundPhoto?>,
    IRequestHandler<DeleteBackgroundPhotoCommand, Unit>
{
    private readonly IUserThemeRepository _themes;

    public BackgroundPhotoHandlers(IUserThemeRepository themes) => _themes = themes;

    public async Task<string> Handle(SaveBackgroundPhotoCommand request, CancellationToken cancellationToken)
    {
        var (contentType, error) = BackgroundPhotoRules.Check(request.Data);
        if (error != null) throw new InputValidationException(("File", error));

        var photo = new UserBackgroundPhoto
        {
            UserId = request.UserId,
            PhotoId = Guid.NewGuid().ToString("N"),
            ContentType = contentType!,
            Data = request.Data,
            UploadedAt = DateTime.UtcNow
        };
        await _themes.SavePhotoAsync(photo, cancellationToken);
        return photo.PhotoId;
    }

    public Task<UserBackgroundPhoto?> Handle(GetBackgroundPhotoQuery request, CancellationToken cancellationToken)
        => _themes.GetPhotoAsync(request.UserId, request.PhotoId, cancellationToken);

    public async Task<Unit> Handle(DeleteBackgroundPhotoCommand request, CancellationToken cancellationToken)
    {
        await _themes.DeletePhotoAsync(request.UserId, cancellationToken);
        return Unit.Value;
    }
}
