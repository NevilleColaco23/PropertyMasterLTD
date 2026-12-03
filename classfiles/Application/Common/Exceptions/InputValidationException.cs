using FluentValidation.Results;
using System.Text.Json;

namespace MyWarehouse.Application.Common.Exceptions;

// TODO: Replace throwing exceptions for validation with an app-wide result model that contains operation result.
public class InputValidationException : Exception
{
    public IDictionary<string, string[]> Errors { get; }

    public InputValidationException(Exception? innerException = null)
        : base("One or more validation failures have occurred.", innerException)
        => Errors = new Dictionary<string, string[]>();

    public InputValidationException(params (string PropertyName, string ErrorMessage)[] failures) : this()
        => SaveGroupedErrors(failures);

    public InputValidationException(Exception? innerException, params (string PropertyName, string ErrorMessage)[] failures) : this(innerException)
        => SaveGroupedErrors(failures);

    public InputValidationException(IEnumerable<ValidationFailure> failures) : this()
        => SaveGroupedErrors(failures.Select(x => (x.PropertyName, x.ErrorMessage)));

    private void SaveGroupedErrors(IEnumerable<(string PropertyName, string ErrorMessage)> failures)
    {
        var failureGroups = failures
            .GroupBy(e => e.PropertyName, e => e.ErrorMessage);

        foreach (var failureGroup in failureGroups)
        {
            var propertyName = failureGroup.Key;
            var propertyFailures = failureGroup.ToArray();

            Errors.Add(propertyName, propertyFailures);
        }
    }

    /// <summary>
    /// The validation errors, for logs. Only Errors is serialized: serializing the whole exception fails once it has
    /// been thrown, because TargetSite (a reflection object with an IntPtr) can't be turned into JSON.
    /// </summary>
    public override string ToString()
    {
        return $"{nameof(InputValidationException)}: {Message}{Environment.NewLine}"
            + JsonSerializer.Serialize(Errors, new JsonSerializerOptions { WriteIndented = true })
            + (StackTrace is null ? string.Empty : Environment.NewLine + StackTrace);
    }
}
