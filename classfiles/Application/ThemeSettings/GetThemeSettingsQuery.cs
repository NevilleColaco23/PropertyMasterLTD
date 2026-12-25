using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories;
using PropertyMaster.Domain.SystemSettings;

namespace PropertyMaster.Application.ThemeSettings;

public record GetThemeSettingsQuery(int UserId) : IRequest<ThemeSettingsDto>;

/// <summary><see cref="Theme"/> is null when the user never chose a theme: the app then keeps what the browser remembers.</summary>
/// <param name="PhotoId">The photo the user has uploaded, also while another background is on; null without one.</param>
public record ThemeSettingsDto(string? Theme, bool DashboardTiles, string Background = UserTheme.Waves, string? PhotoId = null);

public class GetThemeSettingsQueryHandler : IRequestHandler<GetThemeSettingsQuery, ThemeSettingsDto>
{
    private readonly IUserThemeRepository _themes;

    public GetThemeSettingsQueryHandler(IUserThemeRepository themes) => _themes = themes;

    public async Task<ThemeSettingsDto> Handle(GetThemeSettingsQuery request, CancellationToken cancellationToken)
    {
        var saved = await _themes.GetAsync(request.UserId, cancellationToken);
        var photoId = await _themes.GetPhotoIdAsync(request.UserId, cancellationToken);
        return new ThemeSettingsDto(saved?.Theme, saved?.DashboardTiles ?? false, saved?.Background ?? UserTheme.Waves, photoId);
    }
}
