using PropertyMaster.Application.Common.Exceptions;

namespace PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories.Common;

public class ListQueryModel<TDto> : IRequest<IListResponseModel<TDto>>
{
    /// <summary>
    /// The index of the page to fetch.
    /// </summary>
    [Range(1, 1000000, ErrorMessage = "The minimum page index is 1.")]
    public int PageIndex { get; set; } = 1;

    /// <summary>
    /// The page size used for fetching data.
    /// </summary>
    [Range(1, MAX_PAGESIZE)]
    public int PageSize { get; set; } = DEFAULT_PAGESIZE;

    /// <summary>
    /// The expression used for sorting.
    /// </summary>
    // Nullable so an empty "OrderBy=" is not an implicitly required field (a 400 since .NET 7 on this generic class);
    // never null when read: null becomes the default
    public string? OrderBy { get => _orderBy; set => _orderBy = value ?? "id"; }
    private string _orderBy = "id";

    /// <summary>
    /// The expression used for filtering the results.
    /// </summary>
    public string? Filter { get; set; }

    private const int DEFAULT_PAGESIZE = 20;
    private const int MAX_PAGESIZE = 100;
    public int ActiveSortDirection { get; set; } = -1;
    // Nullable for the same reason: the Angular services send "SearchItem=" when there is no search; null becomes ""
    public string? SearchItem { get => _searchItem; set => _searchItem = value ?? string.Empty; }
    private string _searchItem = string.Empty;

    public void ThrowOrderByIncorrectException(Exception? innerException)
    {
        throw new InputValidationException(innerException,
            (
                PropertyName: nameof(OrderBy),
                ErrorMessage: $"The specified orderBy string '{OrderBy}' is invalid."
            )
        );
    }

    public void ThrowFilterIncorrectException(Exception? innerException)
    {
        throw new InputValidationException(innerException,
            (
                PropertyName: nameof(Filter),
                ErrorMessage: $"The specified filter string '{Filter}' is invalid."
            )
        );
    }
}
