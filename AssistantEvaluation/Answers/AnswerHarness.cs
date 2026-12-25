using System.Text.Json;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;
using PropertyMaster.Application.Assistant;
using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories.Common;
using PropertyMaster.Application.Guests;
using PropertyMaster.Application.Property.GetProperty;
using PropertyMaster.Infrastructure.Assistant;

namespace PropertyMaster.AssistantEvaluation;

/// <summary>
/// Runs the real <see cref="SemanticKernelAssistantAgent"/> (its real system prompt, its real SearchHotelDocuments and booking
/// tools) for one question. Only what sits behind the tools is replaced: the in-memory store, a demo-guest caller allowed
/// only the evaluation property, and a property list with that one property. No MongoDB, no running app.
/// </summary>
public sealed class AnswerHarness
{
    public const string PropertyName = "Demo Hotel";
    public const string PropertyCode = "DEMO";

    private readonly IChatCompletionService _chat;
    private readonly AssistantOptions _aiOptions;
    private readonly IEmbeddingService _embeddings;
    private readonly IDocumentSearch _search;
    private readonly int _propertyId;

    public AnswerHarness(IChatCompletionService chat, AssistantOptions aiOptions, IEmbeddingService embeddings, IDocumentSearch search, int propertyId)
    {
        _chat = chat;
        _aiOptions = aiOptions;
        _embeddings = embeddings;
        _search = search;
        _propertyId = propertyId;
    }

    public sealed record Turn(string Reply, IReadOnlyList<ToolCall> ToolCalls, IReadOnlyList<DocumentHit> Passages);

    /// <exception cref="AssistantProviderException">Azure stayed busy or could not be reached.</exception>
    public async Task<Turn> AskAsync(string question, CancellationToken ct = default)
    {
        var caller = new EvaluationCaller(_propertyId);
        var recorder = new ToolCallRecorder();
        var search = new RecordingDocumentSearch(_search);

        // A fresh container per question, as the API has a fresh scope per request
        var services = new ServiceCollection();
        services.AddSingleton<IAssistantCallerContext>(caller);
        services.AddSingleton<IDocumentSearch>(search);
        services.AddSingleton<IMediator>(new PropertyListOnlyMediator(_propertyId));
        services.AddSingleton<IAssistantPendingActions, NoPendingActions>();
        services.AddSingleton<IGuestMasterAccess, NoGuestAccess>();
        services.AddSingleton(new AssistantTurnContext());
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IFunctionInvocationFilter>(recorder);   // the Kernel picks up filters from its services
        services.AddSingleton(_chat);
        services.AddSingleton<AssistantDocumentTools>();
        services.AddSingleton<AssistantTools>();
        using var provider = services.BuildServiceProvider();

        var agent = new SemanticKernelAssistantAgent(_chat, provider, Options.Create(_aiOptions), caller, TimeProvider.System,
            NullLogger<SemanticKernelAssistantAgent>.Instance, _embeddings);
        var reply = await agent.ReplyAsync(new AssistantAgentRequest(question, Array.Empty<AssistantChatMessage>()), ct);
        return new Turn(reply.Reply, recorder.Calls, search.Hits);
    }

    /// <summary>The demo guest, allowed only the evaluation property (as the live demo allows only the demo property).</summary>
    private sealed class EvaluationCaller : IAssistantCallerContext
    {
        private readonly IReadOnlyList<int> _allowed;
        public EvaluationCaller(int propertyId) => _allowed = new[] { propertyId };
        public AssistantCaller Caller { get; } = new(1, IsDemoGuest: true);
        public Task<IReadOnlyList<int>> AllowedPropertyIdsAsync(CancellationToken ct = default) => Task.FromResult(_allowed);
    }

    /// <summary>Records every tool the assistant calls, with its arguments, in order.</summary>
    private sealed class ToolCallRecorder : IFunctionInvocationFilter
    {
        private readonly List<ToolCall> _calls = new();
        public IReadOnlyList<ToolCall> Calls => _calls;

