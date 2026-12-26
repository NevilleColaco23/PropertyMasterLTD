using Microsoft.Extensions.Logging;
using PropertyMaster.Application.Common.Exceptions;

namespace PropertyMaster.Application.Common.Behaviors;

public class ExceptionLoggingBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest: IRequest<TResponse>
{
    private readonly ILogger<TRequest> _logger;

    public ExceptionLoggingBehavior(ILogger<TRequest> logger)
        => _logger = logger;

    public async Task<TResponse> Handle(TRequest request, CancellationToken cancellationToken, RequestHandlerDelegate<TResponse> next)
    {
        try
        {
            return await next();
        }
        catch (InputValidationException ive)
        {
            var requestName = typeof(TRequest).Name;
            // Field names only: the messages (which the exception's own text includes) can repeat what was entered
            _logger.LogError("Validation error occurred in request '{RequestName}'. Invalid fields: {InvalidFields}", requestName, string.Join(", ", ive.Errors.Keys));

            throw;
        }
        catch (Exception e)
        {
            var requestName = typeof(TRequest).Name;
            _logger.LogError(e, "Exception occurred in request '{RequestName}'", requestName);

            throw;
        }
    }
}