        public async Task OnFunctionInvocationAsync(FunctionInvocationContext context, Func<FunctionInvocationContext, Task> next)
        {
            var args = context.Arguments.Where(a => a.Value is not CancellationToken)
                .ToDictionary(a => a.Key, a => a.Value?.ToString());
            lock (_calls) _calls.Add(new ToolCall(context.Function.Name, JsonSerializer.Serialize(args)));
            await next(context);
        }
    }

    /// <summary>The real DocumentSearch, plus a copy of what it returned: the judge needs the passages the assistant saw.</summary>
    private sealed class RecordingDocumentSearch : IDocumentSearch
    {
        private readonly IDocumentSearch _inner;
        private readonly List<DocumentHit> _hits = new();
        public RecordingDocumentSearch(IDocumentSearch inner) => _inner = inner;
        public IReadOnlyList<DocumentHit> Hits => _hits;

        public async Task<IReadOnlyList<DocumentHit>> SearchAsync(IReadOnlyList<int> allowedPropertyIds, string question, CancellationToken ct = default)
        {
            var hits = await _inner.SearchAsync(allowedPropertyIds, question, ct);
            lock (_hits)
                foreach (var h in hits)
                    if (!_hits.Any(x => x.DocumentId == h.DocumentId && x.Section == h.Section && x.Text == h.Text)) _hits.Add(h);
            return hits;
        }
    }

    /// <summary>Answers only the property list that SearchProperties asks for. Any other booking query fails, as there is no database.</summary>
    private sealed class PropertyListOnlyMediator : IMediator
    {
        private readonly int _propertyId;
        public PropertyListOnlyMediator(int propertyId) => _propertyId = propertyId;

        public Task<TResponse> Send<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default)
        {
            if (request is GetUserAccessiblePropertiesQuery)
            {
                IListResponseModel<GetPropertyDto> list = new ListResponseModel<GetPropertyDto>
                {
                    PageIndex = 1, PageSize = 100, PageCount = 1, RowCount = 1, TotalRowCount = 1, SearchItem = "",
                    Results = new List<GetPropertyDto> { new() { Id = _propertyId, Name = PropertyName, PropertyCode = PropertyCode, Active = true } }
                };
                return Task.FromResult((TResponse)list);
            }
            throw NotHere(request);
        }

        public Task<object?> Send(object request, CancellationToken cancellationToken = default) => throw NotHere(request);
        public IAsyncEnumerable<TResponse> CreateStream<TResponse>(IStreamRequest<TResponse> request, CancellationToken cancellationToken = default) => throw NotHere(request);
        public IAsyncEnumerable<object?> CreateStream(object request, CancellationToken cancellationToken = default) => throw NotHere(request);
        public Task Publish(object notification, CancellationToken cancellationToken = default) => throw NotHere(notification);
        public Task Publish<TNotification>(TNotification notification, CancellationToken cancellationToken = default) where TNotification : INotification => throw NotHere(notification!);

        private static NotSupportedException NotHere(object request) =>
            new($"{request.GetType().Name} is not available in the answer evaluation (no database).");
    }

    private sealed class NoPendingActions : IAssistantPendingActions
    {
        public Task<PendingAssistantAction> StageAsync(int userId, string conversationId, string kind, string payloadJson, string summary, string requestId, CancellationToken ct = default) =>
            throw new NotSupportedException("Bookings are not available in the answer evaluation.");
        public Task<PendingAssistantAction?> PeekAsync(int userId, string conversationId, string? id, CancellationToken ct = default) => Task.FromResult<PendingAssistantAction?>(null);
        public Task<PendingAssistantAction?> TakeAsync(int userId, string conversationId, string id, CancellationToken ct = default) => Task.FromResult<PendingAssistantAction?>(null);
    }

    private sealed class NoGuestAccess : IGuestMasterAccess
    {
        public Task<GuestAccess> ForUser(int userId, CancellationToken cancellationToken = default) => Task.FromResult(GuestAccess.None);
    }
}
